using System.Globalization;
using Orchestrator.Core.Configuration;

namespace Orchestrator.Core.Quotas;

public sealed record QuotaDecision(
    bool IsExempt,
    int Limit,
    string DateKey,
    string ExceededMessage);

public static class QuotaResolver
{
    /// <summary>
    /// First matching role in <see cref="QuotasOptions.ByRole"/> wins; if several match,
    /// the highest limit is used (spec: first matching wins; highest if several match).
    /// </summary>
    public static QuotaDecision Resolve(
        QuotasOptions quotas,
        string employeeId,
        IEnumerable<string> roles,
        DateTimeOffset utcNow)
    {
        ArgumentNullException.ThrowIfNull(quotas);
        ArgumentException.ThrowIfNullOrWhiteSpace(employeeId);

        var tz = TimeZoneInfo.FindSystemTimeZoneById(quotas.Timezone);
        var local = TimeZoneInfo.ConvertTime(utcNow, tz);
        var dateKey = DateOnly.FromDateTime(local.DateTime).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        var isExempt = quotas.ExemptEmployeeIds.Any(id =>
            string.Equals(id, employeeId, StringComparison.OrdinalIgnoreCase));

        var roleList = roles.ToList();
        var matchingLimits = quotas.ByRole
            .Where(kv => roleList.Any(r => string.Equals(r, kv.Key, StringComparison.OrdinalIgnoreCase)))
            .Select(kv => kv.Value)
            .ToList();

        var limit = matchingLimits.Count > 0
            ? matchingLimits.Max()
            : quotas.DefaultDailyRequests;

        var message = quotas.MessageWhenExceeded.Replace("{limit}", limit.ToString(), StringComparison.Ordinal);

        return new QuotaDecision(isExempt, limit, dateKey, message);
    }

    public static bool ShouldCountAgainstQuota(bool isConfirmation, QuotasOptions quotas) =>
        !(isConfirmation && !quotas.CountConfirmations);
}
