using Orchestrator.Core.Configuration;
using Orchestrator.Core.Quotas;
using Shouldly;

namespace Orchestrator.UnitTests.Quotas;

public sealed class QuotaResolverTests
{
    [Fact]
    public void Uses_Asia_Riyadh_date_key_with_midnight_rollover()
    {
        var quotas = new QuotasOptions
        {
            Timezone = "Asia/Riyadh",
            DefaultDailyRequests = 5,
            MessageWhenExceeded = "limit {limit}"
        };

        // 2026-11-21 21:30 UTC = 2026-11-22 00:30 Asia/Riyadh
        var justAfterMidnightUtc = new DateTimeOffset(2026, 11, 21, 21, 30, 0, TimeSpan.Zero);
        var beforeMidnightUtc = new DateTimeOffset(2026, 11, 21, 20, 30, 0, TimeSpan.Zero);

        var after = QuotaResolver.Resolve(quotas, "emp-1", ["employee"], justAfterMidnightUtc);
        var before = QuotaResolver.Resolve(quotas, "emp-1", ["employee"], beforeMidnightUtc);

        before.DateKey.ShouldBe("2026-11-21");
        after.DateKey.ShouldBe("2026-11-22");
    }

    [Fact]
    public void Picks_highest_matching_role_limit()
    {
        var quotas = new QuotasOptions
        {
            Timezone = "Asia/Riyadh",
            DefaultDailyRequests = 5,
            ByRole = new Dictionary<string, int>
            {
                ["manager"] = 10,
                ["it_support"] = 20
            },
            MessageWhenExceeded = "used {limit}"
        };

        var decision = QuotaResolver.Resolve(
            quotas,
            "emp-1",
            ["employee", "manager", "it_support"],
            DateTimeOffset.UtcNow);

        decision.Limit.ShouldBe(20);
        decision.ExceededMessage.ShouldBe("used 20");
    }

    [Fact]
    public void Marks_exempt_employees()
    {
        var quotas = new QuotasOptions
        {
            Timezone = "Asia/Riyadh",
            DefaultDailyRequests = 5,
            ExemptEmployeeIds = ["tester-1"],
            MessageWhenExceeded = "x"
        };

        QuotaResolver.Resolve(quotas, "tester-1", [], DateTimeOffset.UtcNow).IsExempt.ShouldBeTrue();
    }

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(true, true, true)]
    [InlineData(false, false, true)]
    public void Confirmation_counting_respects_config(bool isConfirmation, bool countConfirmations, bool expected)
    {
        var quotas = new QuotasOptions { CountConfirmations = countConfirmations, MessageWhenExceeded = "x", Timezone = "Asia/Riyadh" };
        QuotaResolver.ShouldCountAgainstQuota(isConfirmation, quotas).ShouldBe(expected);
    }
}
