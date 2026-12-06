using System.ComponentModel.DataAnnotations;

namespace Orchestrator.Core.Configuration;

public sealed class QuotasOptions
{
    public const string SectionName = "Quotas";
    public const string FileName = "quotas.yaml";

    [Required]
    [MinLength(1)]
    public string Timezone { get; set; } = "Asia/Riyadh";

    [Range(0, 10_000)]
    public int DefaultDailyRequests { get; set; } = 5;

    public Dictionary<string, int> ByRole { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public List<string> ExemptEmployeeIds { get; set; } = [];

    public bool CountConfirmations { get; set; }

    [Required]
    [MinLength(1)]
    public string MessageWhenExceeded { get; set; } =
        "You've used all {limit} requests for today. Your quota resets at midnight.";
}
