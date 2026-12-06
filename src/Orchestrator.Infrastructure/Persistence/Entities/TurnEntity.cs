namespace Orchestrator.Infrastructure.Persistence.Entities;

public sealed class TurnEntity
{
    public Guid TurnId { get; set; }
    public Guid SessionId { get; set; }
    public string EmployeeKey { get; set; } = string.Empty;
    public string EmployeeRoles { get; set; } = "[]";
    public DateTimeOffset CreatedAt { get; set; }
    public string? MessageMasked { get; set; }
    public string? Answer { get; set; }
    public string Outcome { get; set; } = string.Empty;
    public bool IsConfirmation { get; set; }
    public int Hops { get; set; }
    public int? LatencyMs { get; set; }
    public int? PromptTokens { get; set; }
    public int? CompletionTokens { get; set; }
    public string? RouterModel { get; set; }
    public int ConfigVersion { get; set; }
    public int PromptVersion { get; set; }

    public List<ToolCallEntity> ToolCalls { get; set; } = [];
    public List<FeedbackEntity> Feedback { get; set; } = [];
}

public sealed class ToolCallEntity
{
    public long Id { get; set; }
    public Guid TurnId { get; set; }
    public int Seq { get; set; }
    public string AgentName { get; set; } = string.Empty;
    public string? RequestText { get; set; }
    public string? ConfirmedActionId { get; set; }
    public string? Status { get; set; }
    public string? ActionId { get; set; }
    public int? LatencyMs { get; set; }
    public DateTimeOffset CreatedAt { get; set; }

    public TurnEntity? Turn { get; set; }
}

public sealed class FeedbackEntity
{
    public long Id { get; set; }
    public Guid TurnId { get; set; }
    public short? Rating { get; set; }
    public string? Comment { get; set; }
    public string? CorrectedAnswer { get; set; }
    public DateTimeOffset CreatedAt { get; set; }

    public TurnEntity? Turn { get; set; }
}

public sealed class ConfigVersionEntity
{
    public int Version { get; set; }
    public string FileName { get; set; } = string.Empty;
    public string Content { get; set; } = string.Empty;
    public string ChangedBy { get; set; } = string.Empty;
    public DateTimeOffset ChangedAt { get; set; }
    public string? DiffSummary { get; set; }
}
