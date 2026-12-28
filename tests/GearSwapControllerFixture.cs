using System;
using System.Collections.Generic;
using Comfort.Common;
using EFT;
using EFT.InventoryLogic;
using EFT.InventoryLogic.Operations;
using pitTeam.Modules;
using Il2CppSystem = System;

namespace Comfort.Common
{
    public interface IResult { bool Succeed { get; } }
    public delegate void Callback(IResult result);
    public class FailedResult : IResult
    {
        public FailedResult(string message, int code) { }
        public bool Succeed => false;
    }
    public class SuccessfulResult : IResult
    {
        public static IResult New => new SuccessfulResult();
        public bool Succeed => true;
    }
}
namespace EFT
{
    public enum EOperationStatus { Started, Succeeded, Failed }
    public class Profile { }
    public class InventoryOperationDescriptor { }
}
namespace EFT.InventoryLogic
{
    public enum EquipmentSlot { FirstPrimaryWeapon, Holster, Backpack, Pockets, SecuredContainer }
    public class Slot { public object ParentItem; public bool Deleted; }
    public class Inventory { public object Equipment = new object(); }
    public interface IOperationResult { }
    public class TestMove : IOperationResult { public string From, To; }
    public class UnsupportedEdit : IOperationResult { }
    public class ItemController
    {
        public IntPtr Pointer;
        public bool Available = true;
        public bool CanExecute(IOperationResult result) => Available;
    }
    public class InventoryController : ItemController
    {
        public Inventory Inventory = new Inventory();
        public int ActiveEvents, BeginCount, CompleteCount;
        public InventoryController(Profile profile, bool examined) { }
        public ushort GetAndIncrementNextOperationId() => 1;
        public virtual bool IsAllowedToSeeSlot(Slot slot, EquipmentSlot name) => true;
        public virtual bool IsAllowedToSeeEquipmentSlot(Slot slot, EquipmentSlot name) => true;
        public virtual AbstractOperation ConvertOperationResultToOperation(IOperationResult result) => new NativeOperation(this);
        public virtual void Execute(AbstractOperation operation, Callback callback) => throw new Exception("Native execution is forbidden");
        private sealed class NativeOperation : AbstractOperation
        {
            // Mirrors AbstractAsyncOperation's native constructor-side Begin notification.
            internal NativeOperation(InventoryController owner) : base(1, owner) { owner.ActiveEvents++; owner.BeginCount++; }
            public override void ExecuteInternal(Callback callback) { }
            public override InventoryOperationDescriptor ToDescriptor() => null;
            public override BaseInventoryCommand ToBaseInventoryCommand(string ownerId) => null;
            public override void Dispose() { }
        }
    }
}
namespace EFT.InventoryLogic.Operations
{
    public class BaseInventoryCommand { }
    public abstract class AbstractOperation
    {
        public EOperationStatus Status;
        protected AbstractOperation(ushort id, InventoryController controller) { }
        public abstract void ExecuteInternal(Callback callback);
        public abstract InventoryOperationDescriptor ToDescriptor();
        public abstract BaseInventoryCommand ToBaseInventoryCommand(string ownerId);
        public abstract void Dispose();
    }
}
namespace pitTeam
{
    static class pitFireTeam { internal static string GetSocialUiText(string key) => key; }
}
namespace pitTeam.Modules
{
    static class Logger { internal static void LogInfo(string message) { } }
    class GearSwapEdit
    {
        internal TestMove Move;
        internal static GearSwapEdit Capture(IOperationResult result) => result is TestMove move
            ? new GearSwapEdit { Move = move } : throw new InvalidOperationException();
    }
    class TeammateGearSwap
    {
        internal List<TestMove> Edits = new List<TestMove>();
        internal static TeammateGearSwap Current;
        internal bool CommandLoot;
        internal GearSwapInventoryController PlayerDraft, BotDraft;
        internal bool Applying;
        internal object FollowerEquipment = new object();
        internal static HashSet<EquipmentSlot> VisibleSlots = new HashSet<EquipmentSlot> { EquipmentSlot.FirstPrimaryWeapon, EquipmentSlot.Holster, EquipmentSlot.Pockets };
        internal bool AllowBackpackSwap;
        internal bool CanSeeFollowerSlot(EquipmentSlot slot) => VisibleSlots.Contains(slot) ||
            (AllowBackpackSwap && slot == EquipmentSlot.Backpack);
        internal Dictionary<string, string> Slots = new Dictionary<string, string>
        {
            ["botPrimary"] = "botGun", ["botSecondary"] = "botSpare", ["playerSecondary"] = "playerGun",
            ["botHolster"] = "botPistol", ["playerHolster"] = "playerPistol",
            ["botPocket"] = "botAmmo", ["playerBackpackCell"] = "playerSupply", ["botBackpackCell"] = "botLoot"
        };
        internal void Stage(GearSwapEdit edit, InventoryController controller)
        {
            if (Slots.ContainsKey(edit.Move.To)) throw new InvalidOperationException("Occupied");
            string item = Slots[edit.Move.From];
            Slots.Remove(edit.Move.From); Slots.Add(edit.Move.To, item);
            Edits.Add(edit.Move);
            // Same notification pair as the production Stage method.
            controller.BeginCount++; controller.ActiveEvents++;
            controller.CompleteCount++; controller.ActiveEvents--;
        }
    }
}
static class GearSwapControllerFixture
{
    class GridView { internal ItemController _itemController; }
    /* NATIVE PREFIX */
    /* GRID PREFIX */
    static int assertions;
    static void Check(bool value, string name) { if (!value) throw new Exception(name); assertions++; }
    static GearSwapInventoryController New() => new GearSwapInventoryController(new Profile()) { Session = new TeammateGearSwap() };
    static void Move(GearSwapInventoryController controller, string from, string to)
    {
        var operation = controller.ConvertOperationResultToOperation(new TestMove { From = from, To = to });
        Check(controller.ActiveEvents == 0, "conversion must not reserve the item or slot");
        bool success = false;
        controller.Execute(operation, result => success = result.Succeed);
        Check(success, "move accepted: " + from + " -> " + to);
        Check(controller.ActiveEvents == 0, "completed move leaves no stale busy markers");
        Check(controller.BeginCount == controller.CompleteCount, "every Begin has exactly one completion");
        Check(operation.Status == EOperationStatus.Succeeded, "successful draft token completed");
    }
    static void CheckGridDrops()
    {
        var player = New();
        var session = player.Session;
        session.PlayerDraft = player;
        player.Pointer = new IntPtr(21);
        session.BotDraft = new GearSwapInventoryController(new Profile()) { Session = session, Pointer = new IntPtr(22) };
        var grid = new GridView { _itemController = new ItemController { Pointer = player.Pointer } };
        var offer = new TestMove { From = "playerBackpackCell", To = "offer" };
        Il2CppSystem.Threading.Tasks.Task task = null;
        Check(GridPrefix(grid, offer, ref task) && task == null, "normal inventory stays native");
        TeammateGearSwap.Current = session;
        session.CommandLoot = true;
        Check(GridPrefix(grid, offer, ref task), "headless loot stays native");
        session.CommandLoot = false;
        grid._itemController.Pointer = new IntPtr(23);
        Check(GridPrefix(grid, offer, ref task) && task == null, "live grid stays native while editor is open");
        grid._itemController.Pointer = player.Pointer;
        Check(!GridPrefix(grid, offer, ref task) && task is System.Threading.Tasks.Task<IResult> result &&
            result.IsCompleted && result.Result.Succeed, "Give Gear grid completes with a successful result");
        Check(session.Edits.Count == 1 && session.Slots["offer"] == "playerSupply", "one grid offer recorded once");
        Check(!GridPrefix(grid, new UnsupportedEdit(), ref task) && !((System.Threading.Tasks.Task<IResult>)task).Result.Succeed &&
            session.Edits.Count == 1, "failed grid action does not fall back or record an edit");

        session.Edits.Clear();
        session.Slots["Headwear"] = "MICH";
        session.Slots["newHelmet"] = "Killa";
        var live = new Dictionary<string, string>(session.Slots);
        grid._itemController.Pointer = session.BotDraft.Pointer;
        Check(!GridPrefix(grid, new TestMove { From = "Headwear", To = "bag" }, ref task),
            "helmet to backpack intercepted");
        bool success = false;
        Check(!Prefix(player, new TestMove { From = "newHelmet", To = "Headwear" }, r => success = r.Succeed)
            && success, "replacement helmet recorded through the slot path");
        Check(live["Headwear"] == "MICH" && session.Edits.Count == 2, "draft leaves live helmet untouched before replay");
        foreach (var edit in session.Edits)
        {
            live.Add(edit.To, live[edit.From]);
            live.Remove(edit.From);
        }
        Check(live["Headwear"] == "Killa" && live["bag"] == "MICH" && !live.ContainsKey("newHelmet"),
            "grid removal replays before the slot move");
        Check(session.BotDraft.BeginCount == 1 && session.BotDraft.CompleteCount == 1 &&
            player.BeginCount == 2 && player.CompleteCount == 2, "one event pair per grid or slot edit");
        TeammateGearSwap.Current = null;
    }

    static void Main(string[] args)
    {
        var controller = New();
        if (args.Length > 0 && args[0] == "--expect-native-regression")
        {
            var native = controller.ConvertOperationResultToOperation(new TestMove { From = "botPrimary", To = "backpack" });
            Check(controller.ActiveEvents == 1, "native wrapper begins an event in its constructor");
            controller.Execute(native, _ => { });
            Check(controller.ActiveEvents == 1 && controller.BeginCount == 2 && controller.CompleteCount == 1,
                "old wrapper reproduces the leftover busy event after one move");
            Console.WriteLine("Reproduced old wrapper regression: two Begin notifications, only one completion.");
            return;
        }
        CheckGridDrops();
        var session = controller.Session;
        session.PlayerDraft = controller;
        session.BotDraft = new GearSwapInventoryController(new Profile()) { Session = session };
        controller.Pointer = new IntPtr(10);
        session.BotDraft.Pointer = new IntPtr(20);
        var player = new ItemController { Pointer = controller.Pointer };
        var bot = new ItemController { Pointer = session.BotDraft.Pointer };
        var offer = new TestMove { From = "playerBackpackCell", To = "donation" };
        int completions = 0;
        Callback success = r => { Check(r.Succeed, "native draft accepted"); completions++; };
        Callback failure = r => { Check(!r.Succeed, "invalid draft rejected"); completions++; };
        Check(Prefix(player, offer, success), "no editor passes through");
        TeammateGearSwap.Current = session;
        Check(Prefix(new ItemController { Pointer = new IntPtr(30) }, offer, success), "live controller passes through");
        session.CommandLoot = true;
        Check(Prefix(player, offer, success), "headless loot passes through");
        session.CommandLoot = false;
        Check(!Prefix(player, offer, success) && session.Slots["donation"] == "playerSupply", "Give Gear records native move");
        Check(!Prefix(bot, new TestMove { From = "botPocket", To = "playerPocket" }, success) &&
            session.Slots["playerPocket"] == "botAmmo", "Swap Gear records follower move");
        session.Applying = true;
        Check(!Prefix(player, offer, failure), "no reentrant native move during Apply");
        session.Applying = false;
        controller.Available = false;
        Check(!Prefix(player, new TestMove { From = "donation", To = "free" }, failure), "native availability required");
        controller.Available = true;
        Check(!Prefix(player, new UnsupportedEdit(), failure), "unsupported action cannot run natively");
        Check(completions == 5 && session.Slots["donation"] == "playerSupply", "one callback per intercepted move, no lost offer");
        Check(controller.BeginCount == 1 && controller.CompleteCount == 1 &&
            session.BotDraft.BeginCount == 1 && session.BotDraft.CompleteCount == 1, "one event pair per accepted native move");
        TeammateGearSwap.Current = null;
        Check(Prefix(bot, offer, success), "closed draft is detached");
        controller = New();
        Move(controller, "botPrimary", "backpack");
        Move(controller, "playerSecondary", "botPrimary");
        Check(controller.Session.Slots["botPrimary"] == "playerGun", "player secondary replaces bot primary");
        controller = New();
        Move(controller, "botPrimary", "backpack");
        Move(controller, "botSecondary", "botPrimary");
        Check(controller.Session.Slots["botPrimary"] == "botSpare", "bot secondary moves to primary");
        controller = New();
        Move(controller, "botPrimary", "backpack");
        Move(controller, "backpack", "botPrimary");
        Check(controller.Session.Slots["botPrimary"] == "botGun", "original gun can return to primary");
        controller = New();
        Move(controller, "botHolster", "backpack");
        Move(controller, "playerHolster", "botHolster");
        Check(controller.Session.Slots["botHolster"] == "playerPistol", "player pistol replaces bot holster pistol");
        Move(controller, "botHolster", "playerHolster");
        Move(controller, "backpack", "botHolster");
        Check(controller.Session.Slots["botHolster"] == "botPistol", "original pistol returns to holster without stale busy markers");
        Move(controller, "botPocket", "playerPocket");
        Move(controller, "playerBackpackCell", "botPocket");
        Move(controller, "botBackpackCell", "playerBackpackCell");
        Move(controller, "botPocket", "botBackpackCell");
        Move(controller, "playerPocket", "botPocket");
        Check(controller.Session.Slots["botPocket"] == "botAmmo" &&
            controller.Session.Slots["botBackpackCell"] == "playerSupply" &&
            controller.Session.Slots["playerBackpackCell"] == "botLoot", "repeated staged pocket/backpack transfers preserve all identities");
        var rejected = controller.ConvertOperationResultToOperation(new UnsupportedEdit());
        bool failed = false;
        controller.Execute(rejected, result => failed = !result.Succeed);
        Check(failed && controller.ActiveEvents == 0, "unsupported action leaves no busy event");
        Check(rejected.Status == EOperationStatus.Failed, "rejected token completed");
        int callbackCount = 0;
        var callbackThrows = controller.ConvertOperationResultToOperation(new TestMove { From = "botSecondary", To = "freeCell" });
        try { controller.Execute(callbackThrows, result => { callbackCount++; throw new ApplicationException("UI subscriber"); }); }
        catch (ApplicationException) { }
        Check(callbackCount == 1, "throwing completion callback must never be invoked twice");
        Check(callbackThrows.Status == EOperationStatus.Succeeded, "UI callback cannot change committed draft outcome");
        controller.Execute(callbackThrows, result => Check(!result.Succeed, "completed token cannot replay"));
        var occupied = controller.ConvertOperationResultToOperation(new TestMove { From = "botSecondary", To = "botPrimary" });
        failed = false;
        controller.Execute(occupied, result => failed = !result.Succeed);
        Check(failed && controller.ActiveEvents == 0, "rejected move leaves no busy event");
        controller.Session.Applying = true;
        var duringApply = controller.ConvertOperationResultToOperation(new TestMove { From = "botPrimary", To = "backpack" });
        controller.Execute(duringApply, result => failed = !result.Succeed);
        Check(failed && controller.ActiveEvents == 0, "Apply-time edit rejected without busy event");
        controller.Session.Applying = false;
        controller.Execute(duringApply, result => Check(!result.Succeed, "rejected Apply-time token cannot replay later"));
        var followerSlot = new Slot { ParentItem = controller.Session.FollowerEquipment };
        Check(controller.IsAllowedToSeeSlot(followerSlot, EquipmentSlot.Holster), "recruited container holster visible");
        Check(controller.IsAllowedToSeeEquipmentSlot(followerSlot, EquipmentSlot.Holster), "recruited equipment holster visible");
        Check(!controller.IsAllowedToSeeSlot(followerSlot, EquipmentSlot.Backpack), "recruited container backpack hidden");
        Check(!controller.IsAllowedToSeeEquipmentSlot(followerSlot, EquipmentSlot.Backpack), "recruited equipment backpack hidden");
        controller.Session.AllowBackpackSwap = true;
        Check(controller.IsAllowedToSeeSlot(followerSlot, EquipmentSlot.Holster), "spawned container holster visible");
        Check(controller.IsAllowedToSeeEquipmentSlot(followerSlot, EquipmentSlot.Holster), "spawned equipment holster visible");
        Check(controller.IsAllowedToSeeSlot(followerSlot, EquipmentSlot.Backpack), "spawned container backpack visible");
        Check(controller.IsAllowedToSeeEquipmentSlot(followerSlot, EquipmentSlot.Backpack), "spawned equipment backpack visible");
        Check(controller.IsAllowedToSeeSlot(followerSlot, EquipmentSlot.Pockets), "normal pocket container visible");
        Check(controller.IsAllowedToSeeEquipmentSlot(followerSlot, EquipmentSlot.Pockets), "normal pocket visibility consistent");
        Check(!controller.IsAllowedToSeeSlot(followerSlot, EquipmentSlot.SecuredContainer), "secure container remains hidden");
        followerSlot.Deleted = true;
        Check(!controller.IsAllowedToSeeSlot(followerSlot, EquipmentSlot.Holster), "deleted container holster remains hidden");
        Check(!controller.IsAllowedToSeeEquipmentSlot(followerSlot, EquipmentSlot.Holster), "deleted equipment holster remains hidden");
        Check(!controller.IsAllowedToSeeSlot(followerSlot, EquipmentSlot.Backpack), "deleted backpack slots remain hidden");
        Check(!controller.IsAllowedToSeeSlot(followerSlot, EquipmentSlot.Pockets), "deleted pocket slots remain hidden");
        Check(controller.IsAllowedToSeeSlot(new Slot(), EquipmentSlot.Backpack), "player backpack visibility unaffected");
        Check(controller.IsAllowedToSeeSlot(new Slot(), EquipmentSlot.Pockets), "player pocket visibility unaffected");
        Check(controller.IsAllowedToSeeSlot(new Slot(), EquipmentSlot.SecuredContainer), "player secure container visibility unaffected");
        controller.Session = null;
        duringApply.Dispose();
        Check(controller.ActiveEvents == 0, "cancel/disposal never starts an inventory operation");
        Console.WriteLine("Gear Swap controller: " + assertions + " assertions passed.");
    }
}
