using System;
using System.Collections.Generic;
using System.Linq;
using EFT.InventoryLogic;

namespace pitTeam.Modules
{
    // EFT's binary snapshots store grid ordinals. Keep the template order only while
    // cloning or serializing; the live item and its views keep their display order.
    internal sealed class InventoryGridOrderScope : IDisposable
    {
        private readonly List<(CompoundItem Item, Grid[] Order)> changed = new();

        private InventoryGridOrderScope(IEnumerable<Item?> roots)
        {
            try
            {
                foreach (Item? root in roots)
                {
                    if (root == null) continue;
                    foreach (CompoundItem item in root.GetAllItems().Prepend(root).OfType<CompoundItem>())
                    {
                        if (!(item.Template is CompoundItemTemplate template) || item.Grids.Length < 2 ||
                            item.Grids.Length != template.Grids.Length) continue;

                        Grid[] original = item.Grids;
                        if (original.Select(grid => grid.ID).SequenceEqual(template.Grids.Select(grid => grid.ID))) continue;

                        var byId = original.ToDictionary(grid => grid.ID, StringComparer.Ordinal);
                        var ordered = new Grid[original.Length];
                        for (int i = 0; i < ordered.Length; i++)
                        {
                            if (!byId.TryGetValue(template.Grids[i].ID, out ordered[i]))
                                throw new InvalidOperationException($"Cannot match grid '{template.Grids[i].ID}' on item {item.Id} to its template.");
                        }

                        changed.Add((item, original));
                        item.Grids = ordered;
                    }
                }
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        internal static InventoryGridOrderScope ForItem(Item? root) => new(new[] { root });

        internal static InventoryGridOrderScope ForInventory(Inventory inventory) => new(new Item?[]
        {
            inventory.Equipment, inventory.Stash, inventory.QuestRaidItems, inventory.QuestStashItems,
            inventory.SortingTable, inventory.HideoutCustomizationStash
        }.Concat(inventory.HideoutAreaStashes?.Values.Select(stash => (Item)stash) ?? Enumerable.Empty<Item>()));

        internal static void VerifyClone(Item source, Item? clone)
        {
            if (clone == null || clone.Id != source.Id)
                throw new InvalidOperationException($"Inventory clone is missing root {source.Id}.");

            var sourceItems = source.GetAllItems().Where(item => !ReferenceEquals(item, source))
                .ToDictionary(item => item.Id, StringComparer.Ordinal);
            foreach (Item item in clone.GetAllItems())
            {
                if (ReferenceEquals(item, clone)) continue;
                if (!sourceItems.TryGetValue(item.Id, out Item original))
                    throw new InvalidOperationException($"Inventory clone contains unexpected item {item.Id}.");

                IContainer? oldContainer = original.CurrentAddress?.Container;
                IContainer? newContainer = item.CurrentAddress?.Container;
                if (oldContainer?.ID != newContainer?.ID || oldContainer?.ParentItem.Id != newContainer?.ParentItem.Id ||
                    (original.CurrentAddress is GridItemAddress oldGrid &&
                     (!(item.CurrentAddress is GridItemAddress newGrid) || !oldGrid.LocationInGrid.Equals(newGrid.LocationInGrid))))
                    throw new InvalidOperationException($"Inventory clone changed the location of item {item.Id}.");

                sourceItems.Remove(item.Id);
            }

            if (sourceItems.Count > 0)
                throw new InvalidOperationException($"Inventory clone of {source.Id} is missing {sourceItems.Count} item(s).");
        }

        public void Dispose()
        {
            for (int i = changed.Count - 1; i >= 0; i--)
                changed[i].Item.Grids = changed[i].Order;
            changed.Clear();
        }
    }
}
