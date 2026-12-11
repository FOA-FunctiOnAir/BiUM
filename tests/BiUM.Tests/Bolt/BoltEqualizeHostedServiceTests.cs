using BiUM.Bolt.Database;
using BiUM.Bolt.Services;
using BiUM.Core.Common.Configs;
using BiUM.Core.Constants;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace BiUM.Tests.Bolt;

public sealed class BoltEqualizeHostedServiceTests
{
    [Fact]
    public async Task ExecuteAsync_ShouldDoNothingWhenBoltCannotBeRead()
    {
        var initialiser = new Mock<IBoltDbContextInitialiser>();
        using var started = new CancellationTokenSource();

        await started.CancelAsync();

        var (service, store) = CreateService(initialiser.Object, ReaderOptions(enable: false), started.Token);

        await service.StartAsync(CancellationToken.None);
        await service.ExecuteTask!;

        initialiser.Verify(x => x.EqualizeAsync(It.IsAny<CancellationToken>()), Times.Never);
        Assert.Null(await store.GetEqualizeAsync());
    }

    [Fact]
    public async Task ExecuteAsync_ShouldDoNothingOnTheWriter()
    {
        var initialiser = new Mock<IBoltDbContextInitialiser>();
        using var started = new CancellationTokenSource();

        await started.CancelAsync();

        var writer = new BoltOptions
        {
            Enable = true,
            Branch = BoltOptions.WriterBranch,
            Server = string.Empty,
            ConnectionString = string.Empty,
            Environment = BiAppEnvironments.Development
        };

        var (service, _) = CreateService(initialiser.Object, writer, started.Token);

        await service.StartAsync(CancellationToken.None);
        await service.ExecuteTask!;

        initialiser.Verify(x => x.EqualizeAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ExecuteAsync_ShouldWaitForApplicationStartedAndRunStartupEqualize()
    {
        var initialiser = new Mock<IBoltDbContextInitialiser>();
        using var started = new CancellationTokenSource();

        initialiser.Setup(x => x.EqualizeAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new BoltEqualizeResult { PendingGroups = 1, AppliedGroups = 1 });

        var (service, store) = CreateService(initialiser.Object, ReaderOptions(enable: true), started.Token);

        await service.StartAsync(CancellationToken.None);
        await Task.Delay(100);

        Assert.False(service.ExecuteTask!.IsCompleted);
        initialiser.Verify(x => x.EqualizeAsync(It.IsAny<CancellationToken>()), Times.Never);

        await started.CancelAsync();
        await service.ExecuteTask.WaitAsync(TimeSpan.FromSeconds(10));

        initialiser.Verify(x => x.EqualizeAsync(It.IsAny<CancellationToken>()), Times.Once);

        var run = await store.GetEqualizeAsync();

        Assert.NotNull(run);
        Assert.Equal(BoltEqualizeTriggers.Startup, run!.Trigger);
        Assert.Equal(BoltJobStatuses.Completed, run.Status);
    }

    [Fact]
    public async Task ExecuteAsync_ShouldStopWithoutEqualizeWhenStoppedBeforeApplicationStarted()
    {
        var initialiser = new Mock<IBoltDbContextInitialiser>();

        var (service, _) = CreateService(initialiser.Object, ReaderOptions(enable: true), CancellationToken.None);

        await service.StartAsync(CancellationToken.None);
        await service.StopAsync(CancellationToken.None);

        var exception = await Record.ExceptionAsync(() => service.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(10)));

        if (exception is not null)
        {
            Assert.IsAssignableFrom<OperationCanceledException>(exception);
        }

        initialiser.Verify(x => x.EqualizeAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ExecuteAsync_ShouldSwallowEqualizeFailures()
    {
        var initialiser = new Mock<IBoltDbContextInitialiser>();
        using var started = new CancellationTokenSource();

        await started.CancelAsync();

        initialiser.Setup(x => x.EqualizeAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("down"));

        var (service, store) = CreateService(initialiser.Object, ReaderOptions(enable: true), started.Token);

        await service.StartAsync(CancellationToken.None);
        await service.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.True(service.ExecuteTask.IsCompletedSuccessfully);
        Assert.Equal("down", (await store.GetEqualizeAsync())!.Error);
    }

    private static BoltOptions ReaderOptions(bool enable) => new()
    {
        Enable = enable,
        Branch = "Production",
        Server = string.Empty,
        ConnectionString = string.Empty,
        Environment = BiAppEnvironments.Production
    };

    private static (BoltEqualizeHostedService Service, BoltStatusStore Store) CreateService(IBoltDbContextInitialiser initialiser, BoltOptions options, CancellationToken applicationStarted)
    {
        var (runner, store) = BoltEqualizeRunnerTests.CreateRunner(initialiser);
        var services = new ServiceCollection();

        services.AddSingleton(runner);

        var service = new BoltEqualizeHostedService(
            services.BuildServiceProvider(),
            BoltBulkPushJobRunnerTests.NewLifetime(started: applicationStarted).Object,
            Options.Create(options),
            NullLogger<BoltEqualizeHostedService>.Instance);

        return (service, store);
    }
}