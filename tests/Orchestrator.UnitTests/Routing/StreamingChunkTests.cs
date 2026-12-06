using Orchestrator.Core.Routing;
using Shouldly;

namespace Orchestrator.UnitTests.Routing;

public sealed class StreamingChunkTests
{
    [Fact]
    public void ChunkForStreaming_splits_answer()
    {
        var chunks = RoutingLoop.ChunkForStreaming("Hello world from orchestrator", chunkSize: 5).ToList();
        string.Concat(chunks).ShouldBe("Hello world from orchestrator");
        chunks.Count.ShouldBeGreaterThan(1);
        chunks.ShouldAllBe(c => c.Length <= 5);
    }

    [Fact]
    public void ChunkForStreaming_empty_yields_nothing()
    {
        RoutingLoop.ChunkForStreaming("").ShouldBeEmpty();
    }
}
