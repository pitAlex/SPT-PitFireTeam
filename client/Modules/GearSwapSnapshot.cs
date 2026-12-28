using System.Text.Json.Nodes;
using System.Text.Json;
using System;
using System.Collections.Generic;
using System.Linq;

namespace pitTeam.Modules
{
    /// <summary>Canonicalizes descriptor grid enumeration without touching live inventories.</summary>
    internal static class GearSwapSnapshot
    {
        internal static string Normalize(string serialized)
        {
            JsonNode descriptor = JsonNode.Parse(serialized)
                ?? throw new InvalidOperationException("Missing descriptor for occupied equipment slot.");
            NormalizeGrids(descriptor);
            return descriptor.ToJsonString();
        }

        // Diagnostic only: never canonicalizes or approves a replay. Keep the
        // exact equality guard separate, including ordered slots and cartridges.
        internal static string[] DescribeDifferences(string expected, string actual, int limit = 16)
        {
            var differences = new List<string>();
            Compare(JsonNode.Parse(expected), JsonNode.Parse(actual), "$", null, null,
                differences, Math.Max(1, Math.Min(64, limit)));
            if (differences.Count == 0 && expected != actual)
                differences.Add("serializedTextDiffers structuredValuesEqual=true");
            return differences.ToArray();
        }

        private static void Compare(JsonNode expected, JsonNode actual, string path, string expectedItem, string actualItem,
            List<string> differences, int limit)
        {
            if (differences.Count >= limit || JsonNode.DeepEquals(expected, actual)) return;
            if (expected is JsonObject expectedItemObject) expectedItem = (string)expectedItemObject["Id"] ?? expectedItem;
            if (actual is JsonObject actualItemObject) actualItem = (string)actualItemObject["Id"] ?? actualItem;
            if (expected is JsonObject expectedObject && actual is JsonObject actualObject)
            {
                foreach (string name in expectedObject.Select(p => p.Key)
                    .Union(actualObject.Select(p => p.Key)).OrderBy(name => name, StringComparer.Ordinal))
                {
                    string childPath = path + "/" + name.Replace("~", "~0").Replace("/", "~1");
                    bool hasExpected = expectedObject.TryGetPropertyValue(name, out var expectedValue);
                    bool hasActual = actualObject.TryGetPropertyValue(name, out var actualValue);
                    if (hasExpected && hasActual)
                        Compare(expectedValue, actualValue, childPath, expectedItem, actualItem, differences, limit);
                    else
                        differences.Add($"path={childPath} expectedItem={expectedItem} actualItem={actualItem} " +
                            $"expected={(hasExpected ? DescribeValue(expectedValue) : "<missing>")} " +
                            $"actual={(hasActual ? DescribeValue(actualValue) : "<missing>")}");
                    if (differences.Count >= limit) break;
                }
                return;
            }
            if (expected is JsonArray expectedArray && actual is JsonArray actualArray)
            {
                if (expectedArray.Count != actualArray.Count)
                    differences.Add($"path={path}/length expectedItem={expectedItem} actualItem={actualItem} expected={expectedArray.Count} actual={actualArray.Count}");
                for (int i = 0; i < Math.Min(expectedArray.Count, actualArray.Count) && differences.Count < limit; i++)
                    Compare(expectedArray[i], actualArray[i], path + "/" + i, expectedItem, actualItem, differences, limit);
                return;
            }
            differences.Add($"path={path} expectedItem={expectedItem} actualItem={actualItem} expected={DescribeValue(expected)} actual={DescribeValue(actual)}");
        }

        private static string DescribeValue(JsonNode value)
        {
            string text = value == null ? "null" : value is JsonObject or JsonArray ? "<" + value.GetValueKind() + ">" : value.ToJsonString();
            return text.Length <= 160 ? text : text.Substring(0, 160) + "...";
        }

        private static void NormalizeGrids(JsonNode token)
        {
            if (token is JsonObject obj)
            {
                foreach (var property in obj)
                {
                    if (property.Key == "Grids" && property.Value is JsonArray grids)
                    {
                        foreach (JsonNode grid in grids)
                        {
                            if (!(grid is JsonObject gridObject) || gridObject["GridNumber"] == null ||
                                !(gridObject["ContainedItems"] is JsonArray contents))
                                throw new InvalidOperationException("Malformed inventory grid descriptor.");
                            var entries = contents.Select(entry => new
                            {
                                Entry = entry,
                                Id = (entry as JsonObject)?["Item"]?["Id"]
                            }).ToArray();
                            if (entries.Any(entry => entry.Id?.GetValueKind() != JsonValueKind.String || string.IsNullOrEmpty((string)entry.Id)) ||
                                entries.Select(entry => (string)entry.Id).Distinct(StringComparer.Ordinal).Count() != entries.Length)
                                throw new InvalidOperationException("Missing or duplicate grid item identity.");
                            // Dictionary iteration is not inventory state. Keep every entry's
                            // ID, coordinates, rotation and complete item tree, sorting only
                            // this unordered collection. Cartridge/slot/component arrays stay ordered.
                            gridObject["ContainedItems"] = new JsonArray(entries
                                .OrderBy(entry => (string)entry.Id, StringComparer.Ordinal).Select(entry => entry.Entry.DeepClone()).ToArray());
                        }
                    }
                    NormalizeGrids(property.Value);
                }
            }
            else if (token is JsonArray array)
            {
                foreach (JsonNode child in array) NormalizeGrids(child);
            }
        }
    }
}
