using Orchestrator.Core.Routing;
using Orchestrator.Core.Sessions;
using Shouldly;

namespace Orchestrator.UnitTests.Routing;

public sealed class HistoryTrimmerTests
{
    [Fact]
    public void Keeps_most_recent_turns()
    {
        var turns = Enumerable.Range(1, 5)
            .Select(i => new ChatTurn("user", $"m{i}", DateTimeOffset.UtcNow))
            .ToList();

        var trimmed = HistoryTrimmer.Trim(turns, maxTurns: 2, maxContextTokens: 100_000);
        trimmed.Select(t => t.Content).ShouldBe(["m4", "m5"]);
    }

    [Fact]
    public void Trims_by_token_budget()
    {
        var turns = new List<ChatTurn>
        {
            new("user", new string('a', 100), DateTimeOffset.UtcNow),
            new("assistant", new string('b', 100), DateTimeOffset.UtcNow),
            new("user", "short", DateTimeOffset.UtcNow)
        };

        // maxContextTokens=10 => ~40 chars; drops older large turns.
        var trimmed = HistoryTrimmer.Trim(turns, maxTurns: 10, maxContextTokens: 10);
        trimmed.Count.ShouldBe(1);
        trimmed[0].Content.ShouldBe("short");
    }
}
