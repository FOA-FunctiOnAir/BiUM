using BiUM.Core.Common.Configs;
using BiUM.Core.Constants;
using BiUM.Infrastructure.Services.Locking;
using FluentAssertions;
using System.Diagnostics;
using Xunit;

namespace BiUM.Tests.Locking;

public sealed class DistributedLockBackoffTests
{
    [Theory]
    [InlineData(0, 12.5, 25)]
    [InlineData(1, 25, 50)]
    [InlineData(3, 100, 200)]
    [InlineData(10, 500, 1000)]
    [InlineData(50, 500, 1000)]
    public void GetRetryDelay_grows_exponentially_with_jitter_and_is_capped(int attempt, double minMs, double maxMs)
    {
        for (var i = 0; i < 50; i++)
        {
            var delay = DistributedLockBase.GetRetryDelay(attempt).TotalMilliseconds;

            delay.Should().BeGreaterThanOrEqualTo(minMs).And.BeLessThanOrEqualTo(maxMs);
        }
    }

    [Fact]
    public async Task AcquireAsync_gets_the_lock_soon_after_it_is_released()
    {
        var distributedLock = new InProcessDistributedLock(new BiAppOptions { Environment = BiAppEnvironments.Production, Domain = Guid.NewGuid().ToString("N") });

        var held = await distributedLock.TryAcquireAsync("capacity");

        held.Should().NotBeNull();

        _ = Task.Run(async () =>
        {
            await Task.Delay(50);
            await held!.DisposeAsync();
        });

        var stopwatch = Stopwatch.StartNew();

        await using var acquired = await distributedLock.AcquireAsync("capacity", TimeSpan.FromSeconds(5));

        stopwatch.Stop();

        acquired.Should().NotBeNull();
        stopwatch.Elapsed.Should().BeLessThan(TimeSpan.FromMilliseconds(900));
    }

    [Fact]
    public async Task AcquireAsync_returns_null_close_to_the_timeout()
    {
        var distributedLock = new InProcessDistributedLock(new BiAppOptions { Environment = BiAppEnvironments.Production, Domain = Guid.NewGuid().ToString("N") });

        await using var held = await distributedLock.TryAcquireAsync("capacity");

        var stopwatch = Stopwatch.StartNew();

        var acquired = await distributedLock.AcquireAsync("capacity", TimeSpan.FromMilliseconds(300));

        stopwatch.Stop();

        acquired.Should().BeNull();
        stopwatch.Elapsed.Should().BeLessThan(TimeSpan.FromMilliseconds(900));
    }
}