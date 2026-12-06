using Orchestrator.Core.Sessions;

namespace Orchestrator.Core.Policy;

/// <summary>
/// Enforces that a write confirmation only targets the session's pending draft.
/// Forged <c>confirmed_action_id</c> values from the LLM are never forwarded.
/// </summary>
public static class ConfirmationPolicy
{
    /// <summary>
    /// Returns the action id to send to the agent, or null.
    /// On a confirmation turn for the pending agent with an active pending action,
    /// always returns the pending action id (confirm words / button). Any LLM-supplied
    /// id is ignored unless it matches; mismatched explicit ids are treated as strip-only
    /// when <paramref name="requireRequestedMatch"/> is true (button path already
    /// invalidates the confirmation turn upstream).
    /// </summary>
    public static string? ResolveConfirmedActionId(
        string? requestedConfirmedActionId,
        string agentName,
        bool isConfirmationTurn,
        PendingAction? pending,
        DateTimeOffset utcNow,
        TimeSpan pendingTtl)
    {
        if (!IsPendingActive(pending, utcNow, pendingTtl))
            return null;

        if (!isConfirmationTurn)
            return null;

        if (!string.Equals(pending!.AgentName, agentName, StringComparison.OrdinalIgnoreCase))
            return null;

        // Employee confirmed this session's draft for this agent — use the real pending id.
        // Never forward a forged value; the pending id is authoritative.
        _ = requestedConfirmedActionId;
        return pending.ActionId;
    }

    /// <summary>
    /// Strict sanitize: returns the id only when the requested value exactly matches
    /// the pending action on a confirmation turn for the same agent.
    /// </summary>
    public static string? SanitizeConfirmedActionId(
        string? requestedConfirmedActionId,
        string agentName,
        bool isConfirmationTurn,
        PendingAction? pending)
    {
        if (string.IsNullOrWhiteSpace(requestedConfirmedActionId))
            return null;

        if (!isConfirmationTurn || pending is null)
            return null;

        if (!string.Equals(pending.AgentName, agentName, StringComparison.OrdinalIgnoreCase))
            return null;

        if (!string.Equals(pending.ActionId, requestedConfirmedActionId, StringComparison.Ordinal))
            return null;

        return pending.ActionId;
    }

    public static bool IsPendingActive(
        PendingAction? pending,
        DateTimeOffset utcNow,
        TimeSpan pendingTtl)
    {
        if (pending is null || pendingTtl <= TimeSpan.Zero)
            return false;

        return utcNow - pending.CreatedAt <= pendingTtl;
    }
}
