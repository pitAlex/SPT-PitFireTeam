using System.Text.Json;
using System.Text.Json.Nodes;
using System;
using System.Collections.Generic;
using System.Linq;

namespace pitTeam.Modules
{
    // Validate the wire snapshot before deserialization can substitute default values.
    internal static class FollowerSpawnMetadata
    {
        internal static Dictionary<string, JsonObject> Read(string json, IEnumerable<string> accounts, bool requireSettings)
        {
            var root = JsonNode.Parse(json, new JsonNodeOptions { PropertyNameCaseInsensitive = true });
            var body = root as JsonObject;
            if (body?["err"]?.GetValue<int>() is int error && error != 0)
                throw new InvalidOperationException("Follower metadata request was rejected");
            var rows = root as JsonArray ?? body?["data"] as JsonArray
                ?? throw new InvalidOperationException("Follower metadata array is missing");
            var result = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
            foreach (string account in accounts.Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.Ordinal))
            {
                var matches = rows.OfType<JsonObject>().Where(row => Text(row, "Aid") == account).ToArray();
                if (matches.Length != 1) throw new InvalidOperationException("Missing or duplicate follower metadata: " + account);
                var row = matches[0];
                if (string.IsNullOrWhiteSpace(Text(row, "Role"))) throw new InvalidOperationException("Follower role is missing: " + account);
                if (requireSettings)
                {
                    if (string.IsNullOrWhiteSpace(Text(row, "Tactic"))) throw new InvalidOperationException("Follower tactic is missing: " + account);
                    Number(row, "Aggression", 100f);
                    Number(row, "SelfDetermination", 100f);
                    var proficiency = row["Proficiency"] as JsonObject
                        ?? throw new InvalidOperationException("Follower proficiency is missing: " + account);
                    foreach (string key in new[] { "VisionDistance", "VisionSpeed", "Accuracy", "AimSpeed" }) Number(proficiency, key, 200f);
                }
                result.Add(account, row);
            }
            return result;
        }

        internal static string Text(JsonObject row, string key)
        {
            var value = row[key];
            return value?.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : null;
        }

        private static void Number(JsonObject row, string key, float maximum)
        {
            var value = row[key];
            if (value?.GetValueKind() != JsonValueKind.Number)
                throw new InvalidOperationException("Follower setting is missing: " + key);
            double number = value.GetValue<double>();
            if (double.IsNaN(number) || double.IsInfinity(number) || number < 0 || number > maximum)
                throw new InvalidOperationException("Follower setting is invalid: " + key);
        }
    }
}
