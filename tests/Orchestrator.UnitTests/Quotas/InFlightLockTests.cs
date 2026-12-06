using Orchestrator.Infrastructure.Redis;
using Shouldly;

namespace Orchestrator.UnitTests.Quotas;

public sealed class InFlightLockTests
{
    [Fact]
    public async Task Second_acquire_fails_until_release()
    {
        var locks = new InMemoryInFlightLock();
        (await locks.TryAcquireAsync("emp", TimeSpan.FromSeconds(30))).ShouldBeTrue();
        (await locks.TryAcquireAsync("emp", TimeSpan.FromSeconds(30))).ShouldBeFalse();

        await locks.ReleaseAsync("emp");
        (await locks.TryAcquireAsync("emp", TimeSpan.FromSeconds(30))).ShouldBeTrue();
    }

    [Fact]
    public async Task Expired_lock_can_be_reacquired()
    {
        var locks = new InMemoryInFlightLock();
        (await locks.TryAcquireAsync("emp", TimeSpan.FromMilliseconds(30))).ShouldBeTrue();
        await Task.Delay(60);
        (await locks.TryAcquireAsync("emp", TimeSpan.FromSeconds(30))).ShouldBeTrue();
    }
}
