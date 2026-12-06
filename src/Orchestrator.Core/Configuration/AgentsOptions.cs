using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;

namespace Orchestrator.Core.Configuration;

public sealed class AgentsOptions
{
    public const string SectionName = "AgentsRoot";
    public const string FileName = "agents.yaml";

    [Required]
    public List<AgentOptions> Agents { get; set; } = [];
}

public sealed class AgentOptions
{
    private static readonly Regex NamePattern = new("^[a-z0-9_]+$", RegexOptions.Compiled);

    [Required]
    [MinLength(1)]
    public string Name { get; set; } = string.Empty;

    [Required]
    [MinLength(1)]
    public string DisplayName { get; set; } = string.Empty;

    public bool Enabled { get; set; } = true;

    [Required]
    [MinLength(1)]
    public string Description { get; set; } = string.Empty;

    public List<string> UseWhen { get; set; } = [];

    public List<string> DoNotUseWhen { get; set; } = [];

    public List<string> Examples { get; set; } = [];

    [Required]
    [MinLength(1)]
    [Url]
    public string Endpoint { get; set; } = string.Empty;

    /// <summary>One of: forward_user_token | api_key | none</summary>
    [Required]
    public string Auth { get; set; } = "forward_user_token";

    public string? ApiKey { get; set; }

    public bool Writes { get; set; }

    [Range(1, 600)]
    public int TimeoutS { get; set; } = 30;

    [Range(0, 10)]
    public int Retries { get; set; }

    [Required]
    [MinLength(1)]
    public List<string> AllowedRoles { get; set; } = ["*"];

    [Range(1, 20)]
    public int MaxCallsPerRequest { get; set; } = 2;

    public string? StatusMessage { get; set; }

    /// <summary>
    /// String-only bag (YAML-safe). Known keys:
    /// <c>api_key_header</c>, <c>authorization_scheme</c>, <c>request_field</c>,
    /// <c>request_style</c> (rager|allapis), <c>category</c> (RAGER category slug).
    /// </summary>
    public Dictionary<string, string> ExtraParameters { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public bool IsValidName() => NamePattern.IsMatch(Name);

    public string ResolveStatusMessage() =>
        string.IsNullOrWhiteSpace(StatusMessage)
            ? $"Working with {DisplayName}…"
            : StatusMessage;
}

public static class AgentAuthModes
{
    public const string ForwardUserToken = "forward_user_token";
    public const string ApiKey = "api_key";
    public const string None = "none";

    public static readonly HashSet<string> All = new(StringComparer.OrdinalIgnoreCase)
    {
        ForwardUserToken,
        ApiKey,
        None
    };
}
