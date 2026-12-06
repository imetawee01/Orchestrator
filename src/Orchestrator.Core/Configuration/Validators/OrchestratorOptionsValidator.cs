using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;

namespace Orchestrator.Core.Configuration.Validators;

public sealed class OrchestratorOptionsValidator : IValidateOptions<OrchestratorOptions>
{
    public ValidateOptionsResult Validate(string? name, OrchestratorOptions options)
    {
        var failures = new List<string>();

        if (string.IsNullOrWhiteSpace(options.Assistant.Name))
            failures.Add("assistant.name is required.");

        if (string.IsNullOrWhiteSpace(options.Assistant.SystemPromptFile))
            failures.Add("assistant.system_prompt_file is required.");

        if (options.Models.Count == 0)
            failures.Add("models must contain at least one named endpoint.");

        foreach (var (modelName, model) in options.Models)
        {
            if (string.IsNullOrWhiteSpace(model.BaseUrl) ||
                !Uri.TryCreate(model.BaseUrl, UriKind.Absolute, out var uri) ||
                (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                failures.Add($"models.{modelName}.base_url must be an absolute http(s) URL.");
            }

            if (string.IsNullOrWhiteSpace(model.Model))
                failures.Add($"models.{modelName}.model is required.");
        }

        if (!options.Models.ContainsKey(options.Routing.Model))
            failures.Add($"routing.model '{options.Routing.Model}' is not defined in models.");

        if (options.Confirmation.ConfirmWords.Count == 0)
            failures.Add("confirmation.confirm_words must contain at least one word.");

        if (string.IsNullOrWhiteSpace(options.Auth.JwksUrl) &&
            string.IsNullOrWhiteSpace(options.Auth.JwksFile))
        {
            failures.Add("auth requires either jwks_url or jwks_file.");
        }

        if (!string.IsNullOrWhiteSpace(options.Auth.JwksUrl) &&
            !Uri.TryCreate(options.Auth.JwksUrl, UriKind.Absolute, out _))
        {
            failures.Add("auth.jwks_url must be an absolute URL when set.");
        }

        for (var i = 0; i < options.Logging.MaskPatterns.Count; i++)
        {
            var pattern = options.Logging.MaskPatterns[i];
            if (string.IsNullOrWhiteSpace(pattern.Name))
                failures.Add($"logging.mask_patterns[{i}].name is required.");

            if (string.IsNullOrWhiteSpace(pattern.Regex))
            {
                failures.Add($"logging.mask_patterns[{i}].regex is required.");
                continue;
            }

            try
            {
                _ = new Regex(pattern.Regex, RegexOptions.Compiled, TimeSpan.FromSeconds(1));
            }
            catch (ArgumentException ex)
            {
                failures.Add($"logging.mask_patterns[{i}].regex is invalid: {ex.Message}");
            }
        }

        return failures.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(failures);
    }
}
