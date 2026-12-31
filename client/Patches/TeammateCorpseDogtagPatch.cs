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

                // IL2CPP can expose the slot as IContainer and its parent as Item.
                // Only protect the tag actually worn by the corpse, never collected cargo.
                var equipment = item.CurrentAddress?.Container?.ParentItem?.TryCast<InventoryEquipment>();
                return equipment?.GetSlot(EquipmentSlot.Dogtag)?.ContainedItem?.Pointer == item.Pointer &&
                       TeammateCorpseIdentity.IsTeammateCorpseEquipment(equipment);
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
            // EFT 48982 inlines the three-argument wrapper into several inventory actions.
            return AccessTools.Method(typeof(ItemManipulator), nameof(ItemManipulator.Remove),
                new[] { typeof(Item), typeof(ItemController), typeof(bool), typeof(bool) });
        }

        [PatchPrefix]
        private static bool PatchPrefix(Item item, bool ignoreRestrictions, ref OperationResult<RemoveResult> __result)
        {
            // Cover validation and execution. Preserve EFT's unrestricted cleanup path.
            if (ignoreRestrictions || !TeammateCorpseDogtagGuard.IsTeammateCorpseDogtag(item))
            {
                return true;
            }

            __result = new ItemManipulator.ItemManuallyLockedError(item);
            return false;
        }
    }
}
