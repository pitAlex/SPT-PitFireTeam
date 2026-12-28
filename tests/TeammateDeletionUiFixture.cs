using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NativeJson = Newtonsoft.Json.Linq;
using System.Text.Json.Nodes;
using EFT.UI;
using pitTeam.Patches;
using pitTeam.Modules;
using SPT.Common.Http;

namespace pitTeam
{
    static class pitFireTeam
    {
        public static readonly LogStub Log = new LogStub();
        public static string GetSocialUiText(string key) => key;
    }
    class LogStub { public void LogError(object value) { } public void LogWarning(object value) { } }
}
namespace EFT.UI
{
    class ItemUiContext
    {
        public static readonly ItemUiContext Instance = new ItemUiContext();
        public readonly SessionStub Session = new SessionStub();
        public readonly object _inventoryController = new object();
        public int Messages;
        public WindowStub ShowMessageWindow(string body, object acceptAction, object cancelAction, string caption, bool forceShow)
        { Messages++; return new WindowStub(); }
    }
    class SessionStub { public object Profile = new object(); public object RagFair = new object(); }
    class WindowStub { public Task WindowResult => Task.FromResult(true); }
}
static class LocalizationStub { public static string Localized(this string key) => key; }
namespace SPT.Common.Http
{
    static class RequestHandler
    {
        public static string Roster;
        public static string GetJson(string route) => Roster;
        public static string Response;
        public static TaskCompletionSource<bool> Pending;
        public static int Requests;
        public static string PostJson(string route, string body)
        { Requests++; Pending?.Task.GetAwaiter().GetResult(); return Response; }
    }
}
namespace pitTeam.Modules
{
    static class AddTeammateCreationFlow
    {
        public static readonly List<string> Toasts = new List<string>();
        public static void ShowToast(string value) { Toasts.Add(value); }
    }
    // The fixture uses the managed EFT converter for legacy FlatItem data.
    static class GameJson
    {
        public static string Serialize(object value) => JsonConvert.SerializeObject(value);
        public static T Deserialize<T>(string json) => typeof(T) == typeof(JsonType.FlatItem[])
            ? JsonConvert.DeserializeObject<T>(json, OtherPlayerProfileScreenPatch.GetDefaultJsonConverters())
            : System.Text.Json.JsonSerializer.Deserialize<T>(json, new System.Text.Json.JsonSerializerOptions { IncludeFields = true });
    }
    public struct UnityThread { public TaskAwaiter GetAwaiter() => Task.CompletedTask.GetAwaiter(); }
    static class TeammateDeletion
    {
        public static int? QuotedPrice;
        public static string Selected;
        public static Task DeleteSocialAsync(SocialNetwork network, UpdatableChatMember member, string accountId, int? price, Callback callback)
        {
            QuotedPrice = price;
            Selected = accountId;
            return Task.CompletedTask;
        }
        private static bool busy;
        private class DeleteResponse { public bool deleted, deliveryPending; public System.Text.Json.JsonElement playerStashItems; }
__DELETE_METHOD__
    }
}
namespace pitTeam.Patches
{
    delegate void Callback(FailedResult result);
    class FailedResult { public FailedResult(string message, int code) { } }
    class SocialNetwork { }
    class UpdatableChatMember { public string Id; public string AccountId; }
    static class SocialRemoval
    {
        public static void HandleExceptions(this Task task) => task.GetAwaiter().GetResult();
__SOCIAL_METHOD__
    }
    class FriendlyTeammateBodyResponse<T> { public int err; public string errmsg; public T data; }
    static class ContextInteractionsPlayerRemovePatch
    {
        public static readonly List<string> Removed = new();
        public static void RemoveConfirmed(object controller, string accountId, bool permanentlyDeleted)
        {
            if (permanentlyDeleted) Removed.Add(accountId);
        }
    }
    static class SocialNetworkClassPatch
    {
        public static int Refreshes;
        public static bool Fail;
        public static void RefreshFriendsList(bool force) { Refreshes++; if (Fail) throw new Exception("friends failure"); }
    }
    static class OtherPlayerProfileScreenPatch
    {
        public static bool LoadoutStashRefreshRequired;
        public static void RequireStashRefresh() => LoadoutStashRefreshRequired = true;
        public static bool Fail;
        public static int Refreshes;
        public static JsonType.FlatItem[] LastItems;
        // The native converter in EFT's default set is required to preserve raw upd/location JSON.
        public static JsonConverter[] GetDefaultJsonConverters() => new JsonConverter[] { new EFT.UnparsedDataConverter() };
        public static void ApplyServerSavedPlayerStash(object profile, object controller, object ragfair, JsonType.FlatItem[] items)
        { LastItems = items; Refreshes++; if (Fail) throw new Exception("stash failure"); }
        private static Exception CreateLiveStashRefreshException(string text) => new InvalidOperationException(text);
__STASH_METHODS__
        public static bool Matches(JsonType.FlatItem[] live, JsonType.FlatItem[] saved) => StashItemsMatch(live, saved);
        public static bool Same(JsonType.FlatItem live, JsonType.FlatItem saved) => FlatItemStateEquals(live, saved);
        public static JsonType.FlatItem[] Normalize(JsonType.FlatItem[] items, string root) => NormalizePlayerStashSnapshot(items, root);
        public static EFT.StashChangesResponse Delta(JsonType.FlatItem[] current, JsonType.FlatItem[] saved) =>
            BuildPlayerStashRefreshDelta(current, NormalizePlayerStashSnapshot(saved, current[0]._id.ToString()));
    }
}
namespace pitTeam.Components
{
    class SquadRosterEntry { public string AccountId = "123"; public bool PinnedRoster; }
    class Transform { public Transform parent => this; }
    class RectTransform { }
    class Image { }
    static class Il2CppType { public static Type Of<T>() => typeof(T); }
    class GameObject
    {
        public GameObject(params object[] args) { }
        public Transform transform = new();
        public bool Active;
        public void SetActive(bool active) => Active = active;
    }
    class SquadControlMenuUi
    {
        public static void TryGetMatchmakerController(out object controller) => controller = new();
        private static string GetSocialUiText(string key) => key;
        private static void RequestRosterRefreshOnNextInject() { }
        private GameObject removeConfirmOverlay = new();
        private GameObject rosterPanel = new();
        private void BuildRemoveConfirmOverlay(GameObject root, Transform parent, SquadRosterEntry entry)
        {
            ActiveDuringBuild = root.Active;
            if (FailBuild) throw new InvalidOperationException("Missing button");
        }
        public bool FailBuild, ActiveDuringBuild;
        public bool Open() { ShowRemoveConfirmOverlay(new()); return removeConfirmOverlay?.Active == true; }
        private readonly TaskCompletionSource<bool> rebuilt = new TaskCompletionSource<bool>();
        public int Destroyed;
        public int Rebuilds;
        private void Destroy(object value) { Destroyed++; }
        private void RebuildRosterTiles() { Rebuilds++; rebuilt.SetResult(removeConfirmOverlay == null); }
__OVERLAY_METHODS__
        public Task<bool> Remove() { RemoveTeammate(new SquadRosterEntry()); return rebuilt.Task; }
        public void Close() => CloseRemoveConfirmOverlay();
    }
}
class Program
{
    private static int checks;
    static void Check(bool value, string name) { if (!value) throw new Exception(name); checks++; }
    static int Main(string[] args)
    {
        AppDomain.CurrentDomain.AssemblyResolve += (_, eventArgs) => {
            string filename = new System.Reflection.AssemblyName(eventArgs.Name).Name + ".dll";
            foreach (string folder in new[] { "client/libs4.1", "client/libs", "client/libs4.1/spt4.1.0" }) {
                string path = Path.Combine(args[0], folder, filename);
                if (File.Exists(path)) return System.Reflection.Assembly.LoadFrom(path);
            }
            return null;
        };
        Run().GetAwaiter().GetResult();
        Console.WriteLine("PASS: " + checks + " deletion UI/stash checks. Unity click verification remains required.");
        return 0;
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    static async Task Run()
    {
        string root = "6613e1cf291a2e76b0026acc", bag = "6aac007aa1bee481ec48698f", cash = "6ac0792572a5de933052b087";
        Func<int, string> itemsJson = amount => "[{\"_id\":\"" + cash + "\",\"_tpl\":\"5449016a4bdc2d6f028b456f\",\"parentId\":\"" + bag + "\",\"slotId\":\"main\",\"upd\":{\"StackObjectsCount\":" + amount + "},\"location\":{\"x\":2,\"y\":3,\"r\":\"Horizontal\"}},{\"_id\":\"" + root + "\",\"_tpl\":\"5811ce772459770e9e5f9532\"},{\"_id\":\"" + bag + "\",\"_tpl\":\"59fb042886f7746c5005a7b2\",\"parentId\":\"" + root + "\",\"slotId\":\"hideout\"}]";
        Func<int, JsonType.FlatItem[]> parse = amount => JsonConvert.DeserializeObject<JsonType.FlatItem[]>(itemsJson(amount), OtherPlayerProfileScreenPatch.GetDefaultJsonConverters());
        var saved = parse(70000);
        var originalOrder = saved.Select(item => item._id.ToString()).ToArray();
        var normalized = OtherPlayerProfileScreenPatch.Normalize(saved, root);
        Check(normalized[0]._id.ToString() == root, "nested-first snapshot locates the actual stash root");
        Check(saved.Select(item => item._id.ToString()).SequenceEqual(originalOrder), "normalization preserves input order");
        Check(normalized.Select(item => item._id.ToString()).Distinct().Count() == 3, "normalization preserves all items exactly once");
        Check(normalized.Select(item => item._id.ToString()).SequenceEqual(
            OtherPlayerProfileScreenPatch.Normalize(normalized, root).Select(item => item._id.ToString())),
            "root-first normalization preserves stash item identities and ordering");
        bool rejected = false;
        try { OtherPlayerProfileScreenPatch.Normalize(saved.Where(item => item._id.ToString() != root).ToArray(), root); }
        catch (InvalidOperationException) { rejected = true; }
        Check(rejected, "missing stash root rejected before refreshing inventory");
        var current = OtherPlayerProfileScreenPatch.Normalize(parse(100000), root);
        var delta = OtherPlayerProfileScreenPatch.Delta(current, saved);
        Check(delta.change.Length == 1 && delta.change[0]._id.ToString() == cash, "nested-first money stack remains eligible for payment update");
        Check(delta.change[0].upd.JToken["StackObjectsCount"].Value<int>() == 70000, "native converter retains paid stack count");
        Check(delta.@new.Length == 0 && delta.del.Length == 0, "payment does not remove or re-add unchanged gear");
        Check(saved[0].location.JToken["x"].Value<int>() == 2, "native converter retains item location");
        JsonType.FlatItem[] ResourceItems(string value)
        {
            string body = itemsJson(70000).Replace("\"StackObjectsCount\":70000", "\"MedKit\":{\"HpResource\":" + value + "}");
            return OtherPlayerProfileScreenPatch.Normalize(JsonConvert.DeserializeObject<JsonType.FlatItem[]>(
                body, OtherPlayerProfileScreenPatch.GetDefaultJsonConverters()), root);
        }
        var fromGame = ResourceItems("220.0");
        var fromServer = ResourceItems("220");
        var same = OtherPlayerProfileScreenPatch.Delta(fromGame, fromServer);
        Check(same.change.Length == 0 && same.@new.Length == 0 && same.del.Length == 0,
            "Whole-number resource serialized as an integer needs no inventory update");
        Check(OtherPlayerProfileScreenPatch.Delta(fromGame, ResourceItems("219.99")).change.Length == 1,
            "Fractional resource loss is still a change");
        Check(OtherPlayerProfileScreenPatch.Delta(fromGame, ResourceItems("\"220\"")).change.Length == 1,
            "Text is not a resource number");
        var moved = ResourceItems("220");
        moved.Single(i => i._id.ToString() == cash).location.JToken["x"] = 4;
        var placement = OtherPlayerProfileScreenPatch.Delta(fromGame, moved);
        Check(placement.del.Length == 1 && placement.del[0]._id.ToString() == bag &&
            placement.@new.Select(i => i._id.ToString()).SequenceEqual(new[] { bag, cash }) &&
            placement.@new[1].location.JToken["x"].Value<int>() == 4,
            "Moving a nested item replaces the addressable bag tree at the requested position");
        // A server save may change only the representation of rotation. The
        // original comparison treated every item in such a grid as moved.
        JsonType.FlatItem[] GridItems(string location, int amount = 70000)
        {
            string body = itemsJson(amount).Replace("{\"x\":2,\"y\":3,\"r\":\"Horizontal\"}", location);
            return OtherPlayerProfileScreenPatch.Normalize(JsonConvert.DeserializeObject<JsonType.FlatItem[]>(
                body, OtherPlayerProfileScreenPatch.GetDefaultJsonConverters()), root);
        }
        var horizontal = GridItems("{\"x\":2,\"y\":32,\"r\":\"Horizontal\"}");
        var numeric = GridItems("{\"x\":2,\"y\":32,\"r\":0}");
        var vertical = GridItems("{\"x\":2,\"y\":32,\"r\":\"Vertical\"}");
        var numberedVertical = GridItems("{\"x\":2,\"y\":32,\"r\":1}");
        var searched = GridItems("{\"isSearched\":true,\"y\":32,\"x\":2,\"r\":0}");
        var returnedHorizontal = GridItems("{\"x\":2,\"y\":32,\"rotation\":false,\"r\":0}");
        var returnedVertical = GridItems("{\"x\":2,\"y\":32,\"rotation\":true,\"r\":1}");
        foreach (var pair in new[] { (horizontal, numeric), (vertical, numberedVertical), (searched, horizontal),
            (horizontal, returnedHorizontal), (vertical, returnedVertical) })
        {
            var equal = OtherPlayerProfileScreenPatch.Delta(pair.Item1, pair.Item2);
            Check(equal.@new.Length + equal.del.Length + equal.change.Length == 0, "equivalent grid needs no delta");
            Check(OtherPlayerProfileScreenPatch.Matches(pair.Item1, pair.Item2), "server rotation verifies after refresh");
            Check(OtherPlayerProfileScreenPatch.Same(pair.Item1[2], pair.Item2[2]), "editor baseline shares grid comparison");
        }
        Check(horizontal[2].location.JToken["r"].Type == JTokenType.String &&
            numeric[2].location.JToken["r"].Type == JTokenType.Integer && searched[2].location.JToken["isSearched"] != null,
            "comparison never modifies native input");
        foreach (var different in new[] {
            numberedVertical, GridItems("{\"x\":2,\"y\":31,\"r\":0}"), GridItems("{\"x\":1,\"y\":32,\"r\":0}"),
            GridItems("{\"x\":2,\"y\":32}"), GridItems("{\"x\":2,\"y\":32,\"r\":\"0\"}"),
            GridItems("{\"x\":2,\"y\":32,\"r\":0,\"isSearched\":false}"),
            GridItems("{\"x\":2,\"y\":32,\"r\":0,\"rotation\":true}"),
            GridItems("{\"x\":2,\"y\":32,\"r\":0,\"unknown\":1}") })
        {
            Check(!OtherPlayerProfileScreenPatch.Matches(horizontal, different), "changed placement cannot verify");
            var changed = OtherPlayerProfileScreenPatch.Delta(horizontal, different);
            Check(changed.del.Length == 1 && changed.@new.Length == 2, "changed placement still replaces containing tree");
        }
        Check(!OtherPlayerProfileScreenPatch.Matches(GridItems("0"), GridItems("1")), "cartridge index remains significant");
        Check(!OtherPlayerProfileScreenPatch.Matches(horizontal, GridItems("{\"x\":2,\"y\":32,\"r\":0}", 69999)),
            "grid equivalence cannot conceal a stack change");
        var otherSlot = GridItems("{\"x\":2,\"y\":32,\"r\":0}");
        otherSlot[2].slotId = "other";
        Check(!OtherPlayerProfileScreenPatch.Matches(horizontal, otherSlot), "changed slot still rejected");
        string bipod = "6ac0792572a5de933052b088";
        var withBipod = JsonConvert.DeserializeObject<JsonType.FlatItem[]>(
            itemsJson(70000).TrimEnd(']') + ",{\"_id\":\"" + bipod + "\",\"_tpl\":\"5888961624597754281f93f3\",\"parentId\":\"" + root +
            "\",\"slotId\":\"hideout\",\"location\":{\"x\":5,\"y\":40,\"r\":0}}]", OtherPlayerProfileScreenPatch.GetDefaultJsonConverters());
        var transfer = OtherPlayerProfileScreenPatch.Delta(normalized, withBipod);
        Check(transfer.@new.Length == 1 && transfer.@new[0]._id.ToString() == bipod &&
            transfer.del.Length == 0 && transfer.change.Length == 0, "One returned bipod produces one stash addition");
        RequestHandler.Response = "{\"err\":0,\"data\":{\"deleted\":true,\"playerStashItems\":" + itemsJson(70000) + "}}";
        Check(await pitTeam.Modules.TeammateDeletion.DeleteAsync("123"), "server-confirmed deletion succeeds");
        Check(OtherPlayerProfileScreenPatch.LastItems[0].upd.JToken["StackObjectsCount"].Value<int>() == 70000, "deletion fixture retains stack count");
        RequestHandler.Response = "{\"err\":0,\"data\":{\"deleted\":true,\"deliveryPending\":true,\"playerStashItems\":" + itemsJson(60000) + "}}";
        Check(await TeammateDeletion.DeleteAsync("456") && ContextInteractionsPlayerRemovePatch.Removed.Last() == "456"
            && OtherPlayerProfileScreenPatch.LastItems[0].upd.JToken["StackObjectsCount"].Value<int>() == 60000
            && AddTeammateCreationFlow.Toasts.Last() == "TeammateDeleteDeliveryFailed",
            "Pending courier still removes group member and refreshes the paid balance");
        RequestHandler.Response = "{\"err\":0,\"data\":{\"deleted\":true,\"playerStashItems\":" + itemsJson(70000) + "}}";
        OtherPlayerProfileScreenPatch.Fail = true;
        int before = SocialNetworkClassPatch.Refreshes;
        Check(await pitTeam.Modules.TeammateDeletion.DeleteAsync("123"), "stash refresh error still allows roster/overlay cleanup");
        Check(SocialNetworkClassPatch.Refreshes == before + 1, "stash failure still refreshes friends");
        Check(pitTeam.Modules.AddTeammateCreationFlow.Toasts.Last() == "LiveStashRefreshFailed", "stash error reports refresh failure rather than deletion failure");
        int requests = RequestHandler.Requests;
        Check(!await TeammateDeletion.DeleteAsync("456") && requests == RequestHandler.Requests,
            "Stale inventory blocks another deletion");
        OtherPlayerProfileScreenPatch.LoadoutStashRefreshRequired = false;
        var overlay = new pitTeam.Components.SquadControlMenuUi();
        Check(await overlay.Remove(), "production roster callback closes confirmation after accepted deletion despite stash failure");
        Check(overlay.Destroyed == 1 && overlay.Rebuilds == 1, "production callback destroys overlay and rebuilds roster once");
        var cancelled = new pitTeam.Components.SquadControlMenuUi();
        cancelled.Close(); cancelled.Close();
        Check(cancelled.Destroyed == 1 && cancelled.Rebuilds == 0, "close handler remains safe and idempotent independently of deletion");
        cancelled.FailBuild = true;
        Check(!cancelled.Open() && !cancelled.ActiveDuringBuild && cancelled.Destroyed == 2,
            "A broken confirmation never intercepts input and is destroyed");
        cancelled.FailBuild = false;
        Check(cancelled.Open() && !cancelled.ActiveDuringBuild, "Confirmation can open normally after a failed build");
        OtherPlayerProfileScreenPatch.LoadoutStashRefreshRequired = false;
        OtherPlayerProfileScreenPatch.Fail = false;
        SocialNetworkClassPatch.Fail = true;
        Check(await pitTeam.Modules.TeammateDeletion.DeleteAsync("123"), "friends refresh error still allows roster/overlay cleanup");
        SocialNetworkClassPatch.Fail = false;
        int stashRefreshes = OtherPlayerProfileScreenPatch.Refreshes;
        int removals = ContextInteractionsPlayerRemovePatch.Removed.Count;
        RequestHandler.Response = "{\"err\":1,\"errmsg\":\"TeammateDeleteInsufficientFunds\"}";
        Check(!await pitTeam.Modules.TeammateDeletion.DeleteAsync("123"), "insufficient funds keeps member");
        Check(OtherPlayerProfileScreenPatch.Refreshes == stashRefreshes && ItemUiContext.Instance.Messages == 1, "rejection leaves inventory unchanged and shows message");
        RequestHandler.Response = "{\"err\":0,\"data\":{\"deleted\":false}}";
        Check(!await pitTeam.Modules.TeammateDeletion.DeleteAsync("123"), "unconfirmed removal keeps member");
        Check(removals == ContextInteractionsPlayerRemovePatch.Removed.Count, "Unconfirmed removals preserve raid selection");
        RequestHandler.Response = "{\"err\":0,\"data\":{\"deleted\":true,\"playerStashItems\":" + itemsJson(70000) + "}}";
        RequestHandler.Pending = new TaskCompletionSource<bool>();
        var first = pitTeam.Modules.TeammateDeletion.DeleteAsync("123");
        Check(!await pitTeam.Modules.TeammateDeletion.DeleteAsync("123"), "concurrent removal is blocked");
        RequestHandler.Pending.SetResult(true);
        Check(await first, "first removal completes and releases busy guard");
        RequestHandler.Pending = null;
        var network = new pitTeam.Patches.SocialNetwork();
        var member = new UpdatableChatMember { AccountId = "123", Id = "profile" };
        RequestHandler.Roster = "[]";
        Check(SocialRemoval.AllowStockRemoval(network, member, null), "Regular friend uses stock deletion");
        RequestHandler.Roster = "[{\"Aid\":123,\"RecruitmentGearPrice\":30000}]";
        Check(!SocialRemoval.AllowStockRemoval(network, member, null) && TeammateDeletion.Selected == "123" &&
            TeammateDeletion.QuotedPrice == 30000, "Recruited teammate requires the quoted payment");
        RequestHandler.Roster = "{\"data\":[{\"id\":\"profile\",\"aid\":\"456\"}]}";
        Check(!SocialRemoval.AllowStockRemoval(network, member, null) && TeammateDeletion.Selected == "456" &&
            TeammateDeletion.QuotedPrice == null, "Free teammate still requires confirmation");
        RequestHandler.Roster = "{\"err\":1}";
        bool reported = false;
        Check(!SocialRemoval.AllowStockRemoval(network, member, _ => reported = true) && reported,
            "Unavailable roster blocks removal and reports failure");
        Check(await pitTeam.Modules.TeammateDeletion.DeleteAsync("124"), "subsequent removal is allowed");
        RequestHandler.Response = "{\"err\":0,\"data\":{\"deleted\":true,\"playerStashItems\":{}}}";
        Check(await TeammateDeletion.DeleteAsync("125") && OtherPlayerProfileScreenPatch.LoadoutStashRefreshRequired
            && ContextInteractionsPlayerRemovePatch.Removed.Last() == "125", "An unreadable item list cannot undo a confirmed removal");
        OtherPlayerProfileScreenPatch.LoadoutStashRefreshRequired = false;
        RequestHandler.Response = "{";
        Check(!await TeammateDeletion.DeleteAsync("126") && OtherPlayerProfileScreenPatch.LoadoutStashRefreshRequired
            && ContextInteractionsPlayerRemovePatch.Removed.Last() == "125", "An unreadable response blocks payment and keeps unconfirmed group state");
    }
}
