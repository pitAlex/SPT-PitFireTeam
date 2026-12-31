using System.Text.Json;
using System.Text.Json.Nodes;
using SPTarkov.Server.Core.Models.Enums;

namespace pitTeam.Server.Services;

internal static class FriendlyCourierMail
{
    private static string[] locales = ["en"];

    public static void SetLocales(IEnumerable<string> available)
    {
        locales = available.Prepend("en").Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    // EFT looks for the exact game locale even when the mod uses an English fallback.
    // Mail keeps the wording chosen at delivery, including after a language change.
    public static string Format(string text) =>
        string.Concat(locales.Select(locale => $"<{locale}>{text}</{locale}>"));

    // Earlier builds saved plain text. Adapt only our own messages in the outgoing
    // response, keeping the profile, attachment records and third-party mail intact.
    public static ValueTask<string> FormatHistory(string? output)
    {
        if (output == null || !output.Contains(FriendlyCourierTraderProfile.CourierTraderIdValue, StringComparison.Ordinal))
            return ValueTask.FromResult(output!);

        try
        {
            if (JsonNode.Parse(output) is not JsonObject body) return ValueTask.FromResult(output);
            bool changed = false;
            if (body["data"] is JsonArray dialogs)
            {
                foreach (var dialog in dialogs.OfType<JsonObject>())
                    changed |= FormatLegacyMessage(dialog["message"]);
            }
            else if (body["data"] is JsonObject data)
            {
                changed = FormatLegacyMessage(data["message"]);
                if (data["messages"] is JsonArray messages)
                    foreach (var message in messages)
                        changed |= FormatLegacyMessage(message);
            }
            if (changed) return ValueTask.FromResult(body.ToJsonString());
        }
        catch (JsonException)
        {
            // Preserve a nonstandard response from another router.
        }
        return ValueTask.FromResult(output);
    }

    private static bool FormatLegacyMessage(JsonNode? node)
    {
        if (node is not JsonObject message ||
            message["uid"]?.ToString() != FriendlyCourierTraderProfile.CourierTraderIdValue ||
            message["type"] is not JsonValue type || !type.TryGetValue<int>(out var id) || id != (int)MessageType.NpcTraderMessage ||
            !string.IsNullOrEmpty(message["templateId"]?.ToString()) ||
            message["text"] is not JsonValue value || !value.TryGetValue<string>(out var text) ||
            string.IsNullOrWhiteSpace(text) || text.TrimStart().StartsWith('<'))
            return false;

        message["text"] = Format(text);
        return true;
    }
}
