using Orchestrator.Core.Sessions;

namespace Orchestrator.Core.Routing;

public static class HistoryTrimmer
{
    /// <summary>
    /// Keeps the most recent <paramref name="maxTurns"/> turns.
    /// Token budget is approximated as chars/4 when <paramref name="maxContextTokens"/> is set.
    /// </summary>
    public static IReadOnlyList<ChatTurn> Trim(
        IReadOnlyList<ChatTurn> turns,
        int maxTurns,
        int maxContextTokens)
    {
        if (turns.Count == 0)
            return turns;

        var kept = turns.Count <= maxTurns
            ? turns.ToList()
            : turns.Skip(turns.Count - maxTurns).ToList();

        var maxChars = Math.Max(1, maxContextTokens) * 4;
        while (kept.Count > 1 && EstimateChars(kept) > maxChars)
            kept.RemoveAt(0);

        return kept;
    }

    private static int EstimateChars(IEnumerable<ChatTurn> turns) =>
        turns.Sum(t => t.Content?.Length ?? 0);
}
