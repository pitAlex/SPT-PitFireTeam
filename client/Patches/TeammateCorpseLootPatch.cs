using EFT;
using EFT.InventoryLogic;
using EFT.UI;
using EFT.UI.DragAndDrop;
using HarmonyLib;
using pitTeam.Modules;
using SPTushonka.Reflection.Patching;
using System;
using System.Collections.Generic;
using System.Reflection;

namespace pitTeam.Patches
{
    internal static class TeammateCorpseLootGuard
    {
        private static readonly EquipmentSlot[] SearchableCorpseSlots =
        {
            EquipmentSlot.TacticalVest,
            EquipmentSlot.Pockets,
            EquipmentSlot.Backpack,
            EquipmentSlot.SecuredContainer
        };

        public static bool IsTeammateCorpseEquipment(InventoryEquipment equipment)
        {
            try
            {
                return TeammateCorpseIdentity.IsTeammateCorpseEquipment(equipment);
            }
            catch (Exception ex)
            {
                pitFireTeam.Log?.LogError("[Loot] Failed to check teammate corpse equipment owner.");
                pitFireTeam.Log?.LogError(ex);
                return false;
            }
        }

        public static void MarkCorpseEquipmentVisible(InventoryEquipment equipment)
        {
            try
            {
                if (!IsTeammateCorpseEquipment(equipment))
                {
                    return;
                }

                IPlayerSearchController searchController = GamePlayerOwner.MyPlayer?.SearchController;
                if (searchController == null)
                {
                    return;
                }

                HashSet<Item> visited = new HashSet<Item>();
                MarkItemKnown(searchController, equipment);

                foreach (EquipmentSlot slotName in SearchableCorpseSlots)
                {
                    MarkItemTreeVisible(searchController, equipment.GetSlot(slotName).ContainedItem, visited);
                }

                foreach (Item item in equipment.GetAllItems())
                {
                    MarkItemTreeVisible(searchController, item, visited);
                }
            }
            catch (Exception ex)
            {
                pitFireTeam.Log?.LogError("[Loot] Failed to mark teammate corpse equipment as searched.");
                pitFireTeam.Log?.LogError(ex);
            }
        }

        public static bool ShouldTreatItemExamined(InventoryController controller, Item item)
        {
            return GamePlayerOwner.MyPlayer?.InventoryController == controller && IsInsideTeammateCorpseEquipment(item);
        }

        public static bool ShouldTreatAddressSearched(ItemAddress address)
        {
            return IsInsideTeammateCorpseEquipment(address);
        }

        public static bool ShouldTreatObservedItemKnown(Item item, ItemAddress address)
        {
            return IsInsideTeammateCorpseEquipment(item) || IsInsideTeammateCorpseEquipment(address);
        }

        public static bool ShouldTreatItemKnown(EFT.PlayerSearchController controller, Item item)
        {
            return IsLocalSearchController(controller) && IsInsideTeammateCorpseEquipment(item);
        }

        public static bool ShouldTreatSearchableSearched(EFT.PlayerSearchController controller, EFT.InventoryLogic.SearchableItem item)
        {
            return IsLocalSearchController(controller) && IsInsideTeammateCorpseEquipment(item);
        }

        public static bool ShouldTreatSearchableContentsKnown(EFT.PlayerSearchController controller, EFT.InventoryLogic.SearchableItem item)
        {
            return IsLocalSearchController(controller) && IsInsideTeammateCorpseEquipment(item);
        }

        private static void MarkItemTreeVisible(IPlayerSearchController searchController, Item item, HashSet<Item> visited)
        {
            if (item == null || !visited.Add(item))
            {
                return;
            }

            MarkItemKnown(searchController, item);
            if (item is EFT.InventoryLogic.SearchableItem searchable)
            {
                searchController.SetItemAsSearched<EFT.InventoryLogic.SearchableItem>(searchable);
            }

            if (item is not CompoundItem)
            {
                return;
            }

            foreach (Item child in item.GetAllItems())
            {
                MarkItemTreeVisible(searchController, child, visited);
            }
        }

        private static void MarkItemKnown(IPlayerSearchController searchController, Item item)
        {
            if (item != null && !searchController.IsItemKnown(item))
            {
                searchController.SetItemAsKnown(item, false);
            }
        }

        private static bool IsInsideTeammateCorpseEquipment(Item item)
        {
            if (item == null)
            {
                return false;
            }

            try
            {
                if (TeammateCorpseIdentity.IsTeammateCorpseOwner(item.Owner))
                {
                    return true;
                }

                foreach (Item parent in item.GetAllParentItems(false))
                {
                    if (parent is InventoryEquipment equipment && IsTeammateCorpseEquipment(equipment))
                    {
                        return true;
                    }

                    if (TeammateCorpseIdentity.IsTeammateCorpseOwner(parent.Owner))
                    {
                        return true;
                    }
                }
            }
            catch (Exception ex)
            {
                pitFireTeam.Log?.LogError("[Loot] Failed to check teammate corpse item search state.");
                pitFireTeam.Log?.LogError(ex);
                return false;
            }

            return false;
        }

        private static bool IsInsideTeammateCorpseEquipment(ItemAddress address)
        {
            if (address == null)
            {
                return false;
            }

            try
            {
                if (TeammateCorpseIdentity.IsTeammateCorpseOwner(address.GetOwnerOrNull()) ||
                    IsInsideTeammateCorpseEquipment(address.Container?.ParentItem))
                {
                    return true;
                }

                foreach (Item parent in address.GetAllParentItems(false))
                {
                    if (parent is InventoryEquipment equipment && IsTeammateCorpseEquipment(equipment))
                    {
                        return true;
                    }

                    if (TeammateCorpseIdentity.IsTeammateCorpseOwner(parent.Owner))
                    {
                        return true;
                    }
                }
            }
            catch (Exception ex)
            {
                pitFireTeam.Log?.LogError("[Loot] Failed to check teammate corpse address search state.");
                pitFireTeam.Log?.LogError(ex);
                return false;
            }

            return false;
        }

        private static bool IsLocalSearchController(EFT.PlayerSearchController controller)
        {
            return controller != null &&
                   ReferenceEquals(GamePlayerOwner.MyPlayer?.SearchController, controller);
        }
    }

    internal sealed class TeammateCorpseContainersPanelSearchPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(ContainersPanel), nameof(ContainersPanel.Show));
        }

        private static bool IsLivePlayerPanel(InventoryEquipment equipment, InventoryController inventoryController, bool inRaid)
        {
            return inRaid && equipment != null && inventoryController != null &&
                   GamePlayerOwner.MyPlayer is { } player && player.Side != EPlayerSide.Savage &&
                   player.InventoryController?.Pointer == inventoryController.Pointer &&
                   inventoryController.Inventory?.Equipment?.Pointer == equipment.Pointer;
        }

        [PatchPrefix]
        private static void PatchPrefix(InventoryEquipment equipment, InventoryController inventoryController, bool inRaid)
        {
            try
            {
                if (!IsLivePlayerPanel(equipment, inventoryController, inRaid) || TeammateGearSwap.Current != null)
                    return;

                // EFT preserves a non-null root address when constructing a controller.
                // Both slot visibility and item removal compare the owner by native identity.
                var previous = equipment.CurrentAddress?.Container;
                if (previous == null || previous.Pointer == inventoryController.Pointer) return;

                var player = GamePlayerOwner.MyPlayer;
                var other = previous.TryCast<InventoryController>();
                bool samePlayer = other != null && !string.IsNullOrEmpty(inventoryController.ID) &&
                                  other.ID == inventoryController.ID;
                bool sameRoot = other?.RootItem?.Pointer == equipment.Pointer &&
                                inventoryController.RootItem?.Pointer == equipment.Pointer;
                if (!samePlayer || !sameRoot || player?.HealthController?.IsAlive != true ||
                    player.Profile?.Inventory?.Equipment?.Pointer != equipment.Pointer)
                {
                    Logger.LogWarning($"[Inventory] Left mismatched equipment owner unchanged. InventoryController={other != null} samePlayer={samePlayer} sameRoot={sameRoot}");
                    return;
                }

                var address = inventoryController.CreateItemAddress();
                if (address?.Container?.Pointer != inventoryController.Pointer) return;
                equipment.CurrentAddress = address;
                Logger.LogInfo("[Inventory] Restored live PMC equipment owner before slot binding.");
            }
            catch (Exception ex)
            {
                Logger.LogError($"[Inventory] Failed to check player equipment owner: {ex}");
            }
        }

        [PatchPostfix]
        private static void PatchPostfix(ContainersPanel __instance, ItemContext parentContext,
            InventoryEquipment equipment, InventoryController inventoryController,
            SkillManager skills, EFT.UI.Insurance.InsuranceCompany insurance, bool inRaid)
        {
            if (IsLivePlayerPanel(equipment, inventoryController, inRaid))
            {
                EnsurePlayerPouch(__instance, parentContext, equipment, inventoryController, skills, insurance);
                EnsurePlayerSpecialSlots(__instance, equipment);
                return;
            }
            if (TeammateCorpseLootGuard.IsTeammateCorpseEquipment(equipment))
            {
                TeammateCorpseLootGuard.MarkCorpseEquipmentVisible(equipment);
            }
        }

        // View-only fallback. Keep native item locks and removal rules intact.
        private static void EnsurePlayerSpecialSlots(ContainersPanel panel, InventoryEquipment equipment)
        {
            try
            {
                var pockets = equipment.GetSlot(EquipmentSlot.Pockets);
                var item = pockets?.ContainedItem?.TryCast<CompoundItem>();
                if (item?.Slots == null || pockets.Deleted || panel._slotViews == null ||
                    !panel._slotViews.TryGetValue(EquipmentSlot.Pockets, out var slotView)) return;

                var view = slotView?.TryCast<SearchableSlotView>();
                if (view == null || view.Slot?.Pointer != pockets.Pointer || view._specSlotsPanel == null) return;

                bool hasSpecialSlots = false;
                foreach (var slot in item.Slots)
                {
                    if (slot == null || slot.Deleted || !slot.IsSpecial) continue;
                    hasSpecialSlots = true;
                    break;
                }
                if (!hasSpecialSlots) return;

                // Special slots are children of Pockets. Creating them twice would
                // duplicate both the slot views and their native subscriptions.
                bool HasBoundSlots()
                {
                    foreach (var child in view._specSlotsPanel.GetComponentsInChildren<SlotView>(true))
                    {
                        var slot = child?.Slot;
                        if (slot?.IsSpecial == true && slot.ParentItem?.Pointer == item.Pointer) return true;
                    }
                    return false;
                }

                // Reuse EFT's normal bindings, layout and disposal on panel close.
                bool missing = !HasBoundSlots();
                if (missing)
                {
                    view._showSlots = true;
                    view.CreateSlots(item);
                    if (!HasBoundSlots())
                    {
                        Logger.LogError("[Inventory] Native pocket view did not bind player special slots.");
                        return;
                    }
                }
                var special = view._specSlotsPanel.gameObject;
                if (!missing && special.activeSelf) return;
                if (!special.activeSelf) special.SetActive(true);
                Logger.LogInfo($"[Inventory] Restored {(missing ? "missing" : "hidden")} player special slots.");
            }
            catch (Exception ex)
            {
                Logger.LogError($"[Inventory] Failed to restore player special slots: {ex}");
            }
        }

        private static void EnsurePlayerPouch(ContainersPanel panel, ItemContext context,
            InventoryEquipment equipment, InventoryController controller, SkillManager skills,
            EFT.UI.Insurance.InsuranceCompany insurance)
        {
            const EquipmentSlot slotName = EquipmentSlot.SecuredContainer;
            EFT.UI.DragAndDrop.SlotView created = null;
            try
            {
                var slot = equipment.GetSlot(slotName);
                var views = panel._slotViews;
                if (slot == null || slot.Deleted || slot.ContainedItem == null ||
                    views == null || panel._slotViewsContainer == null) return;
                if (views.TryGetValue(slotName, out var existing) && existing != null)
                {
                    if (!existing.gameObject.activeSelf)
                    {
                        existing.gameObject.SetActive(true);
                        Logger.LogInfo("[Inventory] Restored hidden player pouch view.");
                    }
                    return;
                }

                created = panel.InstantiateSlotView(slotName);
                created.transform.SetParent(panel._slotViewsContainer, false);
                created.Show(slot, context, controller, ItemUiContext.Instance, skills, insurance, false);
                views[slotName] = created;
                created = null; // ContainersPanel.Close owns it from here.
                Logger.LogInfo("[Inventory] Restored missing player pouch view.");
            }
            catch (Exception ex)
            {
                if (created != null) UnityEngine.Object.Destroy(created.gameObject);
                Logger.LogError($"[Inventory] Failed to restore player pouch view: {ex}");
            }
        }
    }

    internal sealed class TeammateCorpseEquipmentTabSearchPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(EquipmentTab), nameof(EquipmentTab.Show));
        }

        [PatchPostfix]
        private static void PatchPostfix(InventoryEquipment equipment)
        {
            if (TeammateCorpseLootGuard.IsTeammateCorpseEquipment(equipment))
            {
                TeammateCorpseLootGuard.MarkCorpseEquipmentVisible(equipment);
            }
        }
    }
}
