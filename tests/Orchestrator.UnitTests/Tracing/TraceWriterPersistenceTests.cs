using Microsoft.EntityFrameworkCore;
using Orchestrator.Core.Tracing;
using Orchestrator.Infrastructure.Persistence;
using Orchestrator.Infrastructure.Persistence.Entities;
using Shouldly;

namespace Orchestrator.UnitTests.Tracing;

public sealed class TraceWriterPersistenceTests
{
    [Fact]
    public async Task PersistBatch_writes_turn_tool_calls_with_pseudonymous_key()
    {
        var options = new DbContextOptionsBuilder<OrchestratorDbContext>()
            .UseInMemoryDatabase("trace-" + Guid.NewGuid().ToString("N"))
            .Options;

        await using var db = new OrchestratorDbContext(options);
        var hasher = new EmployeeKeyHasher("test-hmac");
        var turnId = Guid.NewGuid();

        await TraceWriterBackgroundService.PersistBatchAsync(
            db,
            hasher,
            [
                new TurnTrace(
                    turnId,
                    Guid.NewGuid(),
                    "emp-99",
                    ["employee", "manager"],
                    "masked",
                    "answer",
                    "answered",
                    false,
                    2,
                    55,
                    10,
                    5,
                    "Qwen",
                    3,
                    2,
                    [new ToolCallTrace(1, "knowledge", "policy?", null, "done", null, 12)])
            ]);

        var turn = await db.Turns.Include(t => t.ToolCalls).SingleAsync(t => t.TurnId == turnId);
        turn.EmployeeKey.ShouldBe(hasher.Hash("emp-99"));
        turn.EmployeeKey.ShouldNotContain("emp-99");
        turn.Answer.ShouldBe("answer");
        turn.Outcome.ShouldBe("answered");
        turn.ConfigVersion.ShouldBe(3);
        turn.ToolCalls.Count.ShouldBe(1);
        turn.ToolCalls[0].AgentName.ShouldBe("knowledge");
        turn.ToolCalls[0].Status.ShouldBe("done");
    }

    [Fact]
    public async Task DbContext_maps_orch_entities()
    {
        var options = new DbContextOptionsBuilder<OrchestratorDbContext>()
            .UseInMemoryDatabase("map-" + Guid.NewGuid().ToString("N"))
            .Options;

        await using var db = new OrchestratorDbContext(options);
        var turnId = Guid.NewGuid();
        db.Turns.Add(new TurnEntity
        {
            TurnId = turnId,
            SessionId = Guid.NewGuid(),
            EmployeeKey = "abc",
            EmployeeRoles = "[\"employee\"]",
            CreatedAt = DateTimeOffset.UtcNow,
            Outcome = "answered",
            ConfigVersion = 1,
            PromptVersion = 1,
            ToolCalls =
            [
                new ToolCallEntity
                {
                    TurnId = turnId,
                    Seq = 1,
                    AgentName = "tickets",
                    Status = "needs_confirmation",
                    CreatedAt = DateTimeOffset.UtcNow
                }
            ]
        });
        await db.SaveChangesAsync();

        var loaded = await db.Turns.Include(t => t.ToolCalls).SingleAsync(t => t.TurnId == turnId);
        loaded.ToolCalls.Single().AgentName.ShouldBe("tickets");
    }
}
