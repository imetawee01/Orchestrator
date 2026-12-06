using Orchestrator.Core.Policy;
using Orchestrator.Core.Sessions;
using Shouldly;

namespace Orchestrator.UnitTests.Policy;

public sealed class ConfirmationPolicyTests
{
    private static readonly TimeSpan Ttl = TimeSpan.FromMinutes(10);

    [Fact]
    public void Resolve_uses_pending_id_on_confirmation_turn_for_matching_agent()
    {
        var pending = new PendingAction("tickets", "a1", "draft", DateTimeOffset.UtcNow);
        var now = DateTimeOffset.UtcNow;
        ConfirmationPolicy.ResolveConfirmedActionId("a1", "tickets", true, pending, now, Ttl)
            .ShouldBe("a1");
        ConfirmationPolicy.ResolveConfirmedActionId(null, "tickets", true, pending, now, Ttl)
            .ShouldBe("a1");
        // Forged LLM value is ignored; pending id is authoritative on confirm turns.
        ConfirmationPolicy.ResolveConfirmedActionId("forged", "tickets", true, pending, now, Ttl)
            .ShouldBe("a1");
    }

    [Fact]
    public void Resolve_strips_when_not_confirmation_or_wrong_agent()
    {
        var pending = new PendingAction("tickets", "a1", "draft", DateTimeOffset.UtcNow);
        var now = DateTimeOffset.UtcNow;
        ConfirmationPolicy.ResolveConfirmedActionId("a1", "tickets", false, pending, now, Ttl)
            .ShouldBeNull();
        ConfirmationPolicy.ResolveConfirmedActionId("a1", "hr", true, pending, now, Ttl)
            .ShouldBeNull();
        ConfirmationPolicy.ResolveConfirmedActionId("a1", "tickets", true, null, now, Ttl)
            .ShouldBeNull();
    }

    [Fact]
    public void Strips_when_pending_expired()
    {
        var created = DateTimeOffset.UtcNow.AddMinutes(-30);
        var pending = new PendingAction("tickets", "a1", "draft", created);
        ConfirmationPolicy.IsPendingActive(pending, DateTimeOffset.UtcNow, Ttl).ShouldBeFalse();
        ConfirmationPolicy.ResolveConfirmedActionId("a1", "tickets", true, pending, DateTimeOffset.UtcNow, Ttl)
            .ShouldBeNull();
    }

    [Fact]
    public void Sanitize_legacy_helper_still_strips_forged_ids()
    {
        var pending = new PendingAction("tickets", "a1", "draft", DateTimeOffset.UtcNow);
        ConfirmationPolicy.SanitizeConfirmedActionId("a1", "tickets", true, pending).ShouldBe("a1");
        ConfirmationPolicy.SanitizeConfirmedActionId("forged", "tickets", true, pending).ShouldBeNull();
        ConfirmationPolicy.SanitizeConfirmedActionId("a1", "tickets", false, pending).ShouldBeNull();
    }
}
