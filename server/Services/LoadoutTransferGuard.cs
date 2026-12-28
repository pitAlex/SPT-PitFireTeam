using SPTarkov.Server.Core.Models.Eft.Common.Tables;

namespace pitTeam.Server.Services;

internal static class LoadoutTransferGuard
{
    // Validate the final trees, after the server has restored protected slots. Checking
    // only submitted IDs cannot detect an item that disappeared from both snapshots.
    internal static string? Check(
        IEnumerable<Item> originals,
        IReadOnlyList<Item> stash,
        IReadOnlyList<Item> equipment,
        string stashRoot,
        string equipmentRoot,
        IReadOnlyDictionary<string, string> remapped,
        Func<Item, int> stackLimit)
    {
        var ids = StringComparer.OrdinalIgnoreCase;
        if (!IsRooted(stash, stashRoot) || !IsRooted(equipment, remapped.GetValueOrDefault(equipmentRoot, equipmentRoot)))
            return "missing or disconnected inventory root";

        var previous = new Dictionary<string, Item>(ids);
        foreach (var item in originals)
        {
            string id = item.Id.ToString();
            if (!previous.TryAdd(remapped.GetValueOrDefault(id, id), item))
                return $"ambiguous original item {id}";
        }

        // Splitting, merging and loading ammunition can change stack IDs. Only
        // stackable templates may replace an ID, and their total must balance.
        var balance = new Dictionary<string, double>(ids);
        var seen = new HashSet<string>(ids);
        foreach (var item in stash.Concat(equipment))
        {
            string id = item.Id.ToString();
            string template = item.Template.ToString();
            if (!seen.Add(id)) return $"duplicate final item {id}";
            double count = item.Upd?.StackObjectsCount ?? 1;
            if (previous.Remove(id, out var original))
            {
                if (!ids.Equals(original.Template.ToString(), template)) return $"changed template for {id}";
                double before = original.Upd?.StackObjectsCount ?? 1;
                if (before == count) continue;
                balance[template] = balance.GetValueOrDefault(template) + before;
            }
            else if (stackLimit(item) <= 1)
            {
                // The caller has already checked newly materialized equipment slot children.
                continue;
            }

            int limit = stackLimit(item);
            if (limit <= 1 || count <= 0 || count > limit || count != Math.Truncate(count))
                return $"invalid stack change for {id}";
            balance[template] = balance.GetValueOrDefault(template) - count;
        }

        foreach (var (id, item) in previous)
        {
            if (stackLimit(item) <= 1) return $"missing item {id}";
            string template = item.Template.ToString();
            balance[template] = balance.GetValueOrDefault(template) + (item.Upd?.StackObjectsCount ?? 1);
        }

        return balance.Values.Any(value => value != 0) ? "unbalanced stack quantities" : null;
    }

    internal static bool IsRooted(IReadOnlyList<Item> items, string root)
    {
        if (items.Count == 0 || !string.Equals(items[0].Id.ToString(), root, StringComparison.OrdinalIgnoreCase)
            || !string.IsNullOrEmpty(items[0].ParentId)) return false;

        var children = items.Skip(1).ToLookup(item => item.ParentId, StringComparer.OrdinalIgnoreCase);
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pending = new Stack<string>();
        pending.Push(root);
        while (pending.TryPop(out string? id))
        {
            if (!visited.Add(id)) return false;
            foreach (var child in children[id]) pending.Push(child.Id.ToString());
        }
        return visited.Count == items.Count;
    }
}
