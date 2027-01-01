using System;
using System.Collections.Generic;
using System.Reflection;

class Native
{
    internal object Pointer = new object();
    public T TryCast<T>() where T : class => this as T;
}
class Item : Native { }
class CompoundItem : Item { public Slot[] Slots; }
class Slot : Native
{
    public bool Deleted, IsSpecial;
    public Item ContainedItem, ParentItem;
}
enum EquipmentSlot { Pockets }
enum EPlayerSide { Usec, Savage }
class InventoryEquipment : Native
{
    public ItemAddress CurrentAddress;
    public Slot Pockets = new Slot();
    public Slot GetSlot(EquipmentSlot slot) => Pockets;
}
class ItemAddress { public Native Container; }
class InventoryController : Native
{
    public string ID = "local";
    public InventoryEquipment RootItem => Equipment;
    public ItemAddress CreateItemAddress() => new ItemAddress { Container = this };
    public InventoryController Inventory => this;
    public InventoryEquipment Equipment = new InventoryEquipment();
}
class GamePlayerOwner
{
    public static GamePlayerOwner MyPlayer = new GamePlayerOwner();
    public EPlayerSide Side;
    public InventoryController InventoryController = new InventoryController();
    public GamePlayerOwner HealthController => this;
    public bool IsAlive = true;
    public GamePlayerOwner Profile => this;
    public InventoryController Inventory => InventoryController;
}
class ContainersPanel
{
    public Dictionary<EquipmentSlot, SlotView> _slotViews = new Dictionary<EquipmentSlot, SlotView>();
}
class ItemContext { }
class SkillManager { }
namespace EFT.UI.Insurance { class InsuranceCompany { } }
class TeammateCorpseLootGuard
{
    public static bool IsTeammateCorpseEquipment(InventoryEquipment equipment) => false;
    public static void MarkCorpseEquipmentVisible(InventoryEquipment equipment) { }
}
class Logger
{
    public static void LogWarning(string message) { }
    public static void LogInfo(string message) { }
    public static void LogError(string message) => throw new Exception(message);
}
class GameObject
{
    internal bool Active = true;
    internal bool activeSelf => Active;
    internal void SetActive(bool value) => Active = value;
}
class Transform
{
    internal GameObject gameObject = new GameObject();
    public List<SlotView> Children = new List<SlotView>();
    public IEnumerable<T> GetComponentsInChildren<T>(bool inactive) => Children as IEnumerable<T>;
}
class SlotView : Native { public Slot Slot; }
class SearchableSlotView : SlotView
{
    internal Transform _specSlotsPanel = new Transform();
    internal GameObject NormalGrid = new GameObject();
    public bool _showSlots;
    public int Creates;
    public void CreateSlots(Item item)
    {
        Creates++;
        if (!_showSlots) return;
        foreach (var slot in ((CompoundItem)item).Slots)
            if (slot.IsSpecial && !slot.Deleted) _specSlotsPanel.Children.Add(new SlotView { Slot = slot });
        _specSlotsPanel.gameObject.SetActive(true);
    }
}
class TeammateGearSwap
{
    internal static TeammateGearSwap Current;
    internal Item FollowerPockets;
    internal bool IsFollowerPockets(Item item) => item != null && ReferenceEquals(item, FollowerPockets);
}
abstract class ModulePatch { protected abstract MethodBase GetTargetMethod(); }
class PatchPrefix : Attribute { }
class PatchPostfix : Attribute { }
static class AccessTools
{
    internal static MethodInfo Method(Type type, string name) => type.GetMethod(name);
}

/* POCKETS PATCH */

static class GearSwapPocketsFixture
{
    static void EnsurePlayerPouch(params object[] args) { }
    /* PLAYER POCKETS */
    static int assertions;
    static void Check(bool value, string name) { if (!value) throw new Exception(name); assertions++; }
    static bool Prefix(SearchableSlotView view, Item item) => (bool)typeof(GearSwapPocketSpecialSlotsPatch)
        .GetMethod("Prefix", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { view, item });
    static void Main()
    {
        var pockets = new Item();
        var view = new SearchableSlotView();
        Check(Prefix(view, pockets), "no session leaves native presentation unchanged");
        Check(view._specSlotsPanel.gameObject.Active && view.NormalGrid.Active, "outside editor no UI suppression");
        TeammateGearSwap.Current = new TeammateGearSwap { FollowerPockets = pockets };
        Check(!Prefix(view, pockets), "cloned follower pockets skip special panel creation");
        Check(!view._specSlotsPanel.gameObject.Active, "follower special panel hidden");
        Check(view.NormalGrid.Active, "normal pocket grids remain visible");
        view._specSlotsPanel = new Transform();
        Check(Prefix(view, new Item()), "player pockets, bags and live roots retain native presentation");
        Check(view._specSlotsPanel.gameObject.Active, "unrelated panel not hidden");
        Check(Prefix(view, null), "empty slot remains native");
        view._specSlotsPanel = null;
        Check(!Prefix(view, pockets), "missing special panel safe");
        TeammateGearSwap.Current = null;
        Check(Prefix(view, pockets), "closed editor removes special panel exception");
        var player = GamePlayerOwner.MyPlayer;
        var controller = player.InventoryController;
        var equipment = controller.Equipment;
        var old = new InventoryController { Equipment = equipment };
        var stale = equipment.CurrentAddress = old.CreateItemAddress();
        void Bind() => PatchPrefix(equipment, controller, true);
        PatchPrefix(equipment, controller, false);
        Check(equipment.CurrentAddress == stale, "menu owner unchanged");
        PatchPrefix(equipment, old, true);
        Check(equipment.CurrentAddress == stale, "foreign panel controller unchanged");
        player.IsAlive = false;
        Bind();
        Check(equipment.CurrentAddress == stale, "dead player unchanged");
        player.IsAlive = true;
        player.Side = EPlayerSide.Savage;
        Bind();
        Check(equipment.CurrentAddress == stale, "Scav owner unchanged");
        player.Side = EPlayerSide.Usec;
        TeammateGearSwap.Current = new TeammateGearSwap();
        Bind();
        Check(equipment.CurrentAddress == stale, "exchange owner unchanged");
        TeammateGearSwap.Current = null;
        old.ID = "other";
        Bind();
        Check(equipment.CurrentAddress == stale, "different profile unchanged");
        old.ID = controller.ID;
        old.Equipment = new InventoryEquipment();
        Bind();
        Check(equipment.CurrentAddress == stale, "different equipment unchanged");
        old.Equipment = equipment;
        Bind();
        var restored = equipment.CurrentAddress;
        Check(restored.Container == controller, "stale controller replaced on live player root");
        Bind();
        Check(equipment.CurrentAddress == restored, "correct owner never rebound");
        var panel = new ContainersPanel();
        var live = new SearchableSlotView { Slot = equipment.Pockets };
        panel._slotViews[EquipmentSlot.Pockets] = live;
        var item = new CompoundItem();
        equipment.Pockets.ContainedItem = item;
        item.Slots = new[] {
            new Slot { ParentItem = item, IsSpecial = true, ContainedItem = new Item() },
            new Slot { ParentItem = item, IsSpecial = true, ContainedItem = new Item() },
            new Slot { ParentItem = item, IsSpecial = true }
        };
        var special = live._specSlotsPanel;
        special.gameObject.SetActive(false);
        void Open() => PatchPostfix(panel, null, equipment, controller, null, null, true);
        PatchPostfix(panel, null, equipment, controller, null, null, false);
        Check(live.Creates == 0, "menu inventory unchanged");
        player.Side = EPlayerSide.Savage;
        Open();
        Check(live.Creates == 0, "Scav inventory unchanged");
        player.Side = EPlayerSide.Usec;
        PatchPostfix(panel, null, equipment, new InventoryController { Equipment = equipment }, null, null, true);
        Check(live.Creates == 0, "exchange controller excluded");
        PatchPostfix(panel, null, new InventoryEquipment { Pockets = equipment.Pockets }, controller, null, null, true);
        Check(live.Creates == 0, "foreign equipment excluded");
        equipment.Pockets.Deleted = true;
        Open();
        Check(live.Creates == 0, "deleted pockets stay hidden");
        equipment.Pockets.Deleted = false;
        Open();
        Check(live.Creates == 1 && special.Children.Count == 3 && special.gameObject.Active, "two occupied and one empty special slot restored");
        Check(special.Children[0].Slot == item.Slots[0] && live.NormalGrid.Active, "original slots and ordinary grid preserved");
        Open();
        Check(live.Creates == 1, "already visible slots are not recreated");
        special.gameObject.SetActive(false);
        Open();
        Check(special.gameObject.Active && live.Creates == 1, "hidden panel reactivated without duplicate bindings");
        special.Children.Clear();
        item.Slots = new[] { new Slot { ParentItem = item } };
        Open();
        Check(live.Creates == 1, "no synthetic special slots for ordinary pockets");
        Console.WriteLine("Gear Swap pockets: " + assertions + " assertions passed.");
    }
}
