using System.Text.Json.Nodes;
using System;
using System.Collections.Generic;
using System.Linq;

namespace pitTeam.Modules
{
    /// <summary>Post-replay state required by the accepted edits, independent of unrelated clone state.</summary>
    internal sealed class GearSwapReplayScope
    {
        private readonly HashSet<string> _items = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> _containers = new HashSet<string>(StringComparer.Ordinal);

        // Capture sources before each live operation; later edits may move an item again.
        // Destination parents include temporary escrow, swaps and newly created split items.
        internal void Include(IEnumerable<string> items, IEnumerable<string> destinations, Func<string, string> parent)
        {
            foreach (string id in items)
            {
                _items.Add(id);
                string source = parent(id);
                if (source != null) _containers.Add(source);
            }
            _containers.UnionWith(destinations);
        }

        internal string Snapshot(Func<string, string> itemState, Func<string, string> address)
        {
            return new JsonObject
            {
                ["Items"] = new JsonArray(_items.OrderBy(id => id, StringComparer.Ordinal).Select(id => new JsonObject
                {
                    ["Id"] = id,
                    ["Address"] = address(id),
                    // Changed/moved items retain their entire subtree, not only identity.
                    ["State"] = JsonNode.Parse(itemState(id))
                }).ToArray()),
                ["Containers"] = new JsonArray(_containers.OrderBy(id => id, StringComparer.Ordinal).Select(id =>
                    Layout(itemState(id))).ToArray())
            }.ToJsonString();
        }

        private static JsonObject Layout(string serialized)
        {
            var item = JsonNode.Parse(serialized)!.AsObject();
            var layout = new JsonObject { ["Id"] = item["Id"]?.DeepClone(), ["TemplateId"] = item["TemplateId"]?.DeepClone() };
            foreach (string name in new[] { "Slots", "StackSlots", "Grids" })
                if (item.TryGetPropertyValue(name, out var value)) layout[name] = value?.DeepClone();
            // Container membership, slot numbers, cartridge order and grid coordinates are
            // relevant; state inside an untouched sibling item is not part of this exchange.
            StripNestedItemState(layout);
            return layout;
        }

        private static void StripNestedItemState(JsonNode root)
        {
            IEnumerable<JsonNode?> children = root switch
            {
                JsonObject obj => obj.Select(pair => pair.Value),
                JsonArray array => array,
                _ => Array.Empty<JsonNode>()
            };
            foreach (JsonNode? child in children.ToArray())
            {
                if (child is JsonObject item && item["Id"] != null && item["TemplateId"] != null)
                    child.ReplaceWith(new JsonObject { ["Id"] = item["Id"].DeepClone() });
                else if (child != null)
                    StripNestedItemState(child);
            }
        }
    }
}
