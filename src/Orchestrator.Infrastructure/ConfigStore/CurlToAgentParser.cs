using System.Text.RegularExpressions;
using Orchestrator.Core.Configuration;

namespace Orchestrator.Infrastructure.ConfigStore;

public sealed record CurlParseResult(
    bool Succeeded,
    AgentOptions? Agent,
    IReadOnlyList<string> Notes,
    IReadOnlyList<string> Errors);

/// <summary>
/// Best-effort parser that turns a pasted <c>curl</c> command into agent connection settings
/// (endpoint URL + auth). The orchestrator still POSTs its own AgentRequest JSON to that endpoint.
/// </summary>
public static partial class CurlToAgentParser
{
    public static CurlParseResult Parse(string curl, string? preferredName = null)
    {
        if (string.IsNullOrWhiteSpace(curl))
            return Fail("Paste a curl command.");

        var normalized = Normalize(curl);
        if (!normalized.Contains("curl", StringComparison.OrdinalIgnoreCase))
            return Fail("Expected a curl command starting with curl.");

        var tokens = Tokenize(normalized);
        if (tokens.Count == 0)
            return Fail("Could not tokenize the curl command.");

        string? url = null;
        string? method = null;
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var notes = new List<string>();

        for (var i = 0; i < tokens.Count; i++)
        {
            var t = tokens[i];
            if (t is "curl" or "curl.exe")
                continue;

            if (t is "-X" or "--request")
            {
                if (i + 1 < tokens.Count)
                    method = tokens[++i];
                continue;
            }

            if (t is "-H" or "--header")
            {
                if (i + 1 >= tokens.Count)
                    continue;
                var header = tokens[++i];
                var split = header.IndexOf(':');
                if (split <= 0)
                    continue;
                var headerName = header[..split].Trim();
                var value = header[(split + 1)..].Trim();
                headers[headerName] = value;
                continue;
            }

            if (t is "-u" or "--user")
            {
                if (i + 1 >= tokens.Count)
                    continue;
                var userPass = tokens[++i];
                headers["Authorization"] = "Basic " + Convert.ToBase64String(
                    System.Text.Encoding.UTF8.GetBytes(userPass));
                continue;
            }

            if (t.StartsWith('-'))
            {
                // Skip known flags that take a value.
                if (t is "-d" or "--data" or "--data-raw" or "--data-binary" or "--data-urlencode"
                    or "-A" or "--user-agent" or "-e" or "--referer" or "-b" or "--cookie"
                    or "--url" or "-o" or "--output" or "-w" or "--write-out"
                    or "--connect-timeout" or "--max-time")
                {
                    if (i + 1 < tokens.Count)
                        i++;
                }

                continue;
            }

            if (LooksLikeUrl(t))
                url = t.Trim('\'', '"');
        }

        // --url value form
        for (var i = 0; i < tokens.Count - 1; i++)
        {
            if (tokens[i] is "--url" && LooksLikeUrl(tokens[i + 1]))
                url = tokens[i + 1].Trim('\'', '"');
        }

        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return Fail("Could not find an absolute URL in the curl command.");

        if (!string.IsNullOrWhiteSpace(method) &&
            !string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase))
        {
            notes.Add($"Curl uses {method}; the orchestrator always POSTs AgentRequest JSON to the agent endpoint.");
        }
        else
        {
            notes.Add("Orchestrator will POST its AgentRequest JSON to this endpoint (curl body is ignored).");
        }

        var (auth, apiKey, extra, authNotes) = InferAuth(headers);
        notes.AddRange(authNotes);

        var name = preferredName;
        if (string.IsNullOrWhiteSpace(name))
            name = SuggestName(uri);

        var display = ToDisplayName(name);

        var agent = new AgentOptions
        {
            Name = name,
            DisplayName = display,
            Enabled = true,
            Description = $"Imported from curl ({uri.Host}).",
            Endpoint = url,
            Auth = auth,
            ApiKey = apiKey,
            Writes = false,
            TimeoutS = 30,
            Retries = 0,
            AllowedRoles = ["*"],
            MaxCallsPerRequest = 2,
            StatusMessage = $"Calling {display}…",
            ExtraParameters = extra,
            Examples = [],
            UseWhen = [],
            DoNotUseWhen = []
        };

        return new CurlParseResult(true, agent, notes, []);
    }

    private static (string Auth, string? ApiKey, Dictionary<string, string> Extra, List<string> Notes)
        InferAuth(Dictionary<string, string> headers)
    {
        var notes = new List<string>();
        var extra = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        if (headers.TryGetValue("Authorization", out var authorization))
        {
            if (authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            {
                var token = authorization["Bearer ".Length..].Trim();
                extra["api_key_header"] = "Authorization";
                extra["authorization_scheme"] = "Bearer";
                notes.Add("Detected Authorization: Bearer — stored as api_key auth.");
                return (AgentAuthModes.ApiKey, token, extra, notes);
            }

            if (authorization.StartsWith("Basic ", StringComparison.OrdinalIgnoreCase))
            {
                var token = authorization["Basic ".Length..].Trim();
                extra["api_key_header"] = "Authorization";
                extra["authorization_scheme"] = "Basic";
                notes.Add("Detected Authorization: Basic — stored as api_key auth.");
                return (AgentAuthModes.ApiKey, token, extra, notes);
            }

            extra["api_key_header"] = "Authorization";
            extra["authorization_scheme"] = "";
            notes.Add("Detected Authorization header — stored raw value as api_key.");
            return (AgentAuthModes.ApiKey, authorization, extra, notes);
        }

        foreach (var headerName in new[] { "X-Api-Key", "x-api-key", "api-key", "Api-Key", "Ocp-Apim-Subscription-Key" })
        {
            if (!headers.TryGetValue(headerName, out var value))
                continue;

            extra["api_key_header"] = headerName;
            notes.Add($"Detected {headerName} — stored as api_key auth.");
            return (AgentAuthModes.ApiKey, value, extra, notes);
        }

        notes.Add("No auth headers found — auth set to none.");
        return (AgentAuthModes.None, null, extra, notes);
    }

    private static string SuggestName(Uri uri)
    {
        var parts = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        for (var i = parts.Length - 1; i >= 0; i--)
        {
            var part = parts[i];
            if (part is "agent" or "api" or "v1" or "v2")
                continue;
            var cleaned = SanitizeName(part);
            if (cleaned.Length >= 2)
                return cleaned;
        }

        var host = SanitizeName(uri.Host.Split('.')[0]);
        return string.IsNullOrWhiteSpace(host) ? "imported_agent" : host;
    }

    private static string SanitizeName(string value)
    {
        var s = value.ToLowerInvariant();
        s = NonNameChars().Replace(s, "_");
        s = CollapseUnderscores().Replace(s, "_").Trim('_');
        if (s.Length == 0 || !char.IsAsciiLetter(s[0]) && s[0] != '_')
            s = "a_" + s;
        return s.Length > 40 ? s[..40].TrimEnd('_') : s;
    }

    private static string ToDisplayName(string name) =>
        string.Join(' ', name.Split('_', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => char.ToUpperInvariant(p[0]) + p[1..]));

    private static string Normalize(string curl)
    {
        var s = curl.Replace("\r\n", "\n");
        // Join bash line continuations.
        s = LineContinuation().Replace(s, " ");
        return s.Trim();
    }

    private static bool LooksLikeUrl(string token) =>
        token.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
        token.StartsWith("https://", StringComparison.OrdinalIgnoreCase);

    private static List<string> Tokenize(string input)
    {
        var list = new List<string>();
        var i = 0;
        while (i < input.Length)
        {
            while (i < input.Length && char.IsWhiteSpace(input[i]))
                i++;
            if (i >= input.Length)
                break;

            var c = input[i];
            if (c is '"' or '\'')
            {
                var quote = c;
                i++;
                var start = i;
                while (i < input.Length && input[i] != quote)
                {
                    if (input[i] == '\\' && i + 1 < input.Length)
                        i += 2;
                    else
                        i++;
                }

                list.Add(Unescape(input[start..i], quote));
                if (i < input.Length)
                    i++;
                continue;
            }

            var begin = i;
            while (i < input.Length && !char.IsWhiteSpace(input[i]))
                i++;
            list.Add(input[begin..i]);
        }

        return list;
    }

    private static string Unescape(string value, char quote)
    {
        if (quote == '\'')
            return value; // bash single quotes are literal
        return value.Replace("\\\"", "\"", StringComparison.Ordinal)
            .Replace("\\'", "'", StringComparison.Ordinal)
            .Replace("\\\\", "\\", StringComparison.Ordinal);
    }

    private static CurlParseResult Fail(string error) =>
        new(false, null, [], [error]);

    [GeneratedRegex(@"\\\s*\n", RegexOptions.CultureInvariant)]
    private static partial Regex LineContinuation();

    [GeneratedRegex(@"[^a-z0-9_]+", RegexOptions.CultureInvariant)]
    private static partial Regex NonNameChars();

    [GeneratedRegex(@"_+", RegexOptions.CultureInvariant)]
    private static partial Regex CollapseUnderscores();
}
