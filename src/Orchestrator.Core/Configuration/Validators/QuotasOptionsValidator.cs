using Microsoft.Extensions.Options;

namespace Orchestrator.Core.Configuration.Validators;

public sealed class QuotasOptionsValidator : IValidateOptions<QuotasOptions>
{
    public ValidateOptionsResult Validate(string? name, QuotasOptions options)
    {
        var failures = new List<string>();

        if (string.IsNullOrWhiteSpace(options.Timezone))
        {
            failures.Add("timezone is required.");
        }
        else
        {
            try
            {
                _ = TimeZoneInfo.FindSystemTimeZoneById(options.Timezone);
            }
            catch (TimeZoneNotFoundException)
            {
                failures.Add($"timezone '{options.Timezone}' is not a valid system time zone id.");
            }
            catch (InvalidTimeZoneException)
            {
                failures.Add($"timezone '{options.Timezone}' is not a valid system time zone id.");
            }
        }

        foreach (var (role, limit) in options.ByRole)
        {
            if (string.IsNullOrWhiteSpace(role))
                failures.Add("by_role contains an empty role name.");

            if (limit < 0)
                failures.Add($"by_role.{role} must be >= 0.");
        }

        if (string.IsNullOrWhiteSpace(options.MessageWhenExceeded))
            failures.Add("message_when_exceeded is required.");

        return failures.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(failures);
    }
}
