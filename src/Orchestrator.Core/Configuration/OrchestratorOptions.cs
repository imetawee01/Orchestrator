using System.ComponentModel.DataAnnotations;

namespace Orchestrator.Core.Configuration;

public sealed class OrchestratorOptions
{
    public const string SectionName = "Orchestrator";
    public const string FileName = "orchestrator.yaml";

    [Required]
    public AssistantOptions Assistant { get; set; } = new();

    [Required]
    [MinLength(1)]
    public Dictionary<string, ModelEndpointOptions> Models { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    [Required]
    public RoutingOptions Routing { get; set; } = new();

    [Required]
    public ConfirmationOptions Confirmation { get; set; } = new();

    [Required]
    public LimitsOptions Limits { get; set; } = new();

    [Required]
    public AuthOptions Auth { get; set; } = new();

    [Required]
    public LoggingOptions Logging { get; set; } = new();

    [Required]
    public ResilienceOptions Resilience { get; set; } = new();
}

public sealed class AssistantOptions
{
    [Required]
    [MinLength(1)]
    public string Name { get; set; } = string.Empty;

    [Required]
    [MinLength(1)]
    public string Description { get; set; } = string.Empty;

    [Required]
    public string DefaultLanguage { get; set; } = "auto";

    [Required]
    [MinLength(1)]
    public string SystemPromptFile { get; set; } = "prompts/orchestrator_system.md";

    [Required]
    [MinLength(1)]
    public string OutOfScopeReply { get; set; } = string.Empty;
}

public sealed class ModelEndpointOptions
{
    [Required]
    [MinLength(1)]
    [Url]
    public string BaseUrl { get; set; } = string.Empty;

    [Required]
    [MinLength(1)]
    public string Model { get; set; } = string.Empty;

    [Range(0, 2)]
    public double Temperature { get; set; }

    [Range(1, 128_000)]
    public int MaxTokens { get; set; } = 800;

    [Range(1, 600)]
    public int TimeoutS { get; set; } = 60;

    /// <summary>Optional API key; may contain <c>${ENV:NAME}</c> placeholder resolved at load time.</summary>
    public string? ApiKey { get; set; }
}

public sealed class RoutingOptions
{
    [Required]
    [MinLength(1)]
    public string Model { get; set; } = "router";

    [Range(1, 20)]
    public int MaxToolHops { get; set; } = 4;

    public bool ParallelToolCalls { get; set; }

    [Range(1, 100)]
    public int MaxHistoryTurns { get; set; } = 10;

    [Range(100, 200_000)]
    public int MaxContextTokens { get; set; } = 12_000;

    [Range(100, 100_000)]
    public int MaxToolOutputChars { get; set; } = 4_000;
}

public sealed class ConfirmationOptions
{
    [Required]
    [MinLength(1)]
    public List<string> ConfirmWords { get; set; } = [];

    [Range(1, 1440)]
    public int PendingActionTtlMinutes { get; set; } = 10;
}

public sealed class LimitsOptions
{
    [Range(1, 50_000)]
    public int MaxMessageChars { get; set; } = 2000;

    public bool OneRequestInFlightPerEmployee { get; set; } = true;

    [Range(1, 600)]
    public int RequestTimeoutS { get; set; } = 90;
}

public sealed class AuthOptions
{
    [Required]
    [MinLength(1)]
    public string Issuer { get; set; } = string.Empty;

    [Required]
    [MinLength(1)]
    public string Audience { get; set; } = string.Empty;

    /// <summary>Optional JWKS HTTP(S) URL. Prefer <see cref="JwksFile"/> when the host has no internet.</summary>
    public string? JwksUrl { get; set; }

    /// <summary>Local JWKS JSON file path (relative to content root or absolute).</summary>
    public string? JwksFile { get; set; }

    [Required]
    [MinLength(1)]
    public string EmployeeIdClaim { get; set; } = "oid";

    [Required]
    [MinLength(1)]
    public string DisplayNameClaim { get; set; } = "name";

    [Required]
    [MinLength(1)]
    public string RolesClaim { get; set; } = "roles";

    [Required]
    [MinLength(1)]
    public string AdminRole { get; set; } = "assistant_admin";
}

public sealed class LoggingOptions
{
    public bool StoreMessageText { get; set; } = true;

    public List<MaskPatternOptions> MaskPatterns { get; set; } = [];
}

public sealed class MaskPatternOptions
{
    [Required]
    [MinLength(1)]
    public string Name { get; set; } = string.Empty;

    [Required]
    [MinLength(1)]
    public string Regex { get; set; } = string.Empty;

    [Required]
    public string ReplaceWith { get; set; } = string.Empty;
}

public sealed class ResilienceOptions
{
    [Range(1, 100)]
    public int CircuitBreakerFailures { get; set; } = 5;

    [Range(1, 3600)]
    public int CircuitBreakerBreakSeconds { get; set; } = 30;

    [Range(1, 10)]
    public int CircuitBreakerHalfOpenProbes { get; set; } = 1;
}
