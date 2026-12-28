using EFT;
using EFT.UI;
using pitTeam.Components;
using HarmonyLib;
using SPTushonka.Reflection.Patching;
using System;
using System.Reflection;

namespace pitTeam.Patches
{
    internal class MenuScreenShowSquadControlPatch : ModulePatch
    {

        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(
                typeof(MenuScreen),
                "Show",
                new[] { typeof(EFT.UI.Matchmaker.MatchmakerPlayersController),
                    typeof(EFT.Expansions.ExpansionsPlayerInfo), typeof(EFT.GameModeDescriptor), typeof(Profile),
                    typeof(EFT.SeasonalRewards.SeasonalRewardController) });
        }

        [PatchPostfix]
        private static void PatchPostfix(MenuScreen __instance)
        {
            DefaultUIButton playerButton = __instance._playerButton;
            DefaultUIButton tradeButton = __instance._tradeButton;
            DefaultUIButton hideScreenButton = __instance._hideScreenButton;
            if (playerButton == null)
            {
                return;
            }

            SquadControlMenuUi.GetOrCreate(__instance).Initialize(__instance, playerButton, tradeButton, hideScreenButton);
        }
    }

    internal class MenuScreenReconnectVisibilitySquadControlPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(MenuScreen), nameof(MenuScreen.ChangeToReconnectionAvailable));
        }

        [PatchPostfix]
        private static void PatchPostfix(MenuScreen __instance)
        {
            __instance.GetComponent<SquadControlMenuUi>()?.SyncButtonVisibility();
        }
    }

    internal class MenuScreenMinimizedVisibilitySquadControlPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(MenuScreen), nameof(MenuScreen.ChangeScreenInGameStatus));
        }

        [PatchPostfix]
        private static void PatchPostfix(MenuScreen __instance)
        {
            __instance.GetComponent<SquadControlMenuUi>()?.SyncButtonVisibility();
        }
    }
}
