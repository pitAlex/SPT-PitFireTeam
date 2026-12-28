using BepInEx.Unity.IL2CPP;
using EFT.UI;
using HarmonyLib;
using System;
using System.Linq;

namespace pitTeam.Patches
{
    internal partial class OtherPlayerProfileScreenPatch
    {
        internal const string InterfaceBackportPluginId = "com.grifm0le.interface11backport";

        internal static void PatchInterfaceBackport(Harmony harmony)
        {
            if (!pitFireTeam.LegacyOptionalModHooksEnabled || !IL2CPPChainloader.Instance.Plugins.ContainsKey(InterfaceBackportPluginId))
                return;

            try
            {
                var show = AccessTools.DeclaredMethod(typeof(InventoryClothingSelectionPanel), nameof(InventoryClothingSelectionPanel.Show));
                var clothingCells = Harmony.GetPatchInfo(show)?.Postfixes.FirstOrDefault(patch =>
                    patch.owner == InterfaceBackportPluginId
                    && patch.PatchMethod.DeclaringType?.FullName == "Interface10.ClothingSlots10+ShowPatch"
                    && patch.PatchMethod.Name == "Postfix");
                if (clothingCells == null)
                {
                    pitFireTeam.Log.LogWarning("[UI] Interface11Backport clothing-cell patch could not be resolved.");
                    return;
                }

                harmony.Patch(clothingCells.PatchMethod, prefix: new HarmonyMethod(
                    typeof(OtherPlayerProfileScreenPatch), nameof(AllowInterfaceBackportClothingCells)));
            }
            catch (Exception ex)
            {
                pitFireTeam.Log.LogWarning($"[UI] Failed to install Interface11Backport teammate profile compatibility: {ex}");
            }
        }

        private static bool AllowInterfaceBackportClothingCells(InventoryClothingSelectionPanel __0)
        {
            // The same native panel supplies our clothing selectors and the cloned management rows.
            return ActiveProfileScreen == null || __0 == null || !__0.transform.IsChildOf(ActiveProfileScreen.transform);
        }
    }
}
