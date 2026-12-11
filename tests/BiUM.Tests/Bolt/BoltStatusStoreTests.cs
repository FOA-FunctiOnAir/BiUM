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

public sealed class BoltStatusStoreTests
{
    [Theory]
    [InlineData(null, "")]
    [InlineData("   ", "")]
    [InlineData("Parameters", "parameters")]
    [InlineData("Energy.Tracking", "energytracking")]
    [InlineData("/api/energy-tracking/", "energytracking")]
    [InlineData("API/Human.Resources-Absence", "humanresourcesabsence")]
    public void Normalize_ShouldStripApiPrefixAndNonAlphanumericCharacters(string? value, string expected)
    {
        Assert.Equal(expected, BoltServiceKey.Normalize(value));
    }

    [Fact]
    public void ServiceKey_ShouldBeNormalizedDomain()
    {
        var store = CreateStore(null, "Energy.Tracking");

        Assert.Equal("energytracking", store.ServiceKey);
    }

    [Fact]
    public async Task SaveAndGet_ShouldUseMemoryWithoutRedis()
    {
        var store = CreateStore(null, "Parameters");
        var push = NewPush("Running");
        var compare = new BoltCompareJobDto { Id = Guid.NewGuid(), Status = BoltJobStatuses.Completed };
        var equalize = new BoltEqualizeRunDto { Id = Guid.NewGuid(), Trigger = BoltEqualizeTriggers.Manual, Status = BoltJobStatuses.Running };

        await store.SavePushAsync(push);
        await store.SaveCompareAsync(compare);
        await store.SaveEqualizeAsync(equalize);

        Assert.Same(compare, await store.GetCompareAsync());
        Assert.Same(equalize, await store.GetEqualizeAsync());

        var status = await store.GetStatusAsync("/api/parameters");

        Assert.Equal("parameters", status.ServiceKey);
        Assert.Same(push, status.Push);
        Assert.Same(compare, status.Compare);
        Assert.Same(equalize, status.Equalize);
    }

    [Fact]
    public async Task GetStatusAsync_ShouldReturnEmptyStatusForUnknownService()
    {
        var store = CreateStore(null, "Parameters");

        var status = await store.GetStatusAsync("Customers");

        Assert.Equal("customers", status.ServiceKey);
        Assert.Null(status.Push);
        Assert.Null(status.Compare);
        Assert.Null(status.Equalize);
    }

    [Fact]
    public async Task GetStatusesAsync_ShouldDeduplicateAndSkipEmptyKeys()
    {
        var store = CreateStore(null, "Parameters");

        await store.SavePushAsync(NewPush("Completed"));

        var statuses = await store.GetStatusesAsync(["Parameters", "/api/parameters", "", "  ", "Customers"]);

        Assert.Equal(2, statuses.Count);
        Assert.NotNull(statuses["parameters"].Push);
        Assert.Null(statuses["customers"].Push);
    }

    [Fact]
    public async Task GetStatusesAsync_ShouldReturnEmptyWhenNoKeysAreGiven()
    {
        var store = CreateStore(null, "Parameters");

        Assert.Empty(await store.GetStatusesAsync([]));
    }

    [Fact]
    public async Task CompareItems_ShouldRoundTripAndDefaultToEmpty()
    {
        var store = CreateStore(null, "Parameters");

        Assert.Empty(await store.GetCompareItemsAsync("Parameters"));

        var item = new BoltCompareItemDto { Key = "Source:1", Source = "Source", Kind = BoltCompareKinds.New };

        await store.SaveCompareItemsAsync([item]);

        var items = await store.GetCompareItemsAsync("/api/parameters");

        Assert.Single(items);
        Assert.Equal("Source:1", items[0].Key);
    }

    [Fact]
    public async Task SaveAsync_ShouldWriteToRedisWithExpectedKeysAndTimeToLive()
    {
        var redis = new Mock<IRedisClient>();
        var writes = new List<(string Key, TimeSpan? Ttl)>();

        redis.Setup(x => x.AddAsync(It.IsAny<string>(), It.IsAny<BoltBulkPushJobDto>(), It.IsAny<TimeSpan?>()))
            .Callback<string, BoltBulkPushJobDto, TimeSpan?>((key, _, ttl) => writes.Add((key, ttl)))
            .ReturnsAsync(true);
        redis.Setup(x => x.AddAsync(It.IsAny<string>(), It.IsAny<BoltCompareJobDto>(), It.IsAny<TimeSpan?>()))
            .Callback<string, BoltCompareJobDto, TimeSpan?>((key, _, ttl) => writes.Add((key, ttl)))
            .ReturnsAsync(true);

        var store = CreateStore(redis.Object, "Parameters");

        await store.SavePushAsync(NewPush("Running"));
        await store.SaveCompareAsync(new BoltCompareJobDto { Id = Guid.NewGuid(), Status = BoltJobStatuses.Running });

        Assert.Contains(writes, w => w.Key == "bium:bolt-status:parameters:push" && w.Ttl is null);
        Assert.Contains(writes, w => w.Key == "bium:bolt-status:parameters:compare" && w.Ttl == BoltStatusStore.CompareTimeToLive);
    }

    [Fact]
    public async Task GetStatusesAsync_ShouldReadFromRedisWhenAvailable()
    {
        var redis = new Mock<IRedisClient>();
        var push = NewPush("Completed");

        redis.Setup(x => x.GetAllAsync<BoltBulkPushJobDto>(It.IsAny<IEnumerable<string>>()))
            .ReturnsAsync(new Dictionary<string, CacheItem<BoltBulkPushJobDto>>
            {
                ["bium:bolt-status:customers:push"] = new(push),
                ["bium:bolt-status:unknown:push"] = new(NewPush("Running"))
            });
        redis.Setup(x => x.GetAllAsync<BoltCompareJobDto>(It.IsAny<IEnumerable<string>>()))
            .ReturnsAsync(new Dictionary<string, CacheItem<BoltCompareJobDto>>());
        redis.Setup(x => x.GetAllAsync<BoltEqualizeRunDto>(It.IsAny<IEnumerable<string>>()))
            .ReturnsAsync(new Dictionary<string, CacheItem<BoltEqualizeRunDto>>());

        var store = CreateStore(redis.Object, "Parameters");

        var statuses = await store.GetStatusesAsync(["Customers"]);

        Assert.Single(statuses);
        Assert.Same(push, statuses["customers"].Push);
    }

    [Fact]
    public async Task GetAndSave_ShouldFallBackToMemoryWhenRedisFails()
    {
        var redis = new Mock<IRedisClient>();

        redis.Setup(x => x.AddAsync(It.IsAny<string>(), It.IsAny<BoltEqualizeRunDto>(), It.IsAny<TimeSpan?>()))
            .ThrowsAsync(new InvalidOperationException("redis down"));
        redis.Setup(x => x.GetAllAsync<BoltEqualizeRunDto>(It.IsAny<IEnumerable<string>>()))
            .ThrowsAsync(new InvalidOperationException("redis down"));

        var store = CreateStore(redis.Object, "Parameters");
        var run = new BoltEqualizeRunDto { Id = Guid.NewGuid(), Trigger = BoltEqualizeTriggers.Startup, Status = BoltJobStatuses.Completed };

        await store.SaveEqualizeAsync(run);

        Assert.Same(run, await store.GetEqualizeAsync());
    }

    internal static BoltStatusStore CreateStore(IRedisClient? redis, string domain)
    {
        var services = new ServiceCollection();

        if (redis is not null)
        {
            services.AddSingleton(redis);
        }

        return new BoltStatusStore(
            services.BuildServiceProvider(),
            Options.Create(new BiAppOptions { Environment = BiAppEnvironments.Development, Domain = domain }),
            NullLogger<BoltStatusStore>.Instance);
    }

    private static BoltBulkPushJobDto NewPush(string status) => new()
    {
        Id = Guid.NewGuid(),
        Status = status,
        StartedAt = DateTime.UtcNow
    };
}