using System;
using System.Linq;
using System.Threading.Tasks;
using Comfort.Common;
using EFT;
using System.Text.Json;
using System.Text.Json.Nodes;
using pitTeam.Modules;
using pitTeam.Utils;
using SPTushonka.Common.Http;

namespace pitTeam.GoingRogue.Trading;

internal static class KnightSessionRefresh
{
    internal static async Task RefreshAsync()
    {
        await new UnityThread();
        if (!Singleton<ClientApplication<IEftSession>>.Instantiated) return;
        var app = Singleton<ClientApplication<IEftSession>>.Instance;
        var session = app?.GetClientBackEndSession();
        var profile = session?.Profile;
        var menu = app?.TryCast<TarkovApplication>()?._menuOperation;
        var book = menu?.QuestController?.Quests;
        // Startup synchronization precedes creation of the lobby controllers; the
        // normal login profile owns that case. Live mode changes have this book.
        if (profile == null) return;
        if (book == null) throw new InvalidOperationException("The lobby quest book is unavailable for Knight refresh.");
        if (book.ProfileId != profile.Id) throw new InvalidOperationException("Knight refresh quest profile does not match the session.");
        var mode = GameplayModeAddons.Current;
        var body = JsonNode.Parse(await Task.Run(() => RequestHandler.GetJson("/singleplayer/going-rogue/knight/session")));
        await new UnityThread();
        var state = body["data"];
        if ((int?)body["err"] != 0 || (string)state?["mode"] != mode.ToString() ||
            state?["unlocked"]?.GetValueKind() is not (JsonValueKind.True or JsonValueKind.False) ||
            state?["disabled"]?.GetValueKind() is not (JsonValueKind.True or JsonValueKind.False))
            throw new InvalidOperationException("Knight access refresh was not acknowledged for the active mode.");
        var templates = mode == GameplayMode.Allegiance ? await session.RequestQuestsTemplates(true) : null;
        await new UnityThread();
        if (GameplayModeAddons.Current != mode || app.GetClientBackEndSession()?.Pointer != session.Pointer || session.Profile?.Pointer != profile.Pointer ||
            menu.QuestController?.Quests?.Pointer != book.Pointer)
            throw new InvalidOperationException("Knight refresh session changed while loading.");
        if (!profile.TradersInfo.TryGetValue(pitTeam.Utils.Props.KnightTrader, out var info))
            throw new InvalidOperationException("Registered Knight trader is missing from the session profile.");
        // Native merge retains existing quest instances, statuses and counters.
        if (templates != null) book.AddTemplates(templates.Where(template => Quests.KnightQuestPolicy.Owns(template.Id)).ToNativeList());
        void Apply(Profile.TraderInfo target)
        {
            target.SetDisabled((bool)state["disabled"]);
            target.SetUnlocked((bool)state["unlocked"]);
            target.UpdateLevel();
        }
        Apply(info);
        var trader = session.Traders.FirstOrDefault(value => value.Id == pitTeam.Utils.Props.KnightTrader);
        if (trader?.Info != null && trader.Info.Pointer != info.Pointer) Apply(trader.Info);
        Logger.LogInfo($"[GoingRogue] Refreshed Knight session mode={mode} unlocked={info.Unlocked} disabled={info.Disabled}");
    }
}
