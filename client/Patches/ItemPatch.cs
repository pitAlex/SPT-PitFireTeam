using EFT.InventoryLogic;
using EFT.UI;
using EFT;
using EFT.UI.DragAndDrop;
using Diz.LanguageExtensions;
using HarmonyLib;
using SPTushonka.Reflection.Patching;
using System.Collections.Generic;
using System.Reflection;

using ModSlotViewTP = EFT.UI.DragAndDrop.ModSlotView.TooltipData;

namespace pitTeam.Patches
{
    // Make all followers items unlootable
    internal class UnlootableComponentPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(UnlootableComponent), "IsUnlootableFrom");
        }

        [PatchPrefix]
        public static bool PatchPrefix(UnlootableComponent __instance, ref bool __result)
        {
            bool isBotEquipment = false;

            foreach (var items in Modules.InteractableObjects.GetStoredEquipment().Values)
            {
                foreach (var itemId in items)
                {
                    if (itemId == __instance.Item.Id)
                    {
                        isBotEquipment = true;
                        break;
                    }
                }
            }

            if (isBotEquipment)
            {
                // Teammate gear is physically lootable in every loadout-management mode.
                // Restricted anti-farming is enforced later by stripping protected
                // teammate item IDs from the extracted PMC profile.
                __result = false;
                return false;
            }

            return true;
        }
    }
    // Make all followers items unremovable
    internal class ModRaidModdablePatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.PropertyGetter(typeof(Mod), "RaidModdable");
        }

        [PatchPrefix]
        public static bool PatchPrefix(Mod __instance, ref bool __result)
        {
            bool isBotEquipment = false;

            foreach (var stack in Modules.InteractableObjects.GetStoredEquipment())
            {
                foreach (var itemId in stack.Value)
                {
                    if (itemId == __instance.Id)
                    {
                        isBotEquipment = true;
                        break;
                    }
                }

                if (isBotEquipment) break;
            }

            if (isBotEquipment)
            {
                // Allow the player to detach teammate weapon/armor mods in raid. In protected
                // modes those item IDs are non-retainable and removed on extraction instead.
                __result = true;
                return false;
            }
            // let original run
            return true;
        }
    }

}
