using BiUM.Core.Mapping;
using BiUM.Specialized.Mapping;
using BiUM.Tests.Helpers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using Xunit;

namespace BiUM.Tests.Mapping;

public sealed class MappingWarmupHostedServiceTests
{
    [Fact]
    public async Task ExecuteAsync_ShouldWarmUpMapperAndLogEachFailure()
    {
        var mapper = new Mock<IObjectMapper>();
        var warmup = mapper.As<IObjectMapperWarmup>();

        warmup.Setup(x => x.Warmup()).Returns(["A -> B", "C -> D"]);

        var logger = await RunAsync(mapper.Object);

        warmup.Verify(x => x.Warmup(), Times.Once);

        var entries = logger.Entries.ToList();

        Assert.Equal(2, entries.Count(e => e.Level == LogLevel.Warning));
        Assert.Contains(entries, e => e.Message == "Mapping warmup failed: A -> B");
        Assert.Contains(entries, e => e.Level == LogLevel.Information && e.Message.Contains("with 2 failure(s)", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ExecuteAsync_ShouldSkipMappersWithoutWarmupSupport()
    {
        var logger = await RunAsync(Mock.Of<IObjectMapper>());

        Assert.Empty(logger.Entries);
    }

    [Fact]
    public async Task ExecuteAsync_ShouldSkipWhenNoMapperIsRegistered()
    {
        var logger = await RunAsync(null);

        Assert.Empty(logger.Entries);
    }

    [Fact]
    public async Task ExecuteAsync_ShouldSwallowWarmupExceptions()
    {
        var mapper = new Mock<IObjectMapper>();
        var exception = new InvalidOperationException("broken profile");

        mapper.As<IObjectMapperWarmup>().Setup(x => x.Warmup()).Throws(exception);

        var logger = await RunAsync(mapper.Object);

        var entry = Assert.Single(logger.Entries);

        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Same(exception, entry.Exception);
    }

    [Fact]
    public async Task ExecuteAsync_ShouldNotWarmUpWhenAlreadyStopping()
    {
        var mapper = new Mock<IObjectMapper>();
        var warmup = mapper.As<IObjectMapperWarmup>();
        var services = new ServiceCollection();

        services.AddSingleton(mapper.Object);

        using var cancelled = new CancellationTokenSource();

        await cancelled.CancelAsync();

        var service = new MappingWarmupHostedService(services.BuildServiceProvider(), new ListLogger<MappingWarmupHostedService>());

        var startException = await Record.ExceptionAsync(() => service.StartAsync(cancelled.Token));

        if (startException is not null)
        {
            Assert.IsAssignableFrom<OperationCanceledException>(startException);
        }

        if (service.ExecuteTask is { } task)
        {
            var executeException = await Record.ExceptionAsync(() => task);

            if (executeException is not null)
            {
                Assert.IsAssignableFrom<OperationCanceledException>(executeException);
            }
        }

        warmup.Verify(x => x.Warmup(), Times.Never);
    }

    private static async Task<ListLogger<MappingWarmupHostedService>> RunAsync(IObjectMapper? mapper)
    {
        var services = new ServiceCollection();

        if (mapper is not null)
        {
            services.AddSingleton(mapper);
        }

        var logger = new ListLogger<MappingWarmupHostedService>();
        var service = new MappingWarmupHostedService(services.BuildServiceProvider(), logger);

        await service.StartAsync(CancellationToken.None);
        await service.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(10));
        await service.StopAsync(CancellationToken.None);

        return logger;
    }
}