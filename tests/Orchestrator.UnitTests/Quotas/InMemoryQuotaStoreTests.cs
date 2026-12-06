using Orchestrator.Infrastructure.Redis;
using Shouldly;

namespace Orchestrator.UnitTests.Quotas;

public sealed class InMemoryQuotaStoreTests
{
    [Fact]
    public async Task Blocks_sixth_request_when_limit_is_five()
    {
        var store = new InMemoryQuotaStore();
        for (var i = 1; i <= 5; i++)
        {
            var ok = await store.TryIncrementAsync("emp", "2026-11-22", 5);
            ok.Allowed.ShouldBeTrue();
            ok.Used.ShouldBe(i);
            ok.Remaining.ShouldBe(5 - i);
        }

        var blocked = await store.TryIncrementAsync("emp", "2026-11-22", 5);
        blocked.Allowed.ShouldBeFalse();
        blocked.Used.ShouldBe(5);
        blocked.Remaining.ShouldBe(0);

        (await store.GetUsedAsync("emp", "2026-11-22")).ShouldBe(5);
    }

    [Fact]
    public async Task Separate_date_keys_have_independent_counters()
    {
        var store = new InMemoryQuotaStore();
        (await store.TryIncrementAsync("emp", "2026-11-21", 5)).Allowed.ShouldBeTrue();
        (await store.TryIncrementAsync("emp", "2026-11-22", 5)).Allowed.ShouldBeTrue();
        (await store.GetUsedAsync("emp", "2026-11-21")).ShouldBe(1);
        (await store.GetUsedAsync("emp", "2026-11-22")).ShouldBe(1);
    }
}
