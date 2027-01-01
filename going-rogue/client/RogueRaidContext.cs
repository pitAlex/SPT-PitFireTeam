using System;
using System.Collections.Generic;
using System.Linq;
using EFT;
using EFT.InventoryLogic;
using HarmonyLib;
using pitTeam.Components;
using pitTeam.Modules;
using pitTeam.Patches;
using SPTushonka.Common.Http;

namespace pitTeam.GoingRogue;

// Selected saved profiles have generated IDs, so legacy hardcoded boss IDs cannot
// establish raid allegiance. Resolve their existing roster metadata once at setup.
internal static class RogueRaidContext
{
    private static readonly HashSet<BotOwner> Converting = new();
    // Death processing may outlast the live follower registry.
    private static readonly HashSet<string> GoonCompanions = new(StringComparer.Ordinal);
    private static readonly RogueSelectionState Selection = new();
    internal static bool IsPresent => Selection.HasRogues || Converting.Count > 0;
    internal static bool HasGoons => Selection.HasGoons || Converting.Any(bot => RogueRosterSelection.IsGoonRole(bot?.Profile?.Info?.Settings?.Role.ToString()));
    internal static void ResolveSelection(string json) => Selection.Resolve(json);
    internal static void Reset()
    {
        Selection.Begin(Array.Empty<string>());
        Converting.Clear();
        GoonCompanions.Clear();
        Combat.GoonPushLeadership.Reset();
        Quests.KnightQuestRuntime.Reset();
    }

    [HarmonyPatch(typeof(Player), nameof(Player.SetDogtagInfo))]
    internal static class CompanionDogtagPatch
    {
        private static bool Prefix(Player __instance)
        {
            // Goons keep their native kits even when presented as the leader's PMC side.
            if (GoonCompanions.Count == 0 || !GoonCompanions.Contains(__instance.ProfileId)) return true;
            var equipment = __instance.Profile?.Inventory?.Equipment;
            return equipment == null || equipment.GetSlot(EquipmentSlot.Dogtag)?.ContainedItem != null;
        }
    }

    [HarmonyPatch(typeof(EftClientBackendSession), nameof(EftClientBackendSession.SendRaidSettings))]
    internal static class RaidSelectionPatch
    {
        private static void Prefix(RaidSettings settings)
        {
            Reset();
            if (GameplayModeAddons.Current != GameplayMode.Allegiance || !settings.IsPmc) return;
            var accounts = new HashSet<string>(MainMenuControllerPatch.GroupPlayers.Select(player => player.AccountId));
            Selection.Begin(accounts);
            if (accounts.Count == 0) return;
            try
            {
                string roster = RequestHandler.GetJson("/client/game/bot/followerdetails");
                Selection.Resolve(roster);
            }
            catch (Exception ex) { Logger.LogError($"[GoingRogue] Selected roles unresolved; Goons remain blocked pending spawn preflight: {ex}"); }
        }
    }

    // Also covers debug/recruited companions: Core conversion reads allegiance before
    // adding the follower to its registry. Keep this context only across that call.
    [HarmonyPatch(typeof(BossPlayers), nameof(BossPlayers.AddFollower))]
    internal static class FollowerConversionPatch
    {
        private static void Postfix(BotOwner bot, pitAIBossPlayer player, BotFollowerPlayer __result, bool __state)
        {
            if (__result == null) return;
            if (__state && RogueRosterSelection.IsGoonRole(bot.Profile.Info.Settings.Role.ToString()) &&
                !string.IsNullOrEmpty(bot.ProfileId))
                GoonCompanions.Add(bot.ProfileId);
            Quests.KnightQuestRuntime.RegisterKnight(bot, player?.realPlayer);
        }
        private static void Prefix(BotOwner bot, pitAIBossPlayer player, ref bool __state)
        {
            __state = GameplayModeAddons.Current == GameplayMode.Allegiance && player?.realPlayer?.IsYourPlayer == true &&
                RogueRosterSelection.IsRole(bot?.Profile?.Info?.Settings?.Role.ToString()) && Converting.Add(bot);
        }
        private static void Finalizer(BotOwner bot, bool __state)
        {
            if (__state) Converting.Remove(bot);
        }
    }
}
