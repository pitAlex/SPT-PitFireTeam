using Il2CppInterop.Runtime;
using EFT.UI.Matchmaker;
using EFT.UI;
using EFT.InputSystem;
using EFT.UI.Ragfair;
using Comfort.Common;
using pitTeam.Modules;
using HarmonyLib;
using SPTushonka.Reflection.Patching;
using SPTushonka.Reflection.Utils;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using TMPro;
using System;
using System.Collections;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Events;

namespace pitTeam.Patches
{
    /// <summary>
    /// When opened in squad mode, hides all native MatchMakerSideSelectionScreen elements
    /// except the background and back button, and resets the title to "My Squad".
    /// </summary>
    internal class MatchMakerSideSelectionScreenShowPatch : ModulePatch
    {
        private static GameObject tabsOverlayRoot;
        private static Coroutine tabsOverlayCoroutine;
        private static UIAnimatedToggleSpawner tabsRosterInstance;
        private static UIAnimatedToggleSpawner tabsModeInstance;
        private static UIAnimatedToggleSpawner tabsSettingsInstance;
        private static ToggleGroup overlayToggleGroup;

        private static readonly PropertyInfo RagfairAllOffersToggleField = AccessTools.Property(typeof(RagfairScreen), "_allOffersToggle");
        private static readonly PropertyInfo RagfairWishListToggleField = AccessTools.Property(typeof(RagfairScreen), "_wishListToggle");
        private static readonly PropertyInfo AnimatedToggleCanvasGroupField = AccessTools.Property(typeof(UIAnimatedToggleSpawner), "_canvasGroup");
        private static readonly PropertyInfo SpawnableToggleHeaderLabelField = AccessTools.Property(typeof(UISpawnableToggle), "_headerLabel");
        private static readonly PropertyInfo SpawnableToggleSizeLabelField = AccessTools.Property(typeof(UISpawnableToggle), "_sizeLabel");
        private static MatchMakerSideSelectionScreen squadHost;
        private static readonly List<GameObject> hiddenControls = new();
        private static TMP_Text squadCaption;
        private static string originalCaption;
        private static UnityEvent originalBackClick;
        private static UnityEvent squadBackClick;
        internal static readonly UnityAction BackExitAction = new Action(() =>
        {
            SquadSideSelectionFlow.Deactivate("side-selection-back");
            EFT.UI.Screens.EftScreenManager.Instance.TryReturnToRootScreen().HandleExceptions();
        });

        // Direct named children of the screen root to hide entirely
        private static readonly string[] NativeHideByName =
        {
            "PMCs",
            "Savage",
            "Description",
        };

        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(
                typeof(MatchMakerSideSelectionScreen),
                "Show",
                new System.Type[] { typeof(MatchMakerSideSelectionScreen.RaidSideSelectionScreenController) });
        }

        [PatchPrefix]
        private static void PatchPrefix()
        {
            if (SquadSideSelectionFlow.SquadModeActive)
            {
                SquadSideSelectionFlow.BeginPlayerModelViewSuppression();
            }
        }

        [PatchPostfix]
        private static void PatchPostfix(MatchMakerSideSelectionScreen __instance)
        {
            if (!SquadSideSelectionFlow.SquadModeActive)
            {
                return;
            }

            squadHost = __instance;
            HideControl(__instance._nextButton);
            HideControl(__instance._savageBlockMessage);
            HideControl(__instance._sideDescriptionText);
            HideControl(__instance._savageBlocker);
            HideControl(__instance._lowHealthWarning);
            HideControl(__instance._notFullHealthWarning);
            HideControl(__instance._randomButton);
            HideControl(__instance._healthPanel);
            HideControl(__instance._randomIcon);
            HideControl(__instance._subCaption);
            HideControl(__instance._pmcModelView);
            HideControl(__instance._savageModelView);
            foreach (string childName in NativeHideByName)
                HideControl(__instance.transform.Find(childName));

            if (squadCaption == null)
            {
                squadCaption = __instance.transform.Find("CaptionsHolder/MainCaption")?.GetComponentInChildren<TMP_Text>();
                originalCaption = squadCaption?.text;
            }
            if (squadCaption != null) squadCaption.text = pitFireTeam.GetSocialUiText("SquadControlButton");

            ScheduleTabsOverlay(__instance);
            WireBackButtonExit(__instance);

            SquadSideSelectionFlow.EndPlayerModelViewSuppression();
        }

        private static void ScheduleTabsOverlay(MatchMakerSideSelectionScreen screen)
        {
            if (pitFireTeam.Instance == null || screen == null)
            {
                return;
            }

            if (tabsOverlayCoroutine != null)
            {
                pitFireTeam.Instance.StopCoroutine(tabsOverlayCoroutine);
                tabsOverlayCoroutine = null;
            }

            tabsOverlayCoroutine = pitFireTeam.Instance.StartCoroutine(ShowTabsOverlayDeferred(screen));
        }

        internal static void RefreshSquadScreen(Transform host)
        {
            if (host != null && SquadSideSelectionFlow.SquadModeActive)
                ScheduleTabsOverlay(host.GetComponent<MatchMakerSideSelectionScreen>());
        }

        private static IEnumerator ShowTabsOverlayDeferred(MatchMakerSideSelectionScreen screen)
        {
            // Defer one frame so side screen can finish its own Show path first.
            yield return null;

            if (screen == null || screen.gameObject == null)
            {
                tabsOverlayCoroutine = null;
                yield break;
            }

            CleanupTabsOverlay(false);

            var ui = Components.SquadControlMenuUi.FindInstance();
            if (ui == null) { tabsOverlayCoroutine = null; yield break; }
            Task<bool> visit = ui.PrepareSquadVisitAsync(screen.transform);
            while (!visit.IsCompleted)
            {
                if (screen == null || !screen.gameObject.activeInHierarchy || !SquadSideSelectionFlow.SquadModeActive)
                { tabsOverlayCoroutine = null; yield break; }
                yield return null;
            }
            if (visit.IsFaulted || visit.IsCanceled || visit.Result)
            { tabsOverlayCoroutine = null; yield break; }

            UIAnimatedToggleSpawner rosterTemplate = ResolveRagfairToggle(primary: true);
            UIAnimatedToggleSpawner settingsTemplate = ResolveRagfairToggle(primary: false);

            if (rosterTemplate == null || settingsTemplate == null)
            {
                tabsOverlayCoroutine = null;
                yield break;
            }

            // Invisible root — holds the ToggleGroup so Unity can enforce mutual exclusion.
            tabsOverlayRoot = new GameObject("pitFireTeam_SideSelectionTabsOnly", Il2CppType.Of<RectTransform>());
            tabsOverlayRoot.GetComponent<RectTransform>().SetParent(screen.transform, false);

            overlayToggleGroup = tabsOverlayRoot.AddComponent<ToggleGroup>();
            overlayToggleGroup.allowSwitchOff = false;

            tabsRosterInstance = UnityEngine.Object.Instantiate(rosterTemplate, screen.transform, false);
            tabsRosterInstance.name = "pitFireTeam_SideSelTab_Roster";
            ConfigureTabForOverlay(tabsRosterInstance, new Vector2(-270f, -112f), GetSocialUiText("SquadControlRosterTab"), selected: true,
                onSelected: () => SelectTab(Components.SquadControlMenuUi.Tab.Roster));

            tabsSettingsInstance = UnityEngine.Object.Instantiate(settingsTemplate, screen.transform, false);
            tabsSettingsInstance.name = "pitFireTeam_SideSelTab_Settings";
            ConfigureTabForOverlay(tabsSettingsInstance, new Vector2(0f, -112f), GetSocialUiText("SquadControlSettingsTab"), selected: false,
                onSelected: () => SelectTab(Components.SquadControlMenuUi.Tab.Settings));

            tabsModeInstance = UnityEngine.Object.Instantiate(rosterTemplate, screen.transform, false);
            tabsModeInstance.name = "pitFireTeam_SideSelTab_Mode";
            ConfigureTabForOverlay(tabsModeInstance, new Vector2(270f, -112f), GetSocialUiText("SquadControlModeTab"), selected: false,
                onSelected: () => SelectTab(Components.SquadControlMenuUi.Tab.Mode));

            Components.SquadControlMenuUi.FindInstance()?.InjectPanelsIntoScreen(screen.transform);
            LayoutRebuilder.ForceRebuildLayoutImmediate(tabsRosterInstance.transform as RectTransform);
            Components.SquadControlMenuUi.FindInstance()?.AlignRosterPenaltyLabel(tabsRosterInstance.SpawnedObject.transform as RectTransform);
            SelectTab(Components.SquadControlMenuUi.Tab.Roster);
            tabsRosterInstance.transform.SetAsLastSibling();
            tabsSettingsInstance.transform.SetAsLastSibling();
            tabsModeInstance.transform.SetAsLastSibling();

            tabsOverlayCoroutine = null;
        }

        private static void SelectTab(Components.SquadControlMenuUi.Tab tab)
        {
            tabsRosterInstance?.ToggleSilently(tab == Components.SquadControlMenuUi.Tab.Roster);
            tabsModeInstance?.ToggleSilently(tab == Components.SquadControlMenuUi.Tab.Mode);
            tabsSettingsInstance?.ToggleSilently(tab == Components.SquadControlMenuUi.Tab.Settings);
            Components.SquadControlMenuUi.FindInstance()?.ShowTab(tab);
        }

        private static UIAnimatedToggleSpawner ResolveRagfairToggle(bool primary)
        {
            return Resources.FindObjectsOfTypeAll<RagfairScreen>()
                .Select(s => primary
                    ? RagfairAllOffersToggleField?.GetValue(s) as UIAnimatedToggleSpawner
                    : RagfairWishListToggleField?.GetValue(s) as UIAnimatedToggleSpawner)
                .FirstOrDefault(t => t != null);
        }

        // Mirrors SquadControlMenuUi.ConfigureAnimatedTab exactly.
        private static void ConfigureTabForOverlay(UIAnimatedToggleSpawner tab, Vector2 anchoredPosition, string label, bool selected, Action onSelected)
        {
            RectTransform rect = tab.transform as RectTransform;
            rect.anchorMin = new Vector2(0.5f, 1f);
            rect.anchorMax = new Vector2(0.5f, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.anchoredPosition = anchoredPosition;
            rect.localScale = Vector3.one;

            CanvasGroup canvasGroup = tab.GetComponent<CanvasGroup>() ?? tab.gameObject.AddComponent<CanvasGroup>();
            canvasGroup.alpha = 1f;
            canvasGroup.interactable = true;
            canvasGroup.blocksRaycasts = true;
            AnimatedToggleCanvasGroupField?.SetValue(tab, canvasGroup);

            UISpawnableToggle spawnableToggle = tab.SpawnableToggle;
            spawnableToggle.Init(overlayToggleGroup);

            if (SpawnableToggleHeaderLabelField?.GetValue(spawnableToggle) is TextMeshProUGUI headerLabel)
            {
                headerLabel.text = label.ToUpperInvariant();
            }

            if (SpawnableToggleSizeLabelField?.GetValue(spawnableToggle) is TextMeshProUGUI sizeLabel)
            {
                sizeLabel.text = label.ToUpperInvariant();
            }

            foreach (TextMeshProUGUI text in tab.GetComponentsInChildren<TextMeshProUGUI>(true))
            {
                text.text = label.ToUpperInvariant();
            }

            tab.SetActive(true);
            spawnableToggle.Interactable = true;

            if (tab.SpawnedObject != null)
            {
                tab.SpawnedObject.group = overlayToggleGroup;
                tab.SpawnedObject.interactable = true;
                tab.SpawnedObject.onValueChanged.RemoveAllListeners();
                tab.SpawnedObject.onValueChanged.AddListener(isOn =>
                {
                    if (isOn) onSelected();
                });
            }

            Components.SquadControlMenuUi.TabHoverController hoverController = tab.gameObject.GetComponent<Components.SquadControlMenuUi.TabHoverController>();
            if (hoverController == null)
            {
                hoverController = tab.gameObject.AddComponent<Components.SquadControlMenuUi.TabHoverController>();
            }

            hoverController.Configure(rect);

            tab.ToggleSilently(selected);
        }

        private static string GetSocialUiText(string key)
        {
            return pitFireTeam.GetSocialUiText(key);
        }

        private static void HideControl(Component control)
        {
            if (control == null || !control.gameObject.activeSelf) return;
            hiddenControls.Add(control.gameObject);
            control.gameObject.SetActive(false);
        }

        private static void WireBackButtonExit(MatchMakerSideSelectionScreen screen)
        {
            // The same screen handles regular Play. Keep its original event intact.
            var button = screen._backButton;
            if (button == null || squadBackClick != null) return;
            originalBackClick = button.OnClick;
            squadBackClick = new UnityEvent();
            squadBackClick.AddListener(BackExitAction);
            button.OnClick = squadBackClick;
        }

        internal static void RestoreSquadHost(MatchMakerSideSelectionScreen screen)
        {
            if (screen != squadHost) return;
            var button = screen._backButton;
            if (button != null && squadBackClick != null && button.OnClick?.Pointer == squadBackClick.Pointer)
                button.OnClick = originalBackClick;
            originalBackClick = squadBackClick = null;
            if (squadCaption != null) squadCaption.text = originalCaption;
            squadCaption = null;
            originalCaption = null;
            foreach (var control in hiddenControls)
                if (control != null) control.SetActive(true);
            hiddenControls.Clear();
            squadHost = null;
            CleanupTabsOverlay();
            SquadSideSelectionFlow.OnScreenClosed();
        }

        internal static void CleanupTabsOverlay(bool cancelPending = true)
        {
            if (cancelPending && pitFireTeam.Instance != null && tabsOverlayCoroutine != null)
            {
                pitFireTeam.Instance.StopCoroutine(tabsOverlayCoroutine);
            }

            if (cancelPending) tabsOverlayCoroutine = null;
            overlayToggleGroup = null;

            Components.SquadControlMenuUi.FindInstance()?.RetractPanels();

            if (tabsOverlayRoot != null)
            {
                UnityEngine.Object.Destroy(tabsOverlayRoot);
                tabsOverlayRoot = null;
            }

            if (tabsRosterInstance != null)
            {
                tabsRosterInstance.gameObject.SetActive(false);
                UnityEngine.Object.Destroy(tabsRosterInstance.gameObject);
                tabsRosterInstance = null;
            }

            if (tabsSettingsInstance != null)
            {
                tabsSettingsInstance.gameObject.SetActive(false);
                UnityEngine.Object.Destroy(tabsSettingsInstance.gameObject);
                tabsSettingsInstance = null;
            }

            if (tabsModeInstance != null)
            {
                tabsModeInstance.gameObject.SetActive(false);
                UnityEngine.Object.Destroy(tabsModeInstance.gameObject);
                tabsModeInstance = null;
            }
        }
    }

    internal class MatchMakerSideSelectionScreenTranslateCommandPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(MatchMakerSideSelectionScreen), nameof(MatchMakerSideSelectionScreen.TranslateCommand));
        }

        [PatchPrefix]
        private static bool PatchPrefix(ECommand command, ref InputNode.ETranslateResult __result)
        {
            if (!SquadSideSelectionFlow.SquadModeActive || !command.IsCommand(ECommand.Escape))
            {
                return true;
            }

            if (Components.SquadControlMenuUi.FindInstance()?.TryCancelShortcutCapture() == true)
            {
                __result = InputNode.ETranslateResult.BlockAll;
                return false;
            }
            Singleton<GUISounds>.Instance.PlayUISound(EUISoundType.MenuEscape);
            MatchMakerSideSelectionScreenShowPatch.BackExitAction.Invoke();
            __result = InputNode.ETranslateResult.BlockAll;
            return false;
        }
    }

    /// <summary>
    /// Restores all hidden elements when MatchMakerSideSelectionScreen closes in squad mode.
    /// </summary>
    internal class MatchMakerSideSelectionScreenClosePatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(MatchMakerSideSelectionScreen), "Close");
        }

        [PatchPostfix]
        private static void PatchPostfix(MatchMakerSideSelectionScreen __instance)
        {
            MatchMakerSideSelectionScreenShowPatch.RestoreSquadHost(__instance);
        }
    }

    internal class MainMenuControllerOpenSideSelectionGuardPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            // Native Play callers inline MenuScreen.Click on SPT 5.
            return AccessTools.Method(typeof(EFT.MainMenuShowOperation), nameof(EFT.MainMenuShowOperation.ShowScreen),
                new[] { typeof(EMenuType), typeof(bool) });
        }

        [PatchPrefix]
        private static void PatchPrefix(EMenuType __0)
        {
            if (__0 != EMenuType.Play) return;
            // If stock flow opens side-selection while squad mode is still set,
            // clear squad mode so Play opens the normal screen, not My Squad UI.
            if (SquadSideSelectionFlow.SquadModeActive && !SquadSideSelectionFlow.IsOpeningSquadModeScreen)
            {
                SquadSideSelectionFlow.Deactivate("stock-side-selection-open");
            }
        }
    }

    internal class PlayerModelViewShowProfilePatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            AccessTools.Method(typeof(PlayerModelView), nameof(PlayerModelView.Show),
                new[] { typeof(EFT.Profile), typeof(EFT.InventoryLogic.InventoryController), typeof(Il2CppSystem.Action),
                    typeof(float), typeof(Il2CppSystem.Nullable<Vector3>), typeof(bool) });

        [PatchPrefix]
        private static bool PatchPrefix(ref Il2CppSystem.Threading.Tasks.Task __result)
        {
            if (!SquadSideSelectionFlow.SuppressPlayerModelViewShow)
            {
                return true;
            }

            __result = Il2CppSystem.Threading.Tasks.Task.CompletedTask;
            return false;
        }
    }

    internal class PlayerModelViewShowLastStatePatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(
                typeof(PlayerModelView),
                nameof(PlayerModelView.Show),
                new[]
                {
                    typeof(EFT.PlayerVisualRepresentation),
                    typeof(EFT.InventoryLogic.InventoryController),
                    typeof(Il2CppSystem.Action),
                    typeof(float),
                    typeof(Il2CppSystem.Nullable<Vector3>),
                    typeof(bool)
                });
        }

        [PatchPrefix]
        private static bool PatchPrefix(ref Il2CppSystem.Threading.Tasks.Task __result)
        {
            if (!SquadSideSelectionFlow.SuppressPlayerModelViewShow)
            {
                return true;
            }

            __result = Il2CppSystem.Threading.Tasks.Task.CompletedTask;
            return false;
        }
    }

    internal class CurrentScreenTryReturnToRootScreenPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.DeclaredMethod(typeof(EFT.UI.Screens.EftScreenManager).BaseType, "TryReturnToRootScreen");
        }

        [PatchPrefix]
        private static void PatchPrefix()
        {
            if (SquadSideSelectionFlow.SquadModeActive)
            {
                SquadSideSelectionFlow.Deactivate("main-menu-root-return");
            }
        }
    }
}
