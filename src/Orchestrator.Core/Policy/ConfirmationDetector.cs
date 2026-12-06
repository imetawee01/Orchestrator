using System.Text.Json;

namespace Orchestrator.Core.Policy;

public static class ConfirmationDetector
{
    /// <summary>
    /// True when the message is a confirm-word (trimmed, case-insensitive)
    /// or a confirm-button payload <c>{"confirm_action_id":"..."}</c>.
    /// </summary>
    public static bool IsConfirmation(
        string message,
        IReadOnlyList<string> confirmWords,
        out string? confirmActionId)
    {
        confirmActionId = null;
        if (string.IsNullOrWhiteSpace(message))
            return false;

        var trimmed = message.Trim();

        if (TryParseConfirmPayload(trimmed, out confirmActionId))
            return true;

        foreach (var word in confirmWords)
        {
            if (string.Equals(trimmed, word.Trim(), StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    private static bool TryParseConfirmPayload(string message, out string? actionId)
    {
        actionId = null;
        if (message.Length < 2 || message[0] != '{')
            return false;

        try
        {
            using var doc = JsonDocument.Parse(message);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                return false;

            if (!doc.RootElement.TryGetProperty("confirm_action_id", out var prop))
                return false;

            actionId = prop.GetString();
            return !string.IsNullOrWhiteSpace(actionId);
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
