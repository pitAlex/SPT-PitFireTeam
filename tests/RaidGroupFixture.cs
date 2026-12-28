// Native UI stand-ins for Verify-InviteMemberCategories. The script compiles
// the production group reconciliation, removal, confirmation and launch code.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using EFT.UI.Matchmaker;
using pitTeam.Modules;

public enum WildSpawnType { bossKnight, followerBigPipe, followerBirdEye }
public enum ERaidMode { Online, Local, Coop }
public enum ERaidPlayerButton { RemovePlayer, WatchProfile }
public class Profile { }
public class RaidSettings { public ERaidMode RaidMode; public bool IsPveOffline; public string LocationId; }
public class TarkovApplication {
    public RaidSettings _raidSettings;
    public Profile Profile = new();
    public TarkovApplication GetClientBackEndSession() => this;
}
public class MatchMakerAcceptScreen { public int Pointer = 1; }
namespace Il2CppSystem { public delegate void Action(); }
namespace EFT.UI { public static class BaseContextInteractions { public static void RequestGlobalRedraw() { } } }
public class LiveGroup : List<RaidPlayer> {
    public LiveGroup ItemsChanged => this;
    private event Action Changed;
    public int Subscriptions => Changed?.GetInvocationList().Length ?? 0;
    public Il2CppSystem.Action Subscribe(Action callback) { Changed += callback; return () => Changed -= callback; }
    public void Notify() => Changed?.Invoke();
    public new void Add(RaidPlayer player) { base.Add(player); Notify(); }
    public new void RemoveAt(int index) { base.RemoveAt(index); Notify(); }
}
public class MatchmakerPlayersController {
    public int Pointer = 2;
    public RaidPlayer CurrentPlayer = new() { AccountId = "self" };
    public LiveGroup GroupPlayers = new();
    public MatchmakerPlayersController Group => this;
    public void RemoveOwner() { }
    public T TryCast<T>() where T : class => this as T;
}
public class RaidGroupContextInteractions {
    public RaidPlayer _selectedPlayer;
    public MatchmakerPlayersController _matchmakerPlayersController;
    public void ExecuteInteractionInternal(ERaidPlayerButton interaction) { }
}
public static class pitFireTeam {
    public static class Log { public static void LogWarning(string message) => throw new Exception(message); }
}
public static class SpawnHelper {
    public static List<string> spawnMemberIds = new(), spawnMemberIdsScav = new();
    public static List<WildSpawnType> spawnMemberIdsBoss = new();
    public static bool ScavSquad;
}
public static class MainMenuControllerPatch { public static List<RaidPlayer> GroupPlayers = new(); }
public static class TeammateGroupContextMenuButtonsPatch {
    public static bool IsTeammateAccountId(string id) =>
        id is "self" or "Knight" or "Pipe" or "Birdeye" or "regular" or "missingInfo" or "preview";
}
public static class SyntheticTeammateVisualHealth { public static void Ensure(RaidPlayer player, object health) { } }
public static class QuestCompanionPreview {
    public static bool IsPreview(string id) => id == "preview";
    public static void Remove() { }
    public static List<string> RolesFor(Profile profile, RaidSettings settings) => new();
    public static void RefreshAll(MatchmakerPlayersController controller, List<string> roles) => controller.GroupPlayers.Notify();
}
public static class SyntheticTeammateAutoJoinLoader {
    public static void EnsureLoaded(MatchmakerPlayersController controller) { }
    public static void RefreshLoadedTeammateVisuals(MatchmakerPlayersController controller, bool preserveVisualBindings) { }
}
public static class CompanionRaidPreparation {
    public static int Calls, Invalidations, Resets;
    public static string Removed;
    public static void InvalidateQuest() => Invalidations++;
    public static void Remove(string account) => Removed = account;
    public static void RemoveAll() { }
    public static void Reset() => Resets++;
    public static void Prepare(RaidSettings settings, IEnumerable<string> selected, List<string> questRoles) => Calls++;
}

public static class RaidGroupChecks {
    public static void Run(Action<bool,string> check) {
        var controller = new MatchmakerPlayersController();
        var group = controller.GroupPlayers;
        var selected = MainMenuControllerPatch.GroupPlayers;
        selected.Clear();
        var settings = new RaidSettings();
        var offline = new RaidSettings { RaidMode = ERaidMode.Coop };
        var screen = new MatchMakerAcceptScreen();
        var app = new TarkovApplication { _raidSettings = settings };
        group.Add(new() { AccountId = "self" });
        group.Add(new() { AccountId = "preview" });
        group.Add(new() { AccountId = "foreign" });
        CompanionAcceptScreenPreparation.Begin(screen, settings, offline, controller, app.Profile);
        CompanionAcceptScreenPreparation.Refresh(controller);
        CompanionAcceptScreenPreparation.Observe(controller);
        CompanionAcceptScreenPreparation.Observe(controller);
        check(group.Subscriptions == 1 && selected.Count == 0, "one listener, no self, quest or foreign selection");
        check(!SyntheticTeammateRaidGuard.TryForceLocalRaid(app, "test") && !settings.IsPveOffline, "solo launch unchanged");
        int calls = CompanionRaidPreparation.Calls, invalidations = CompanionRaidPreparation.Invalidations;
        var invite = new RaidPlayer { AccountId = "regular" };
        group.Add(invite);
        group.Notify();
        check(CompanionRaidPreparation.Calls == calls + 1 && selected.Single() == invite, "late invite and nested notifications prepare once");
        check(CompanionRaidPreparation.Invalidations == invalidations + 1, "late invite clears quest admission");
        check(settings.RaidMode == ERaidMode.Local && offline.RaidMode == ERaidMode.Local, "both Ready settings local");
        var context = new RaidGroupContextInteractions { _matchmakerPlayersController = controller, _selectedPlayer = invite };
        var prefix = typeof(ContextInteractionsPlayerRemovePatch).GetMethod("PatchPrefix", BindingFlags.Static | BindingFlags.NonPublic);
        bool AllowNative(ERaidPlayerButton button) => (bool)prefix.Invoke(null, new object[] { context, button });
        check(AllowNative(ERaidPlayerButton.WatchProfile) && selected.Count == 1, "other interactions unchanged");
        check(!AllowNative(ERaidPlayerButton.RemovePlayer) && !group.Contains(invite) && selected.Count == 0, "context removal clears selection");
        check(CompanionRaidPreparation.Removed == "regular" && !TeammateAutoJoinRuntime.FilterInviteCandidates(new[]{"regular"}).Any(), "removal releases kit and suppresses auto-join");
        check(settings.RaidMode == ERaidMode.Online && offline.RaidMode == ERaidMode.Coop, "restore both original modes");
        context._selectedPlayer = group[2];
        check(AllowNative(ERaidPlayerButton.RemovePlayer), "foreign removal stays native");
        group.Add(invite);
        check(TeammateAutoJoinRuntime.FilterInviteCandidates(new[]{"regular"}).Count == 1, "accepted re-invite clears suppression");
        CompanionAcceptScreenPreparation.End(new MatchMakerAcceptScreen());
        check(group.Subscriptions == 0 && selected.Count == 1 && CompanionRaidPreparation.Resets == 0, "Back detaches through another wrapper and preserves kit");
        check(SyntheticTeammateRaidGuard.TryForceLocalRaid(app, "test") && settings.IsPveOffline, "companion launch is local after screen closes");
        group.Add(new() { AccountId = "regular" });
        TeammateRaidGroup.Synchronize(controller);
        TeammateRaidGroup.SelectForSpawn(true);
        check(SpawnHelper.spawnMemberIds.Single() == "regular", "duplicate group entries spawn once");
        TeammateRaidGroup.SelectForSpawn(false);
        check(!SpawnHelper.spawnMemberIds.Any() && !SpawnHelper.spawnMemberIdsScav.Any(), "Scav squad opt-in preserved");
        SpawnHelper.ScavSquad = true;
        TeammateRaidGroup.SelectForSpawn(false);
        check(SpawnHelper.spawnMemberIdsScav.Single() == "regular", "Scav selection stays separate");
        group.RemoveAt(group.Count - 1);
        group.Add(new() { AccountId = "legacy", Id = "677c4e0cc7a538c4210d4d47" });
        TeammateRaidGroup.Synchronize(controller);
        TeammateRaidGroup.SelectForSpawn(true);
        check(SpawnHelper.spawnMemberIds.Single() == "regular" && SpawnHelper.spawnMemberIdsBoss.Single() == WildSpawnType.bossKnight, "legacy companion is not a second saved teammate");
        CompanionAcceptScreenPreparation.Abort(controller);
        check(!selected.Any() && !SpawnHelper.spawnMemberIds.Any() && !SpawnHelper.spawnMemberIdsBoss.Any() && CompanionRaidPreparation.Resets == 1, "abort clears pending launch");
        group.Clear();
        group.Add(new() { AccountId = "just-hired" });
        TeammateRaidGroup.Synchronize(controller, "just-hired");
        check(selected.Single().AccountId == "just-hired", "confirmed My Squad invite bypasses stale roster cache");
        context._selectedPlayer = group[0];
        check(ContextInteractionsPlayerRemovePatch.TryRemove(context, "just-hired") && !selected.Any(), "My Squad removal uses the same cleanup");
        group.Add(controller.CurrentPlayer);
        group.Add(invite);
        group.Add(invite);
        group.Add(new() { AccountId = "foreign" });
        TeammateRaidGroup.Synchronize(controller, "regular");
        group.Subscribe(() => TeammateRaidGroup.Synchronize(controller));
        TeammateRaidGroup.SelectForSpawn(true);
        SpawnHelper.spawnMemberIdsScav.Add("regular");
        check(ContextInteractionsPlayerRemovePatch.RemoveConfirmed(controller, "regular", permanentlyDeleted: true)
            && group.Select(p => p.AccountId).SequenceEqual(new[]{"self","foreign"}) && !selected.Any(),
            "Permanent deletion clears every matching live entry and preserves other players");
        check(!SpawnHelper.spawnMemberIds.Any() && !SpawnHelper.spawnMemberIdsScav.Any()
            && !TeammateAutoJoinRuntime.FilterInviteCandidates(new[]{"regular"}).Any()
            && CompanionRaidPreparation.Removed == "regular", "Deletion clears pending spawns, prepared gear and auto-join");
        check(!ContextInteractionsPlayerRemovePatch.RemoveConfirmed(controller, "self", permanentlyDeleted: true),
            "Deletion cannot remove the player");
        selected.Add(invite);
        check(ContextInteractionsPlayerRemovePatch.RemoveConfirmed(null, "regular", permanentlyDeleted: true) && !selected.Any(),
            "Deletion also clears stale selection when the matchmaker isn't loaded");
    }
}
