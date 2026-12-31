using System;
using System.Collections.Generic;
using System.Linq;
using EFT;
using EFT.InventoryLogic;
using pitTeam.BigBrain.Actions;

namespace pitTeam.Modules
{
    // Plan only on a detached copy. The caller owns the transaction and final
    // reload checks. Only move intact items between grids of the same rig.
    internal static class FollowerMagazineRearrangement
    {
        // The pickup has already succeeded. Publish events only for a complete
        // rearrangement, with no yield between the first move and validation.
        internal static List<IOperationResult> ApplyPickup(InventoryController inventory, Weapon weapon)
        {
            var kit = inventory.Inventory.Equipment;
            var moves = Plan(kit, weapon);
            if (moves == null) return null;
            return GearSwapTransaction.Execute(moves.Select(move => (Func<IOperationResult>)(() =>
            {
                var target = move.Destination.FindLocationForItem(move.Item)
                    ?? throw new InvalidOperationException("Vest destination unavailable.");
                var result = ItemManipulator.Move(move.Item, target, inventory, false);
                if (result.Failed) throw new InvalidOperationException(result.Error.ToString());
                return result.Value;
            })), result => result.RollBack(), () =>
            {
                if (!GestureCommandAction.CanFitGearSwapReloadReserves(kit))
                    throw new InvalidOperationException("Insufficient reload space after rearrangement.");
            });
        }

        internal static List<(Item Item, Grid Destination)> Plan(InventoryEquipment kit, Weapon weapon)
        {
            try { return FindMoves(kit, weapon); }
            catch (Exception ex)
            {
                Logger.LogError($"[LootCommand][ReloadSpace] Could not plan vest moves: {ex.Message}");
                return null;
            }
        }

        private static List<(Item Item, Grid Destination)> FindMoves(InventoryEquipment kit, Weapon weapon)
        {
            if (weapon?.ReloadMode != Weapon.EReloadMode.ExternalMagazine ||
                weapon.GetCurrentMagazine() is not Magazine mag ||
                kit.GetSlot(EquipmentSlot.TacticalVest)?.ContainedItem is not SearchableItem vest ||
                vest.Grids.Any(g => g.FindLocationForItem(mag) != null) ||
                (kit.GetSlot(EquipmentSlot.Pockets)?.ContainedItem is SearchableItem pockets &&
                 pockets.Grids.Any(g => g.FindLocationForItem(mag) != null))) return null;

            var size = mag.CalculateCellSize();
            var candidates = vest.Grids.Where(g =>
                    ((size.X <= g.GridWidth && size.Y <= g.GridHeight) ||
                     (size.Y <= g.GridWidth && size.X <= g.GridHeight)) && g.CheckCompatibility(mag))
                .OrderBy(g => g.Items.Count());
            foreach (var source in candidates)
            {
                if (TeammateGearSwap.Clone(vest) is not SearchableItem copy) return null;
                var trial = copy.Grids.FirstOrDefault(g => g.ID == source.ID);
                if (trial == null || ReferenceEquals(trial, source)) return null;
                var destinations = copy.Grids.Where(g => g.ID != trial.ID)
                    .OrderBy(g => g.GridWidth * g.GridHeight).ToArray();
                var moves = new List<(Item, Grid)>();
                foreach (var blocker in trial.Items.ToArray())
                {
                    foreach (var destination in destinations)
                    {
                        if (destination.FindLocationForItem(blocker) is not GridItemAddress address) continue;
                        if (trial.Remove(blocker, false).Failed ||
                            destination.Add(blocker, address.LocationInGrid, false).Failed) return null;
                        moves.Add((source.Items.First(i => i.Id == blocker.Id),
                            vest.Grids.First(g => g.ID == destination.ID)));
                        if (trial.FindLocationForItem(mag) != null &&
                            GestureCommandAction.CanFitGearSwapReloadReserves(kit, copy)) return moves;
                        break;
                    }
                }
            }
            return null;
        }
    }
}
