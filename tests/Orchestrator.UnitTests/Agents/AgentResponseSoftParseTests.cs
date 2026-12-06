using Orchestrator.Core.Contracts;

namespace Orchestrator.UnitTests.Agents;

public sealed class AgentResponseSoftParseTests
{
    [Fact]
    public void TryParse_accepts_answer_without_status()
    {
        var json = """
            {
              "sessionId": "ee57f4a0-4809-4bd4-b813-bc1a2a80c2fe",
              "messageId": "99d4d802-4ab5-4d14-83b2-b178679f3e9b",
              "category": "policies",
              "question": "Admin connectivity test",
              "answer": "Connectivity looks good."
            }
            """;

        var parsed = AgentResponse.TryParse(json, out var error);
        Assert.Null(error);
        Assert.NotNull(parsed);
        Assert.Equal(AgentStatuses.Done, parsed!.Status);
        Assert.Equal("Connectivity looks good.", parsed.Answer);
        Assert.Equal("ee57f4a0-4809-4bd4-b813-bc1a2a80c2fe", parsed.AgentSessionId);
    }

    [Fact]
    public void TryParse_maps_rager_citations_to_sources()
    {
        var json = """
            {
              "sessionId": "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa",
              "messageId": "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb",
              "category": "all",
              "question": "الفرق بين التصور والتصديق",
              "answer": "التصور غير التصديق.",
              "citations": [
                {
                  "documentId": "2799bf3e-6b93-4e7c-941c-8baaed1dbddc",
                  "fileName": "11-44.pdf",
                  "chunkIndex": 6,
                  "snippet": "تصورات",
                  "score": 0.91
                }
              ]
            }
            """;

        var parsed = AgentResponse.TryParse(json, out var error);
        Assert.Null(error);
        Assert.NotNull(parsed);
        Assert.Equal(AgentStatuses.Done, parsed!.Status);
        Assert.Equal("التصور غير التصديق.", parsed.Answer);
        Assert.Equal("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa", parsed.AgentSessionId);
        Assert.NotNull(parsed.Sources);
        Assert.Contains("11-44.pdf#6", parsed.Sources!);
        Assert.NotNull(parsed.Citations);
        Assert.Single(parsed.Citations!);
        Assert.Equal("11-44.pdf", parsed.Citations![0].FileName);
        Assert.Equal(6, parsed.Citations[0].ChunkIndex);
        Assert.Equal("تصورات", parsed.Citations[0].Snippet);
    }
}
