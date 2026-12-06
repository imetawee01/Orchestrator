using System.Text.RegularExpressions;

namespace Orchestrator.Infrastructure.ConfigStore;

/// <summary>
/// Resolves <c>${ENV:NAME}</c> placeholders. Secrets must not live in YAML.
/// Missing environment variables resolve to empty string.
/// </summary>
public static partial class EnvPlaceholderResolver
{
    [GeneratedRegex(@"\$\{ENV:(?<name>[A-Za-z_][A-Za-z0-9_]*)\}", RegexOptions.CultureInvariant)]
    private static partial Regex EnvRegex();

    public static string Resolve(string input)
    {
        if (string.IsNullOrEmpty(input))
            return input;

        return EnvRegex().Replace(input, match =>
        {
            var name = match.Groups["name"].Value;
            return Environment.GetEnvironmentVariable(name) ?? string.Empty;
        });
    }

    public static bool ContainsPlaceholder(string? input) =>
        !string.IsNullOrEmpty(input) && EnvRegex().IsMatch(input);
}
