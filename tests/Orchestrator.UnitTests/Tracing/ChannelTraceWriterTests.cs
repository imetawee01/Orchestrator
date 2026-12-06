using Orchestrator.Core.Tracing;
using Orchestrator.Infrastructure.Persistence;
using Shouldly;

namespace Orchestrator.UnitTests.Tracing;

public sealed class ChannelTraceWriterTests
{
    [Fact]
    public void Drops_when_channel_is_full_and_increments_counter()
    {
        var writer = new ChannelTraceWriter(capacity: 1);
        writer.TryEnqueue(SampleTrace(Guid.NewGuid())).ShouldBeTrue();
        writer.TryEnqueue(SampleTrace(Guid.NewGuid())).ShouldBeFalse();
        writer.DroppedCount.ShouldBe(1);
    }

    private static TurnTrace SampleTrace(Guid turnId) =>
        new(
            turnId,
            Guid.NewGuid(),
            "emp-1",
            ["employee"],
            "msg",
            "ans",
            "answered",
            false,
            1,
            10,
            1,
            1,
            "model",
            1,
            1,
            []);
}
