using BiUM.Bolt.Services;
using BiUM.Contract.Models.Api;
using BiUM.Core.Common.Configs;
using BiUM.Core.Constants;
using BiUM.Core.Locking;
using BiUM.Infrastructure.Services.Locking;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BiUM.Tests.Bolt;

public sealed class BoltCompareJobRunnerTests
{
    [Fact]
    public async Task StartAsync_ShouldCompareAllSourcesAndCompleteWithoutDifferences()
    {
        var (runner, store) = CreateRunner(services =>
        {
            services.AddScoped<IBoltPushSource>(_ => new BoltBulkPushJobRunnerTests.FakePushSource("A", 0, [Guid.NewGuid(), Guid.NewGuid()], null));
            services.AddScoped<IBoltPushSource>(_ => new BoltBulkPushJobRunnerTests.FakePushSource("B", 1, [Guid.NewGuid()], null));
        });

        var started = await runner.StartAsync(BoltBulkPushJobRunnerTests.NewContext(), CancellationToken.None);

        Assert.NotNull(started);
        Assert.Equal(BoltJobStatuses.Running, started!.Status);

        var finished = await WaitForFinishAsync(store);

        Assert.Equal(started.Id, finished.Id);
        Assert.Equal(BoltJobStatuses.Completed, finished.Status);
        Assert.Equal(3, finished.Total);
        Assert.Equal(3, finished.Processed);
        Assert.Equal(0, finished.DifferenceCount);
        Assert.Equal(0, finished.ErrorCount);
        Assert.Null(finished.CurrentSource);
        Assert.Empty(await store.GetCompareItemsAsync(store.ServiceKey));
    }

    [Fact]
    public async Task StartAsync_ShouldStoreErrorItemsForFailingPushes()
    {
        var failing = Guid.NewGuid();
        var throwing = Guid.NewGuid();

        var (runner, store) = CreateRunner(services =>
        {
            services.AddScoped<IBoltPushSource>(_ => new BoltBulkPushJobRunnerTests.FakePushSource("Source", 3, [failing, throwing, Guid.NewGuid()], null)
            {
                FailIds = [failing],
                ThrowIds = [throwing]
            });
        });

        await runner.StartAsync(BoltBulkPushJobRunnerTests.NewContext(), CancellationToken.None);

        var finished = await WaitForFinishAsync(store);
        var items = await WaitForItemsAsync(store, 2);

        Assert.Equal(BoltJobStatuses.CompletedWithErrors, finished.Status);
        Assert.Equal(2, finished.ErrorCount);
        Assert.Equal(0, finished.DifferenceCount);
        Assert.Equal(2, items.Count);
        Assert.All(items, i => Assert.Equal(BoltCompareKinds.Error, i.Kind));
        Assert.Contains(items, i => i.RootId == failing && i.Key == BoltCompareEngine.BuildKey("Source", failing) && i.Error == "push failed");
        Assert.Contains(items, i => i.RootId == throwing && i.Error == "boom" && i.SourceOrder == 3);
    }

    [Fact]
    public async Task StartAsync_ShouldFailWhenCollectingIdsThrows()
    {
        var (runner, store) = CreateRunner(services =>
        {
            services.AddScoped<IBoltPushSource>(_ => new BoltBulkPushJobRunnerTests.FakePushSource("Source", 0, [], null) { ThrowOnGetIds = true });
        });

        await runner.StartAsync(BoltBulkPushJobRunnerTests.NewContext(), CancellationToken.None);

        var finished = await WaitForFinishAsync(store);

        Assert.Equal(BoltJobStatuses.Failed, finished.Status);
        Assert.Contains("ids failed", finished.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task StartAsync_ShouldRejectSecondStartWhileRunningAndAllowItAfterwards()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var (runner, store) = CreateRunner(services =>
        {
            services.AddScoped<IBoltPushSource>(_ => new BlockingSource(gate.Task));
        });

        var first = await runner.StartAsync(BoltBulkPushJobRunnerTests.NewContext(), CancellationToken.None);

        Assert.NotNull(first);
        Assert.Null(await runner.StartAsync(BoltBulkPushJobRunnerTests.NewContext(), CancellationToken.None));

        gate.SetResult();

        await WaitForFinishAsync(store);

        var deadline = DateTime.UtcNow.AddSeconds(10);
        BoltCompareJobDto? second = null;

        while (second is null && DateTime.UtcNow < deadline)
        {
            second = await runner.StartAsync(BoltBulkPushJobRunnerTests.NewContext(), CancellationToken.None);

            if (second is null)
            {
                await Task.Delay(20);
            }
        }

        Assert.NotNull(second);
        Assert.NotEqual(first!.Id, second!.Id);
    }

    [Fact]
    public async Task StartAsync_ShouldReturnNullWhenDistributedLockIsHeld()
    {
        var distributedLock = new InProcessDistributedLock(new BiAppOptions { Environment = BiAppEnvironments.Development, Domain = Guid.NewGuid().ToString("N") });

        var held = await distributedLock.TryAcquireAsync(BoltCompareJobRunner.LockName);

        Assert.NotNull(held);

        var (runner, store) = CreateRunner(_ => { }, distributedLock);

        Assert.Null(await runner.StartAsync(BoltBulkPushJobRunnerTests.NewContext(), CancellationToken.None));
        Assert.Null(await store.GetCompareAsync());

        await held!.DisposeAsync();

        Assert.NotNull(await runner.StartAsync(BoltBulkPushJobRunnerTests.NewContext(), CancellationToken.None));
    }

    private static (BoltCompareJobRunner Runner, BoltStatusStore Store) CreateRunner(Action<IServiceCollection> configure, IDistributedLock? distributedLock = null)
    {
        var services = new ServiceCollection();

        configure(services);

        var provider = services.BuildServiceProvider();
        var store = BoltStatusStoreTests.CreateStore(null, "Parameters");
        var runner = new BoltCompareJobRunner(
            provider.GetRequiredService<IServiceScopeFactory>(),
            BoltBulkPushJobRunnerTests.NewLifetime().Object,
            store,
            NullLogger<BoltCompareJobRunner>.Instance,
            distributedLock);

        return (runner, store);
    }

    private static async Task<BoltCompareJobDto> WaitForFinishAsync(BoltStatusStore store)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);

        while (DateTime.UtcNow < deadline)
        {
            var job = await store.GetCompareAsync();

            if (job is { FinishedAt: not null })
            {
                return job;
            }

            await Task.Delay(20);
        }

        throw new TimeoutException("Bolt compare job did not finish.");
    }

    private static async Task<IReadOnlyList<BoltCompareItemDto>> WaitForItemsAsync(BoltStatusStore store, int count)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        IReadOnlyList<BoltCompareItemDto> items = [];

        while (DateTime.UtcNow < deadline)
        {
            items = await store.GetCompareItemsAsync(store.ServiceKey);

            if (items.Count >= count)
            {
                return items;
            }

            await Task.Delay(20);
        }

        return items;
    }

    private sealed class BlockingSource : IBoltPushSource
    {
        private readonly Task _gate;

        public BlockingSource(Task gate)
        {
            _gate = gate;
        }

        public string Name => "Blocking";

        public int Order => 0;

        public async Task<IReadOnlyList<Guid>> GetIdsAsync(CancellationToken cancellationToken)
        {
            await _gate;

            return [];
        }

        public Task<ApiResponse> PushAsync(Guid id, CancellationToken cancellationToken)
        {
            return Task.FromResult(new ApiResponse());
        }
    }
}