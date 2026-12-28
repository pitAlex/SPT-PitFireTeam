using EFT;
using EFT.InventoryLogic;
using Diz.LanguageExtensions;
using HarmonyLib;
using pitTeam.Modules;
using SPTushonka.Reflection.Patching;
using System;
using System.Reflection;

namespace pitTeam.Patches
{
    internal static class TeammateCorpseDogtagGuard
    {
        public static bool IsTeammateCorpseDogtag(Item item)
        {
            try
            {
                if (BossPlayers.Instance == null || item?.TryCast<Dogtag>() == null)
                {
                    return false;
                }

                Slot sourceSlot = item.CurrentAddress?.Container as Slot;
                if (sourceSlot == null ||
                    sourceSlot.ParentItem is not InventoryEquipment corpseEquipment ||
                    sourceSlot.ContainedItem?.Pointer != item.Pointer ||
                    !string.Equals(sourceSlot.ID, EquipmentSlot.Dogtag.ToString(), StringComparison.Ordinal))
                {
                    return false;
                }

                return TeammateCorpseIdentity.IsTeammateCorpseEquipment(corpseEquipment);
            }
            catch (Exception ex)
            {
                pitFireTeam.Log?.LogError("[Loot] Failed to check teammate corpse dogtag.");
                pitFireTeam.Log?.LogError(ex);
                return false;
            }
        }
    }

    internal sealed class TeammateCorpseDogtagMovePatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            // CanMoveDogtag shares a native address with unrelated methods on EFT 48982.
            return AccessTools.Method(typeof(ItemManipulator), nameof(ItemManipulator.Move),
                new[] { typeof(Item), typeof(ItemAddress), typeof(ItemController), typeof(bool) });
        }

        [PatchPrefix]
        private static bool PatchPrefix(Item item, ref OperationResult<MoveResult> __result)
        {
            // Move reads item.Parent before validation. A detached item has no
            // source address and the native getter throws through the IL2CPP hook.
            if (item != null && item.CurrentAddress == null)
            {
                __result = new GameWorld.ItemNotFoundError(item.Id);
                return false;
            }
            if (!TeammateCorpseDogtagGuard.IsTeammateCorpseDogtag(item))
            {
                return true;
            }

            __result = new ItemManipulator.ItemManuallyLockedError(item);
            return false;
        }
    }

    internal sealed class TeammateCorpseDogtagRemovePatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(
                typeof(EFT.InventoryLogic.ItemManipulator),
                nameof(EFT.InventoryLogic.ItemManipulator.Remove),
                new[] { typeof(Item), typeof(EFT.InventoryLogic.ItemController), typeof(bool) });
        }

        [PatchPrefix]
        private static bool PatchPrefix(Item item, bool simulate, ref Diz.LanguageExtensions.OperationResult<EFT.InventoryLogic.RemoveResult> __result)
        {
            if (!simulate || !TeammateCorpseDogtagGuard.IsTeammateCorpseDogtag(item))
            {
                return true;
            }

            __result = new EFT.InventoryLogic.ItemManipulator.ItemManuallyLockedError(item);
            return false;
        }
    }
}
