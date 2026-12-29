using pitTeam.Utils;
using EFT;
using EFT.InventoryLogic;
using EFT.UI;
using HarmonyLib;
using SPTushonka.Reflection.Patching;
using System.Reflection;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;

namespace pitTeam.Patches
{
    internal partial class OtherPlayerProfileScreenPatch
    {
        private enum TreatmentChoice { Cancel, Money, Medkit }
        private static MessageWindow TreatmentChoiceWindow;
        private static EquipItemWindow TreatmentMedkitWindow;

        private static async Task<TreatmentChoice> ChooseTreatmentAsync(OtherPlayerProfile profile, int price)
        {
            var ui = ItemUiContext.Instance;
            var window = UnityEngine.Object.Instantiate(ui._messageWindow, ui._messageWindow.transform.parent, false);
            TreatmentChoiceWindow = window;
            window.name = "pitFireTeam_TreatmentChoice";
            try
            {
                var context = ui.RegisterWindow(window, window.Show(GetSocialUiText("ProfileHealingTitle"),
                    string.Format(GetSocialUiText("ProfileHealingChoicePrompt"), profile.GetCorrectedNickname()), true));
                window._acceptButton.SetRawText(price < 0 ? GetSocialUiText("ProfileHealingMoneyUnavailable")
                    : string.Format(GetSocialUiText("ProfileHealingApplyCost"), price.ToString("N0")), 20);
                window.SetAcceptActive(price >= 0);
                window._cancelButton.SetRawText(GetSocialUiText("ProfileHealingUseMedkit"), 20);
                var choice = TreatmentChoice.Cancel;
                // Escape/X still cancel; only this button changes the selected payment method.
                window._cancelButton.OnClick.RemoveAllListeners();
                window._cancelButton.OnClick.AddListener(() => { choice = TreatmentChoice.Medkit; window.Decline(); });
                bool accepted = await context.WindowResult;
                return accepted && price >= 0 ? TreatmentChoice.Money : choice;
            }
            finally
            {
                if (TreatmentChoiceWindow == window) TreatmentChoiceWindow = null;
                if (window != null) { window.Close(); UnityEngine.Object.Destroy(window.gameObject); }
            }
        }

        // EFT needs a native ISelectionContext. The cloned EquipItemWindow supplies
        // it, but a treatment click must never perform the stock equip operation.
        private static HashSet<string> TreatmentMedkitIds;
        private static Item SelectedTreatmentMedkit;

        private static bool IsEligibleMedkit(Item item) =>
            item != null && TreatmentMedkitIds?.Contains(item.Id) == true && item.TryCast<MedKit>() != null
            && item.PinLockState != EItemPinLockState.Locked
            && item.GetItemComponent<MedKitComponent>()?.HpResource > 0;

        internal sealed class TreatmentMedkitActivePatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod()
            {
                // EFT 5 keeps ISelectionContext nested in SelectableItemContext.
                Type? selectionContext = AccessTools.TypeByName(
                    "EFT.InventoryLogic.SelectableItemContext+ISelectionContext");
                return selectionContext != null
                    ? AccessTools.DeclaredMethod(selectionContext, "IsActive")
                    : null;
            }

            [PatchPrefix]
            private static bool Prefix(EquipItemWindow __instance, ItemContext __0, ref string __1, ref bool __result)
            {
                if (__instance != TreatmentMedkitWindow) return true;
                __1 = string.Empty;
                __result = IsEligibleMedkit(__0?.Item);
                return false;
            }
        }

        internal sealed class TreatmentMedkitSelectPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod()
            {
                // EFT 5 keeps ISelectionContext nested in SelectableItemContext.
                Type? selectionContext = AccessTools.TypeByName(
                    "EFT.InventoryLogic.SelectableItemContext+ISelectionContext");
                return selectionContext != null
                    ? AccessTools.DeclaredMethod(selectionContext, "ToggleSelection")
                    : null;
            }

            [PatchPrefix]
            private static bool Prefix(EquipItemWindow __instance, SelectableItemContext __0)
            {
                if (__instance != TreatmentMedkitWindow) return true;
                var item = __0?.Item;
                if (IsEligibleMedkit(item))
                {
                    SelectedTreatmentMedkit = item;
                    __instance.Close();
                }
                return false;
            }
        }

        private static async Task<Item> ChooseTreatmentMedkitAsync(IEftSession session, InventoryController inventory, IEnumerable<string> eligibleIds)
        {
            var ui = ItemUiContext.Instance;
            var template = ui._equipItemWindow;
            var window = UnityEngine.Object.Instantiate(template, template.transform.parent, false);
            TreatmentMedkitWindow = window;
            window.name = "pitFireTeam_TreatmentMedkits";
            try
            {
                TreatmentMedkitIds = new HashSet<string>(eligibleIds ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
                var items = session.Profile.Inventory.AllRealPlayerItems.Where(IsEligibleMedkit).ToList();
                window._session = session;
                var context = ui.RegisterWindow(window, ((Window<WindowContext>)window).Show());
                window.Caption.text = GetSocialUiText("ProfileHealingMedkitsTitle");
                foreach (Transform child in window._viewsContainer)
                {
                    child.gameObject.SetActive(false);
                    UnityEngine.Object.Destroy(child.gameObject);
                }
                window._itemUiContext = ui;
                window._inventoryController = inventory;
                window._sills = session.Profile.Skills;
                window._refreshRequired = false;
                window._inputField.SetTextWithoutNotify(string.Empty);
                window._filter = string.Empty;
                bool textOnly = false;
                Action render = () =>
                {
                    window._itemContext = new FirstLevelSelectableItemContext(
                        textOnly ? EItemViewType.SearchMinimal : EItemViewType.Search, window);
                    window._gridLayoutGroup.cellSize = textOnly ? new Vector2(500, 28) : new Vector2(125, 125);
                    window._gridLayoutGroup.spacing = textOnly ? new Vector2(2, 2) : new Vector2(8, 8);
                    window._gridLayoutGroup.constraintCount = textOnly ? 1 : Mathf.Clamp(items.Count, 3, 6);
                    window._viewTypeImage.transform.localScale = new Vector3(textOnly ? -1 : 1, 1, 1);
                    window._placeHolder.SetActive(items.Count == 0);
                    window.CreateItemViews(items.ToNativeList());
                };
                window._toggleViewButton.gameObject.SetActive(true);
                window._toggleViewButton.onClick.RemoveAllListeners();
                window._toggleViewButton.onClick.AddListener(() => { textOnly = !textOnly; render(); });
                render();
                window.WindowTransform.anchorMin = window.WindowTransform.anchorMax = new Vector2(0.5f, 0.5f);
                window.WindowTransform.pivot = new Vector2(0.5f, 0.5f);
                window.WindowTransform.anchoredPosition = Vector2.zero;
                Canvas.ForceUpdateCanvases();
                window.CorrectPosition(default);
                var closed = new TaskCompletionSource<bool>();
                context.OnClose += () => closed.TrySetResult(true);
                await closed.Task;
                return SelectedTreatmentMedkit;
            }
            finally
            {
                TreatmentMedkitIds = null;
                SelectedTreatmentMedkit = null;
                if (window != null) { window.Close(); UnityEngine.Object.Destroy(window.gameObject); }
                TreatmentMedkitWindow = null;
            }
        }

        private static void ApplyTreatmentMedkitState(IEftSession session, OfflineInventoryController inventory, TeammateTreatmentResponse response)
        {
            var player = session.Profile;
            string id = response.usedMedkitId;
            var current = player.Inventory.AllRealPlayerItems.SingleOrDefault(item => item.Id == id);
            if (response.medkitResourceRemaining == null || (current == null && response.medkitItem != null))
                throw CreateLiveStashRefreshException("Treatment medkit is missing from the live player inventory.");
            var updater = new ProfileUpdatesHandler(player, inventory, null, null, session.RagFair);
            ApplyInventoryChanges(updater, new StashChangesResponse
            {
                @new = Array.Empty<JsonType.FlatItem>(),
                change = response.medkitItem == null ? Array.Empty<JsonType.FlatItem>() : new[] { response.medkitItem },
                del = CreateDeletedFlatItems(response.medkitItem == null ? new[] { id } : Array.Empty<string>())
            });
            var updated = player.Inventory.AllRealPlayerItems.SingleOrDefault(item => item.Id == id);
            if (response.medkitItem == null ? updated != null : updated?.GetItemComponent<MedKitComponent>() == null
                || Math.Abs(updated.GetItemComponent<MedKitComponent>().HpResource - response.medkitResourceRemaining.Value) > 0.001)
                throw CreateLiveStashRefreshException("Treatment medkit refresh did not match the server-saved resource.");
            Modules.Logger.LogInfo("[UI] Applied verified medkit treatment refresh.");
        }
    }
}
