using System;
using System.Collections.Generic;
using System.Linq;
using EFT;
using EFT.InventoryLogic;
using Newtonsoft.Json.Linq;
using pitTeam.Modules;

namespace Il2CppSystem.Collections.Generic
{
    public sealed class Dictionary<TKey, TValue> : System.Collections.Generic.Dictionary<TKey, TValue> { }
}

internal static class GearSwapItemCloneChecks
{
    public static int Main()
    {
        int checks = 0;
        Action<bool, string> check = (value, label) => { if (!value) throw new Exception(label); checks++; };
        var source = new Item { State = JObject.Parse(@"{
            'Id':'weapon', 'TemplateId':'rifle', 'StackCount':1, 'SpawnedInSession':true,
            'ActiveCamora':2, 'IsUnderBarrelDeviceActive':true,
            'Malfunction':{'LastMalfunctionTime':12.5,'PlayersWhoKnowMalfType':['player']},
            'ShellsInWeapon':[{'TemplateId':'spent-shell','Index':1}],
            'Components':[{'Durability':37.5}],
            'Slots':[{'SlotNumber':0,'ContainedItem':{'Id':'mag','StackCount':1,
                'StackSlots':[{'ContainedItems':[{'Id':'rounds','StackCount':17}]}]}}]
        }") };
        var clone = TeammateGearSwap.CloneForTest(source);
        check(ItemBinarySerializer.Calls == 1, "Use the shared native descriptor serialization boundary");
        check(ReferenceEquals(ItemBinarySerializer.Search, FullySearchedSearchController.Instance), "Use the same search view as snapshots");
        check(ItemDescriptor.EmptyMaps == 1, "Deserialize with a fresh private identity map");
        check(!ReferenceEquals(source, clone) && !ReferenceEquals(source.State, clone.State), "Clone does not share the live item or descriptor state");
        foreach (string path in new[] { "Id", "TemplateId", "StackCount", "SpawnedInSession", "ActiveCamora",
            "IsUnderBarrelDeviceActive", "Malfunction", "ShellsInWeapon", "Components", "Slots" })
            check(JToken.DeepEquals(source.State[path], clone.State[path]), "Preserve descriptor field: " + path);
        clone.State["Malfunction"]["LastMalfunctionTime"] = 99;
        clone.State["Slots"][0]["ContainedItem"]["Id"] = "changed";
        check((double)source.State["Malfunction"]["LastMalfunctionTime"] == 12.5 &&
            (string)source.State["Slots"][0]["ContainedItem"]["Id"] == "mag", "Draft changes cannot alter source descendants/runtime state");
        var second = TeammateGearSwap.CloneForTest(source);
        check(ItemDescriptor.EmptyMaps == 2 && JToken.DeepEquals(source.State, second.State), "Repeated clones have independent identity maps and no earlier draft changes");

        var stash = new CompoundItem("stash", ("main", 10));
        var rig = new CompoundItem("rig", ("large", 4), ("small", 1));
        var pouch = new CompoundItem("pouch", ("long", 3), ("short", 1));
        stash.Grids[0].Add(rig, 0);
        rig.Grids[0].Add(pouch, 3);
        pouch.Grids[0].Add(new Item("loot"), 2);
        rig.Grids = rig.Grids.Reverse().ToArray();
        pouch.Grids = pouch.Grids.Reverse().ToArray();
        Grid[] rigDisplayOrder = rig.Grids;
        Grid[] pouchDisplayOrder = pouch.Grids;

        Item brokenClone = ItemBinarySerializer.SerializeItem(stash, FullySearchedSearchController.Instance)
            .Deserialize(new Dictionary<MongoID, Item>());
        check(!brokenClone.GetAllItems().Any(item => item.Id == "pouch"), "Reproduce nested loss when grid ordinals are reordered");
        check(RejectsClone(stash, brokenClone), "Reject a clone that drops nested cargo");

        Item repairedClone = TeammateGearSwap.CloneForTest(stash);
        Item nestedLoot = repairedClone.GetAllItems().Single(item => item.Id == "loot");
        check(nestedLoot.CurrentAddress.Container.ID == "long" &&
            ((GridItemAddress)nestedLoot.CurrentAddress).LocationInGrid == 2,
            "Preserve the deeply nested item's grid and coordinates");
        check(ReferenceEquals(rig.Grids, rigDisplayOrder) && ReferenceEquals(pouch.Grids, pouchDisplayOrder),
            "Restore the original display arrays after copying");

        Item misplaced = repairedClone.GetAllItems().Single(item => item.Id == "loot");
        var copiedPouch = (CompoundItem)repairedClone.GetAllItems().Single(item => item.Id == "pouch");
        copiedPouch.Grids[0].Items.Remove(misplaced);
        copiedPouch.Grids[1].Add(misplaced, 0);
        check(RejectsClone(stash, repairedClone), "Reject a clone that places an item in the wrong grid");

        try
        {
            using (InventoryGridOrderScope.ForItem(stash)) throw new ApplicationException();
        }
        catch (ApplicationException) { }
        check(ReferenceEquals(rig.Grids, rigDisplayOrder) && ReferenceEquals(pouch.Grids, pouchDisplayOrder),
            "Restore display arrays after serialization throws");

        Console.WriteLine("Gear Swap descriptor clone: " + checks + " assertions passed (controlled serializer doubles, not native roundtrip qualification).");
        return 0;
    }

    private static bool RejectsClone(Item source, Item clone)
    {
        try { InventoryGridOrderScope.VerifyClone(source, clone); }
        catch (InvalidOperationException) { return true; }
        return false;
    }
}

namespace pitTeam.Modules
{
    internal static class TeammateGearSwap
    {
        /* ITEM CLONE */
        internal static Item CloneForTest(Item source) => Clone(source);
    }
}
namespace EFT.InventoryLogic
{
    public class Item
    {
        public Item(string id = "id") => State = new JObject { ["Id"] = id };
        public JObject State;
        public string Id => (string)State["Id"];
        public object Template;
        public GridItemAddress CurrentAddress;
        public IEnumerable<Item> GetAllItems()
        {
            yield return this;
            if (this is CompoundItem compound)
                foreach (Grid grid in compound.Grids)
                    foreach (Item item in grid.Items.SelectMany(child => child.GetAllItems()))
                        yield return item;
        }
    }
    public sealed class CompoundItemTemplate { public Grid[] Grids; }
    public sealed class CompoundItem : Item
    {
        public Grid[] Grids;
        public CompoundItem(string id, params (string Name, int Size)[] grids) : base(id)
        {
            Template = new CompoundItemTemplate { Grids = grids.Select(grid => new Grid(grid.Name, grid.Size, this)).ToArray() };
            Grids = grids.Select(grid => new Grid(grid.Name, grid.Size, this)).ToArray();
        }
    }
    public interface IContainer { string ID { get; } Item ParentItem { get; } }
    public sealed class Grid : IContainer
    {
        public string ID { get; }
        public Item ParentItem { get; }
        public int Size { get; }
        public List<Item> Items = new List<Item>();
        public Grid(string id, int size, Item parent) { ID = id; Size = size; ParentItem = parent; }
        public void Add(Item item, int position)
        {
            if (position >= Size) return;
            Items.Add(item);
            item.CurrentAddress = new GridItemAddress { Container = this, LocationInGrid = position };
        }
    }
    public sealed class GridItemAddress { public IContainer Container; public int LocationInGrid; }
    public sealed class Inventory
    {
        public Item Equipment, Stash, QuestRaidItems, QuestStashItems, SortingTable, HideoutCustomizationStash;
        public Dictionary<int, CompoundItem> HideoutAreaStashes;
    }
}
namespace EFT
{
    public struct MongoID { }
    public sealed class FullySearchedSearchController { public static readonly FullySearchedSearchController Instance = new FullySearchedSearchController(); }
    public sealed class ItemDescriptor
    {
        public JObject State;
        public (string Name, int Size)[] TemplateGrids;
        public (ItemDescriptor Item, int Position)[][] Grids;
        public static int EmptyMaps;
        public Item Deserialize(Dictionary<MongoID, Item> items)
        {
            if (items == null || items.Count != 0) throw new Exception("Identity map must be fresh and private.");
            EmptyMaps++;
            items.Add(new MongoID(), new Item());
            return Rebuild();
        }
        private Item Rebuild()
        {
            if (TemplateGrids == null) return new Item { State = (JObject)State.DeepClone() };
            var item = new CompoundItem((string)State["Id"], TemplateGrids);
            for (int i = 0; i < Grids.Length; i++)
                foreach (var child in Grids[i])
                    item.Grids[i].Add(child.Item.Rebuild(), child.Position);
            return item;
        }
    }
    public static class ItemBinarySerializer
    {
        public static int Calls;
        public static FullySearchedSearchController Search;
        public static ItemDescriptor SerializeItem(Item item, FullySearchedSearchController search)
        {
            Calls++; Search = search;
            return Describe(item);
        }
        private static ItemDescriptor Describe(Item item)
        {
            var descriptor = new ItemDescriptor { State = (JObject)item.State.DeepClone() };
            if (item is CompoundItem compound)
            {
                descriptor.TemplateGrids = ((CompoundItemTemplate)compound.Template).Grids.Select(grid => (grid.ID, grid.Size)).ToArray();
                descriptor.Grids = compound.Grids.Select(grid => grid.Items.Select(child => (Describe(child), child.CurrentAddress.LocationInGrid)).ToArray()).ToArray();
            }
            return descriptor;
        }
    }
}
