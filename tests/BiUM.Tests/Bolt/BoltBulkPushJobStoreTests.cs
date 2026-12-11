using BiUM.Bolt.Services;
using BiUM.Contract.Models.Caching.Redis;
using BiUM.Core.Caching.Redis;
using BiUM.Core.Common.Configs;
using BiUM.Core.Constants;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace BiUM.Tests.Bolt;

public sealed class BoltBulkPushJobStoreTests
{
    [Theory]
    [InlineData("Production", "Parameters", "bium:bolt-push:production:parameters:")]
    [InlineData(" Development ", " Energy.Tracking ", "bium:bolt-push:development:energy.tracking:")]
    [InlineData(null, null, "bium:bolt-push:::")]
    public void BuildKeyPrefix_ShouldLowercaseAndTrim(string? environment, string? domain, string expected)
    {
        Assert.Equal(expected, BoltBulkPushJobStore.BuildKeyPrefix(environment, domain));
    }

    [Fact]
    public async Task SaveAndGet_ShouldUseMemoryWithoutRedis()
    {
        var store = CreateStore(new ServiceCollection());
        var job = NewJob(BoltBulkPushJobRunner.StatusRunning);

        await store.SaveAsync(job, current: false);

        Assert.Same(job, await store.GetAsync(job.Id));
        Assert.Null(await store.GetAsync(Guid.NewGuid()));
        Assert.Null(await store.GetCurrentAsync());
    }

    [Fact]
    public async Task GetCurrentAsync_ShouldReturnLastJobSavedAsCurrent()
    {
        var store = CreateStore(new ServiceCollection());
        var first = NewJob(BoltBulkPushJobRunner.StatusCompleted);
        var second = NewJob(BoltBulkPushJobRunner.StatusRunning);

        await store.SaveAsync(first, current: true);
        await store.SaveAsync(second, current: true);

        var updated = new BoltBulkPushJobDto { Id = first.Id, Status = BoltBulkPushJobRunner.StatusFailed };

        await store.SaveAsync(updated, current: false);

        Assert.Same(second, await store.GetCurrentAsync());
        Assert.Same(updated, await store.GetAsync(first.Id));
    }

    [Fact]
    public async Task SaveAsync_ShouldMirrorJobToStatusStoreWhenRegistered()
    {
        var statusStore = BoltStatusStoreTests.CreateStore(null, "Parameters");
        var services = new ServiceCollection();

        services.AddSingleton(statusStore);

        var store = CreateStore(services);
        var job = NewJob(BoltBulkPushJobRunner.StatusRunning);

        await store.SaveAsync(job, current: true);

        Assert.Same(job, (await statusStore.GetStatusAsync("Parameters")).Push);
    }

    [Fact]
    public async Task SaveAsync_ShouldWriteJobAndCurrentPointerToRedis()
    {
        var redis = new Mock<IRedisClient>();
        var services = new ServiceCollection();

        services.AddSingleton(redis.Object);

        var store = CreateStore(services);
        var job = NewJob(BoltBulkPushJobRunner.StatusRunning);
        var prefix = BoltBulkPushJobStore.BuildKeyPrefix(BiAppEnvironments.Development, "Parameters");

        await store.SaveAsync(job, current: true);
        await store.SaveAsync(job, current: false);

        redis.Verify(x => x.AddAsync(prefix + job.Id.ToString("N"), job, BoltBulkPushJobStore.JobTimeToLive), Times.Exactly(2));
        redis.Verify(x => x.AddAsync<Guid?>(prefix + "current", job.Id, BoltBulkPushJobStore.JobTimeToLive), Times.Once);
    }

    [Fact]
    public async Task GetAsync_ShouldPreferRedisAndFallBackToMemory()
    {
        var redis = new Mock<IRedisClient>();
        var services = new ServiceCollection();
        var fromRedis = NewJob(BoltBulkPushJobRunner.StatusCompleted);
        var prefix = BoltBulkPushJobStore.BuildKeyPrefix(BiAppEnvironments.Development, "Parameters");

        redis.Setup(x => x.GetAsync<BoltBulkPushJobDto>(prefix + fromRedis.Id.ToString("N"))).ReturnsAsync(new CacheItem<BoltBulkPushJobDto>(fromRedis));
        redis.Setup(x => x.GetAsync<BoltBulkPushJobDto>(It.Is<string>(k => k != prefix + fromRedis.Id.ToString("N")))).ReturnsAsync(new CacheItem<BoltBulkPushJobDto>());
        redis.Setup(x => x.GetAsync<Guid?>(prefix + "current")).ReturnsAsync(new CacheItem<Guid?>(fromRedis.Id));

        services.AddSingleton(redis.Object);

        var store = CreateStore(services);
        var memoryOnly = NewJob(BoltBulkPushJobRunner.StatusRunning);

        await store.SaveAsync(memoryOnly, current: false);

        Assert.Same(fromRedis, await store.GetAsync(fromRedis.Id));
        Assert.Same(memoryOnly, await store.GetAsync(memoryOnly.Id));
        Assert.Same(fromRedis, await store.GetCurrentAsync());
    }

    [Fact]
    public async Task Store_ShouldKeepWorkingInMemoryWhenRedisThrows()
    {
        var redis = new Mock<IRedisClient>();
        var services = new ServiceCollection();

        redis.Setup(x => x.AddAsync(It.IsAny<string>(), It.IsAny<BoltBulkPushJobDto>(), It.IsAny<TimeSpan?>())).ThrowsAsync(new InvalidOperationException("down"));
        redis.Setup(x => x.GetAsync<BoltBulkPushJobDto>(It.IsAny<string>())).ThrowsAsync(new InvalidOperationException("down"));
        redis.Setup(x => x.GetAsync<Guid?>(It.IsAny<string>())).ThrowsAsync(new InvalidOperationException("down"));

        services.AddSingleton(redis.Object);

        var store = CreateStore(services);
        var job = NewJob(BoltBulkPushJobRunner.StatusRunning);

        await store.SaveAsync(job, current: true);

        Assert.Same(job, await store.GetAsync(job.Id));
        Assert.Same(job, await store.GetCurrentAsync());
    }

    internal static BoltBulkPushJobStore CreateStore(IServiceCollection services)
    {
        return new BoltBulkPushJobStore(
            services.BuildServiceProvider(),
            Options.Create(new BiAppOptions { Environment = BiAppEnvironments.Development, Domain = "Parameters" }),
            NullLogger<BoltBulkPushJobStore>.Instance);
    }

    private static BoltBulkPushJobDto NewJob(string status) => new()
    {
        Id = Guid.NewGuid(),
        Status = status,
        StartedAt = DateTime.UtcNow
    };
}