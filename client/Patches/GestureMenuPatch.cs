using EFT.UI.Gestures;
using EFT;
using EFT.UI;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using SPTushonka.Reflection.Patching;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UI.BattleUI.Gestures;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using GestureAction = EFT.UI.Gestures.GestureBaseItem.PointerClick;

namespace pitTeam.Patches
{
    internal static class CustomGestureText
    {
        public static string FollowerInteractionTextUpper(EPhraseTrigger phrase)
        {
            return pitFireTeam.GetGestureText(phrase == (EPhraseTrigger)CustomPhrases.GiveGear ? "GiveGear" :
                phrase == (EPhraseTrigger)CustomPhrases.SwapGear ? "SwapGear" : "ViewBackpack").ToUpperInvariant();
        }

        public static void FitViewBackpackQuickText(CustomTextMeshProUGUI textField, GameObject? quickCommandObject = null)
        {
            if (textField == null)
            {
                return;
            }

            textField.enableWordWrapping = false;
            textField.overflowMode = TextOverflowModes.Overflow;

            float textWidth = Mathf.Max(84f, textField.GetPreferredValues(textField.text, 170f, 40f).x + 5f);
            EnsureMinWidth(textField.rectTransform, textWidth);

            LayoutElement textLayout = textField.GetComponent<LayoutElement>() ?? textField.gameObject.AddComponent<LayoutElement>();
            textLayout.minWidth = Mathf.Max(textLayout.minWidth, textWidth);
            textLayout.preferredWidth = Mathf.Max(textLayout.preferredWidth, textWidth);

            if (quickCommandObject?.transform is RectTransform quickRect)
            {
                EnsureMinWidth(quickRect, textWidth + 35f);
            }

            if (textField.transform.parent is RectTransform parentRect)
            {
                EnsureMinWidth(parentRect, textWidth);
            }
        }

        private static void EnsureMinWidth(RectTransform rectTransform, float width)
        {
            if (rectTransform == null || width <= 0f)
            {
                return;
            }

            if (rectTransform.rect.width + 0.5f < width)
            {
                rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, width);
            }
        }
    }

    // Add new prhases to the menu
    internal class GestureMenuPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(GesturesMenu), "InitPhraseGroups");
        }
        [PatchPostfix]
        private static void PatchPostfix(GesturesMenu __instance)
        {
            var list_0 = __instance._audioItems;
            var list_1 = __instance._allItems;

            if (!GestureMenuUnsupportedCommandVisibility.ShouldFilter(__instance)) list_0.ForEach(item =>
            {
                if (item.gameObject.name == "ENEMY")
                {
                    List<EPhraseTrigger> enemyPhrases = new List<EPhraseTrigger>
                    {
                        EPhraseTrigger.OnRepeatedContact
                    };

                    enemyPhrases.ForEach(phrase =>
                    {
                        GestureBaseItem gestureBaseItem = item.CreateNewPhrase(phrase, false);
                        gestureBaseItem.OnPointerClicked.Subscribe(new Action<GestureAction>(click => __instance.PointerClickedHandler(click, false)));
                        list_1.Add(gestureBaseItem);
                    });
                }

                else if (item.gameObject.name == "TEAM STATUS" || item.gameObject.name == "COMMAND")
                {
                    List<CustomPhrases> customPhrases = item.gameObject.name == "COMMAND"
                        ? new List<CustomPhrases> { CustomPhrases.TeamSplit, CustomPhrases.TeamCombine }
                        : new List<CustomPhrases> { CustomPhrases.TeamStatus };

                    customPhrases.ForEach(phrase =>
                    {
                        GestureBaseItem gestureBaseItem = item.CreateNewPhrase((EPhraseTrigger)phrase, false);
                        gestureBaseItem.OnPointerClicked.Subscribe(new Action<GestureAction>(click => __instance.PointerClickedHandler(click, false)));
                        list_1.Add(gestureBaseItem);
                    });


                }
            });
        }
    }
    // Hide Unsupported Gesture Commands
    internal class CreatePhraseGroupPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(GesturesMenu), nameof(GesturesMenu.CreatePhraseGroup),
                new[] { typeof(string), typeof(GesturesAudioItem), typeof(Il2CppStructArray<EPhraseTrigger>) });
        }
        [PatchPrefix]
        private static bool PatchPrefix(GesturesMenu __instance, string localizationKey, ref Il2CppStructArray<EPhraseTrigger> phrases)
        {
            EPhraseTrigger[] original = phrases?.ToArray();
            EPhraseTrigger[] filtered = original;
            if (!FilterPhraseGroup(__instance, localizationKey, ref filtered))
                return false;

            if (!ReferenceEquals(original, filtered))
                phrases = filtered;
            return true;
        }

        private static bool FilterPhraseGroup(GesturesMenu __instance, string localizationKey, ref EPhraseTrigger[] phrases)
        {
            if (GestureMenuUnsupportedCommandVisibility.ShouldFilter(__instance))
            {
                // modify phrases here
                if (localizationKey == "COMMAND")
                {
                    phrases =
                    [
                        EPhraseTrigger.Suppress,
                        EPhraseTrigger.Regroup,
                        EPhraseTrigger.HoldPosition,
                        EPhraseTrigger.Look,
                        EPhraseTrigger.Gogogo,
                        EPhraseTrigger.GoForward,
                        EPhraseTrigger.FollowMe,
                        EPhraseTrigger.CoverMe,
                        EPhraseTrigger.Stop,
                        //EPhraseTrigger.Silence,
                        EPhraseTrigger.OnYourOwn,
                        (EPhraseTrigger)CustomPhrases.TeamSplit,
                        (EPhraseTrigger)CustomPhrases.TeamCombine
                    ];
                }
                else if (localizationKey == "HELP")
                {
                    phrases =
                    [
                        EPhraseTrigger.NeedHelp,
                        EPhraseTrigger.NeedSniper
                    ];
                }
                else if (localizationKey == "CONTACT")
                {
                    phrases = [
                        EPhraseTrigger.RightFlank,
                        EPhraseTrigger.InTheFront,
                        EPhraseTrigger.OnSix,
                        EPhraseTrigger.LeftFlank
                    ];
                }
                else if (localizationKey == "ENEMY")
                {
                    phrases = [
                        EPhraseTrigger.OnRepeatedContact
                    ];
                }
                else if (localizationKey == "TEAM STATUS")
                {
                    phrases = [
                        (EPhraseTrigger)CustomPhrases.TeamStatus
                    ];
                }
                else if (localizationKey == "SITUATIONAL")
                {
                    phrases = [
                        EPhraseTrigger.LootKey,
                        EPhraseTrigger.LootMoney,
                        EPhraseTrigger.LootWeapon,
                        EPhraseTrigger.LootGeneric,
                        EPhraseTrigger.OpenDoor
                    ];
                }
                else if (localizationKey == "REACTION")
                {
                    phrases = [EPhraseTrigger.Roger, EPhraseTrigger.Negative];
                }
                else if (localizationKey == "HEALTH STATUS")
                {
                    return false;
                }

            }

            AddCooperationToHelpGroup(localizationKey, ref phrases);
            return true;
        }

        internal static void AddCooperationToHelpGroup(string localizationKey, ref EPhraseTrigger[] phrases)
        {
            if (localizationKey != "HELP" || phrases == null || Array.IndexOf(phrases, EPhraseTrigger.Cooperation) >= 0) return;
            var expanded = new EPhraseTrigger[phrases.Length + 1];
            Array.Copy(phrases, expanded, phrases.Length);
            expanded[phrases.Length] = EPhraseTrigger.Cooperation;
            phrases = expanded;
        }
    }

    internal class CreateGesturesPatch : ModulePatch
    {
        private const string OverThereSpriteFileName = "gesture_over_there.png";
        private static readonly Vector2 OverTherePrestigePosition = new Vector2(170f, 138f);
        private static Sprite overThereSprite;

        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(GesturesMenu), nameof(GesturesMenu.InitGestures));
        }

        [PatchPostfix]
        private static void PatchPostfix(GesturesMenu __instance)
        {
            EInteraction gesture = (EInteraction)CustomGestures.OverThere;
            // Both native IsPlayerGesture overloads consult this set. The game
            // also inlines the membership check when handling an interaction.
            GestureCommands._availablePlayerGestures.Add(gesture);
            GesturesMenuItem gestureItemTemplate = __instance._gestureItemTemplate;
            BaseTransformSolver gestureContainer = __instance._gestureContainer;
            var gestureItems = __instance._gestureItems;
            var list_2 = __instance._allItems;

            GesturesMenuItem gesturesMenuItem = global::UnityEngine.Object.Instantiate<GesturesMenuItem>(gestureItemTemplate, gestureContainer.transform);
            gestureContainer.SetChild(gesturesMenuItem.transform);
            gesturesMenuItem.gameObject.name = gesture.ToString();
            gesturesMenuItem.Gesture = gesture;
            PlaceOverThereWhenRaidLayoutIsFull(gestureContainer, gesturesMenuItem, gestureItems.Count);

            Sprite sprite = LoadOverThereSprite();
            if (sprite != null)
            {
                gesturesMenuItem.Icon = sprite;
            }

            gesturesMenuItem.gameObject.SetActive(true);
            gestureItems.Add(gesturesMenuItem);
            list_2.Add(gesturesMenuItem);
            gesturesMenuItem.OnPointerClicked.Subscribe(new Action<GestureBaseItem.PointerClick>(__instance._CreateGesture_b__44_0));
        }

        private static void PlaceOverThereWhenRaidLayoutIsFull(BaseTransformSolver container, GesturesMenuItem item, int nativeCount)
        {
            // The raid layout refuses to place any buttons when its fixed slots run out.
            // Leave the last slot for the native Prestige 2 gesture and place Over There beside the upper row.
            if (!container.TryGetComponent(out PredefinedLayoutGroup layout) ||
                layout.PositionsToCenter is not { Length: > 0 } positions ||
                nativeCount < positions.Length - 1 ||
                item.transform is not RectTransform rect)
            {
                return;
            }

            var layoutElement = item.GetComponent<LayoutElement>() ?? item.gameObject.AddComponent<LayoutElement>();
            layoutElement.ignoreLayout = true;
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = OverTherePrestigePosition;
            item.GetComponent<GestureItemBindAlignment>()?.AlignToTop();
        }

        private static Sprite LoadOverThereSprite()
        {
            if (overThereSprite != null)
            {
                return overThereSprite;
            }

            string pluginDirectory = Path.GetDirectoryName(typeof(pitFireTeam).Assembly.Location) ?? string.Empty;
            string[] candidates =
            {
                Path.Combine(pluginDirectory, OverThereSpriteFileName),
                Path.Combine(pluginDirectory, "resources", OverThereSpriteFileName),
                Path.Combine(Directory.GetParent(pluginDirectory)?.FullName ?? pluginDirectory, "resources", OverThereSpriteFileName),
                Path.Combine(Environment.CurrentDirectory, "BepInEx", "plugins", "pitFireTeam", OverThereSpriteFileName),
                Path.Combine(Environment.CurrentDirectory, "BepInEx", "plugins", "pitFireTeam", "resources", OverThereSpriteFileName)
            };

            string iconPath = candidates.FirstOrDefault(File.Exists);
            if (string.IsNullOrEmpty(iconPath))
            {
                pitFireTeam.Log?.LogWarning($"[UI] Over There gesture icon could not be found: {OverThereSpriteFileName}");
                return null;
            }

            byte[] fileData = File.ReadAllBytes(iconPath);
            Texture2D texture = new Texture2D(2, 2, TextureFormat.ARGB32, false);
            if (!texture.LoadImage(fileData))
            {
                UnityEngine.Object.Destroy(texture);
                pitFireTeam.Log?.LogWarning($"[UI] Failed to decode Over There gesture icon '{iconPath}'.");
                return null;
            }

            texture.name = "pitFireTeam_OverThereGestureIcon";
            overThereSprite = Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height), new Vector2(0.5f, 0.5f), 200f);
            overThereSprite.name = "pitFireTeam_OverThereGestureIcon";
            return overThereSprite;
        }
    }

    internal class GestureMenuAvailablePhrasesPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(GesturesMenu), "Init");
        }
        [PatchPrefix]
        private static void PatchPrefix(GesturesMenu __instance, EPlayerSide side)
        {
            GestureMenuUnsupportedCommandVisibility.PrepareForSideChange(__instance, side);
        }

        [PatchPostfix]
        private static void PatchPostfix(GesturesMenu __instance)
        {
            GestureMenuUnsupportedCommandVisibility.Track(__instance);
            var phrases = __instance._availablePhrases;
            if (phrases == null) return;
            phrases.Add(EPhraseTrigger.Cooperation);
            phrases.Add((EPhraseTrigger)CustomPhrases.TeamStatus);
            phrases.Add((EPhraseTrigger)CustomPhrases.ViewBackpack);
            phrases.Add((EPhraseTrigger)CustomPhrases.SwapGear);
            phrases.Add((EPhraseTrigger)CustomPhrases.GiveGear);
        }
    }

    internal class GestureMenuCooperationPhrasePatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(GesturesQuickPanel), nameof(GesturesQuickPanel.IsSituationalPhrase));
        }

        [PatchPrefix]
        private static bool PatchPrefix(EPhraseTrigger phrase, ref bool __result)
        {
            // Native classification controls assignment, the marker and playback availability.
            // Player.Say already pairs Cooperation with the Hello/Friendly gesture.
            if (phrase != EPhraseTrigger.Cooperation) return true;
            __result = false;
            return false;
        }
    }

    internal class GestureMenuCooperationVisibilityPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(GesturesMenu), nameof(GesturesMenu.SetPhraseActive));
        }

        [PatchPrefix]
        private static void PatchPrefix(EPhraseTrigger phrase, ref bool active)
        {
            // Quick-panel targeting must not hide the recruitment command in HELP.
            if (phrase == EPhraseTrigger.Cooperation) active = true;
        }
    }

    internal static class GestureMenuUnsupportedCommandVisibility
    {
        private static readonly List<WeakReference<GesturesMenu>> TrackedMenus = new List<WeakReference<GesturesMenu>>();

        internal static bool ShouldFilter(GesturesMenu menu)
        {
            return menu != null && ShouldFilterSide(menu._side);
        }

        private static bool ShouldFilterSide(EPlayerSide side)
        {
            return pitFireTeam.hideUnsupportedCommands.Value &&
                   (side == EPlayerSide.Usec || side == EPlayerSide.Bear);
        }

        internal static void PrepareForSideChange(GesturesMenu menu, EPlayerSide side)
        {
            if (menu == null || ShouldFilter(menu) == ShouldFilterSide(side)) return;
            // Native Init reuses existing phrase groups. Rebuild them when PMC/Scav filtering differs.
            ClearPhraseGroups(menu);
        }

        public static void Track(GesturesMenu menu)
        {
            if (menu == null)
            {
                return;
            }

            for (int index = TrackedMenus.Count - 1; index >= 0; index--)
            {
                if (!TrackedMenus[index].TryGetTarget(out GesturesMenu tracked) || tracked == null)
                {
                    TrackedMenus.RemoveAt(index);
                    continue;
                }

                if (tracked == menu)
                {
                    return;
                }
            }

            TrackedMenus.Add(new WeakReference<GesturesMenu>(menu));
        }

        public static void RefreshTrackedMenus()
        {
            for (int index = TrackedMenus.Count - 1; index >= 0; index--)
            {
                if (!TrackedMenus[index].TryGetTarget(out GesturesMenu menu) || menu == null)
                {
                    TrackedMenus.RemoveAt(index);
                    continue;
                }

                RefreshMenu(menu);
            }
        }

        public static void ClearTrackedMenus()
        {
            TrackedMenus.Clear();
        }

        private static void RefreshMenu(GesturesMenu menu)
        {
            try
            {
                bool wasShowing = menu.IsShowing;
                if (wasShowing)
                {
                    menu.Close();
                }

                ClearPhraseGroups(menu);
                menu.InitPhraseGroups();

                if (wasShowing)
                {
                    menu.Show();
                }
            }
            catch (Exception ex)
            {
                pitFireTeam.Log?.LogWarning($"[UI] Failed to refresh gesture command visibility after Hide Unsupported Commands changed: {ex}");
            }
        }

        private static void ClearPhraseGroups(GesturesMenu menu)
        {
            if (menu._audioItems is { } audioGroups)
            {
                for (int index = audioGroups.Count - 1; index >= 0; index--)
                {
                    GesturesAudioItem group = audioGroups[index];
                    if (group != null)
                    {
                        group.gameObject.SetActive(false);
                        UnityEngine.Object.Destroy(group.gameObject);
                    }
                }

                audioGroups.Clear();
            }

            var allItems = menu._allItems;
            if (allItems == null) return;
            for (int i = allItems.Count - 1; i >= 0; i--)
            {
                var item = allItems[i];
                if (item == null || item.TryCast<GesturesAudioSubItem>() != null) allItems.RemoveAt(i);
            }
        }
    }

    internal class ViewBackpackQuickPanelTextPatch : ModulePatch
    {

        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(GesturesQuickPanel), nameof(GesturesQuickPanel.UpdateQuickPanelLabel));
        }

        [PatchPostfix]
        private static void PatchPostfix(GesturesQuickPanel __instance)
        {
            if (!FollowerQuickInteractionRouter.IsHandledPhrase(__instance.PrioritizedCommand))
            {
                return;
            }

            if (__instance._textField is { } textField)
            {
                textField.text = CustomGestureText.FollowerInteractionTextUpper(__instance.PrioritizedCommand);
                CustomGestureText.FitViewBackpackQuickText(textField, __instance._quickCommandObject);
            }
        }
    }

    internal class ViewBackpackQuickPanelItemTextPatch : ModulePatch
    {

        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(GesturesQuickPanelItem), nameof(GesturesQuickPanelItem.Show));
        }

        [PatchPostfix]
        private static void PatchPostfix(GesturesQuickPanelItem __instance, EPhraseTrigger trigger)
        {
            if (!FollowerQuickInteractionRouter.IsHandledPhrase(trigger))
            {
                return;
            }

            if (__instance._label is { } label)
            {
                label.text = CustomGestureText.FollowerInteractionTextUpper(trigger);
                CustomGestureText.FitViewBackpackQuickText(label, __instance.gameObject);
            }
        }
    }

    internal class GestureCommandNamePatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            AccessTools.Method(typeof(GestureCommands), nameof(GestureCommands.GetCommandName), new[] { typeof(int) });

        [PatchPrefix]
        private static bool PatchPrefix(int __0, ref string __result)
        {
            string key = __0 == (int)CustomGestures.OverThere ? "OverThere" : PhraseKey((EPhraseTrigger)__0);
            if (key == null) return true;
            __result = pitFireTeam.GetGestureText(key);
            return false;
        }

        internal static string? PhraseKey(EPhraseTrigger trigger) => trigger switch
        {
            EPhraseTrigger.OnRepeatedContact => "OnRepeatedContact",
            (EPhraseTrigger)CustomPhrases.TeamStatus => "TeamStatus",
            (EPhraseTrigger)CustomPhrases.TeamSplit => "TeamSplit",
            (EPhraseTrigger)CustomPhrases.TeamCombine => "TeamCombine",
            (EPhraseTrigger)CustomPhrases.ViewBackpack => "ViewBackpack",
            (EPhraseTrigger)CustomPhrases.SwapGear => "SwapGear",
            (EPhraseTrigger)CustomPhrases.GiveGear => "GiveGear",
            _ => null
        };
    }

    // The native menu formats its own enum text independently of bound commands.
    internal class GesturePhraseLabelPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            AccessTools.Method(typeof(GesturesAudioSubItem), nameof(GesturesAudioSubItem.Show));

        [PatchPostfix]
        private static void PatchPostfix(GesturesAudioSubItem __instance)
        {
            string key = GestureCommandNamePatch.PhraseKey(__instance.PhraseTrigger);
            if (key != null && __instance._textField != null)
                __instance._textField.text = pitFireTeam.GetGestureText(key);
        }
    }
}
