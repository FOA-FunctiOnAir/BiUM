using BiUM.Bolt.Database;
using BiUM.Bolt.Services;
using BiUM.Core.Common.Configs;
using BiUM.Core.Constants;
using BiUM.Core.Locking;
using BiUM.Infrastructure.Services.Locking;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace BiUM.Tests.Bolt;

public sealed class BoltEqualizeRunnerTests
{
    [Fact]
    public async Task RunAsync_ShouldApplyAndStoreCompletedRun()
    {
        var initialiser = new Mock<IBoltDbContextInitialiser>();

        initialiser.Setup(x => x.EqualizeAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new BoltEqualizeResult { PendingGroups = 4, AppliedGroups = 3, ClearedKeys = 12 });

        var (runner, store) = CreateRunner(initialiser.Object);

        var run = await runner.RunAsync(BoltEqualizeTriggers.Startup, CancellationToken.None);

        Assert.NotNull(run);
        Assert.Equal(BoltEqualizeTriggers.Startup, run!.Trigger);
        Assert.Equal(BoltJobStatuses.Completed, run.Status);
        Assert.Equal(4, run.PendingGroups);
        Assert.Equal(3, run.AppliedGroups);
        Assert.Equal(12, run.ClearedKeys);
        Assert.Null(run.Error);
        Assert.NotNull(run.FinishedAt);
        Assert.Same(run, await store.GetEqualizeAsync());
        Assert.Same(run, await runner.GetLastRunAsync());
    }

    [Fact]
    public async Task RunAsync_ShouldMarkRunFailedWhenResultHasError()
    {
        var initialiser = new Mock<IBoltDbContextInitialiser>();

        initialiser.Setup(x => x.EqualizeAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new BoltEqualizeResult { PendingGroups = 2, AppliedGroups = 1, Error = "group failed" });

        var (runner, _) = CreateRunner(initialiser.Object);

        var run = await runner.RunAsync(BoltEqualizeTriggers.Manual, CancellationToken.None);

        Assert.Equal(BoltJobStatuses.Failed, run!.Status);
        Assert.Equal("group failed", run.Error);
        Assert.Equal(1, run.AppliedGroups);
    }

    [Fact]
    public async Task RunAsync_ShouldMarkRunFailedWhenEqualizeThrows()
    {
        var initialiser = new Mock<IBoltDbContextInitialiser>();

        initialiser.Setup(x => x.EqualizeAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("bolt unreachable"));

        var (runner, _) = CreateRunner(initialiser.Object);

        var run = await runner.RunAsync(BoltEqualizeTriggers.Manual, CancellationToken.None);

        Assert.Equal(BoltJobStatuses.Failed, run!.Status);
        Assert.Equal("bolt unreachable", run.Error);
        Assert.NotNull(run.FinishedAt);
    }

    [Fact]
    public async Task RunAsync_ShouldReportCancelledWhenStoppingTokenIsCancelled()
    {
        using var stopping = new CancellationTokenSource();
        var initialiser = new Mock<IBoltDbContextInitialiser>();

        initialiser.Setup(x => x.EqualizeAsync(It.IsAny<CancellationToken>()))
            .Returns<CancellationToken>(async token =>
            {
                await stopping.CancelAsync();
                token.ThrowIfCancellationRequested();

                return new BoltEqualizeResult();
            });

        var (runner, _) = CreateRunner(initialiser.Object);

        var run = await runner.RunAsync(BoltEqualizeTriggers.Startup, stopping.Token);

        Assert.Equal(BoltJobStatuses.Failed, run!.Status);
        Assert.Equal("Cancelled", run.Error);
    }

    [Fact]
    public async Task RunAsync_ShouldReturnNullWhileAnotherRunIsActiveAndAllowNextRunAfterwards()
    {
        var gate = new TaskCompletionSource<BoltEqualizeResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var initialiser = new Mock<IBoltDbContextInitialiser>();

        initialiser.Setup(x => x.EqualizeAsync(It.IsAny<CancellationToken>())).Returns(() => gate.Task);

        var (runner, _) = CreateRunner(initialiser.Object);

        var first = await runner.StartAsync(BoltEqualizeTriggers.Manual, CancellationToken.None);

        Assert.NotNull(first);
        Assert.Equal(BoltJobStatuses.Running, first!.Status);
        Assert.Null(await runner.RunAsync(BoltEqualizeTriggers.Startup, CancellationToken.None));
        Assert.Null(await runner.StartAsync(BoltEqualizeTriggers.Manual, CancellationToken.None));

        gate.SetResult(new BoltEqualizeResult { PendingGroups = 1, AppliedGroups = 1 });

        var deadline = DateTime.UtcNow.AddSeconds(10);
        BoltEqualizeRunDto? second = null;

        while (second is null && DateTime.UtcNow < deadline)
        {
            second = await runner.RunAsync(BoltEqualizeTriggers.Manual, CancellationToken.None);

            if (second is null)
            {
                await Task.Delay(20);
            }
        }

        Assert.NotNull(second);
        Assert.Equal(BoltJobStatuses.Completed, first.Status);
        Assert.Equal(BoltJobStatuses.Completed, second!.Status);
    }

    [Fact]
    public async Task RunAsync_ShouldReturnNullWhenDistributedLockIsHeld()
    {
        var distributedLock = new InProcessDistributedLock(new BiAppOptions { Environment = BiAppEnvironments.Production, Domain = Guid.NewGuid().ToString("N") });
        var initialiser = new Mock<IBoltDbContextInitialiser>();

        initialiser.Setup(x => x.EqualizeAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new BoltEqualizeResult());

        var held = await distributedLock.TryAcquireAsync(BoltEqualizeRunner.LockName);

        Assert.NotNull(held);

        var (runner, store) = CreateRunner(initialiser.Object, distributedLock);

        Assert.Null(await runner.RunAsync(BoltEqualizeTriggers.Startup, CancellationToken.None));
        Assert.Null(await store.GetEqualizeAsync());
        initialiser.Verify(x => x.EqualizeAsync(It.IsAny<CancellationToken>()), Times.Never);

        await held!.DisposeAsync();

        var run = await runner.RunAsync(BoltEqualizeTriggers.Startup, CancellationToken.None);

        Assert.Equal(BoltJobStatuses.Completed, run!.Status);
        Assert.NotNull(await distributedLock.TryAcquireAsync(BoltEqualizeRunner.LockName));
    }

    internal static (BoltEqualizeRunner Runner, BoltStatusStore Store) CreateRunner(IBoltDbContextInitialiser initialiser, IDistributedLock? distributedLock = null)
    {
        var services = new ServiceCollection();

        services.AddScoped(_ => initialiser);

        var provider = services.BuildServiceProvider();
        var store = BoltStatusStoreTests.CreateStore(null, "Parameters");
        var runner = new BoltEqualizeRunner(
            provider.GetRequiredService<IServiceScopeFactory>(),
            BoltBulkPushJobRunnerTests.NewLifetime().Object,
            store,
            NullLogger<BoltEqualizeRunner>.Instance,
            distributedLock);

        return (runner, store);
    }
}