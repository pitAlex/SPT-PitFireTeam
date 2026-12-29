using EFT;
using EFT.UI;
using pitTeam.Components;
using HarmonyLib;
using SPTushonka.Reflection.Patching;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace pitTeam.Patches
{
    /// <summary>
    /// Shared entry point for injecting the "My Squad" button into the main menu.
    ///
    /// EFT 5.0 reworked the main menu: MenuScreen.Show gained a public virtual overload that
    /// takes a MainMenuBaseScreenController, the legacy five argument overload became private,
    /// and the menu buttons are wired while the screen wakes up. Every plausible entry point
    /// funnels through here and the injection retries until the buttons are available, so the
    /// entry shows up no matter which path the running build uses.
    /// </summary>
    internal static class MenuScreenSquadControlInjector
    {
        private static readonly List<MenuScreen> Pending = new List<MenuScreen>();
        private static Coroutine retryRoutine;

        internal static void Apply(MenuScreen screen, string source)
        {
            if (screen == null) return;

            if (TryInject(screen))
            {
                return;
            }

            pitFireTeam.Log.LogInfo($"[UI] My Squad control not injected yet via {source}: main menu buttons are not ready.");
            if (!Pending.Contains(screen))
            {
                Pending.Add(screen);
                StartRetry();
            }
        }

        internal static bool TryInject(MenuScreen screen)
        {
            if (screen == null) return false;

            DefaultUIButton playerButton = screen._playerButton;
            DefaultUIButton tradeButton = screen._tradeButton;
            DefaultUIButton hideScreenButton = screen._hideScreenButton;
            if (playerButton == null) return false;

            SquadControlMenuUi.GetOrCreate(screen).Initialize(screen, playerButton, tradeButton, hideScreenButton);
            pitFireTeam.Log.LogInfo(
                $"[UI] My Squad control injected into the main menu ({pitFireTeam.GetSocialUiText("SquadControlButton")}).");
            return true;
        }

        private static void StartRetry()
        {
            if (retryRoutine != null) return;

            pitFireTeam plugin = pitFireTeam.Instance;
            if (plugin == null) return;

            retryRoutine = plugin.StartCoroutine(RetryLoop());
        }

        private static IEnumerator RetryLoop()
        {
            // Ten seconds of retries is plenty for the main menu to finish waking up.
            for (int attempt = 0; attempt < 600 && Pending.Count > 0; attempt++)
            {
                yield return null;

                for (int index = Pending.Count - 1; index >= 0; index--)
                {
                    MenuScreen screen = Pending[index];
                    if (screen == null || TryInject(screen)) Pending.RemoveAt(index);
                }
            }

            retryRoutine = null;
        }
    }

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
            MenuScreenSquadControlInjector.Apply(__instance, "MenuScreen.Show(legacy)");
        }
    }

    /// <summary>
    /// EFT 5.0 reworked the main menu and added MenuScreen.Show(MainMenuBaseScreenController).
    /// The legacy five argument overload still exists but is no longer guaranteed to run,
    /// so bind the new entry point as well to keep the "My Squad" button reachable.
    /// </summary>
    internal class MenuScreenShowSquadControlV2Patch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            Type controllerType = typeof(MenuScreen).GetNestedType("MainMenuBaseScreenController");
            if (controllerType == null)
            {
                controllerType = AccessTools.TypeByName("EFT.UI.MenuScreen+MainMenuBaseScreenController")
                    ?? AccessTools.TypeByName("EFT.UI.MenuScreen/MainMenuBaseScreenController");
            }
            if (controllerType == null) return null;

            return AccessTools.Method(typeof(MenuScreen), "Show", new[] { controllerType });
        }

        [PatchPostfix]
        private static void PatchPostfix(MenuScreen __instance)
        {
            MenuScreenSquadControlInjector.Apply(__instance, "MenuScreen.Show(controller)");
        }
    }

    /// <summary>MenuScreen.Awake wires the main menu buttons, so it is the reliable hook.</summary>
    internal class MenuScreenAwakeSquadControlPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(MenuScreen), "Awake", Type.EmptyTypes);
        }

        [PatchPostfix]
        private static void PatchPostfix(MenuScreen __instance)
        {
            MenuScreenSquadControlInjector.Apply(__instance, "MenuScreen.Awake");
        }
    }

    /// <summary>MenuScreen.Init is called once the environment is attached to the menu.</summary>
    internal class MenuScreenInitSquadControlPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(MenuScreen), "Init", new[] { typeof(EnvironmentUI) });
        }

        [PatchPostfix]
        private static void PatchPostfix(MenuScreen __instance)
        {
            MenuScreenSquadControlInjector.Apply(__instance, "MenuScreen.Init");
        }
    }

    /// <summary>
    /// CommonUI owns the main menu screen instance, so its Awake is the earliest managed
    /// point where the menu is guaranteed to exist.
    /// </summary>
    internal class CommonUIAwakeSquadControlPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(CommonUI), "Awake", Type.EmptyTypes);
        }

        [PatchPostfix]
        private static void PatchPostfix(CommonUI __instance)
        {
            MenuScreenSquadControlInjector.Apply(__instance.MenuScreen, "CommonUI.Awake");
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
