using BiUM.Bolt.Services;
using BiUM.Core.Caching.Redis;
using BiUM.Core.Common.Configs;
using BiUM.Core.Constants;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace BiUM.Tests.Bolt;

public sealed class BoltCacheCleanerTests
{
    [Fact]
    public async Task ClearAsync_ShouldDeleteDomainKeysExceptKeepPatterns()
    {
        var redis = new Mock<IRedisClient>();
        var admin = redis.As<IRedisKeyAdmin>();
        IReadOnlyList<string>? deletedKeys = null;

        admin.Setup(x => x.ScanKeysAsync("biapp:authentication:*", It.IsAny<int>()))
            .ReturnsAsync(["biapp:authentication:me:1", "biapp:authentication:revoked-login:1", "biapp:authentication:me:2"]);
        admin.Setup(x => x.DeleteKeysAsync(It.IsAny<IReadOnlyList<string>>()))
            .Callback<IReadOnlyList<string>>(keys => deletedKeys = keys)
            .ReturnsAsync(2);

        var cleaner = CreateCleaner(redis.Object, "Authentication", "biapp:authentication:revoked-login:*");

        var deleted = await cleaner.ClearAsync();

        deleted.Should().Be(2);
        deletedKeys.Should().BeEquivalentTo("biapp:authentication:me:1", "biapp:authentication:me:2");
    }

    [Fact]
    public async Task ClearAsync_ShouldUseDotlessLowercasePrefix()
    {
        var redis = new Mock<IRedisClient>();
        var admin = redis.As<IRedisKeyAdmin>();

        admin.Setup(x => x.ScanKeysAsync(It.IsAny<string>(), It.IsAny<int>())).ReturnsAsync([]);

        var cleaner = CreateCleaner(redis.Object, "Energy.Tracking");

        (await cleaner.ClearAsync()).Should().Be(0);

        admin.Verify(x => x.ScanKeysAsync("biapp:energytracking:*", It.IsAny<int>()), Times.Once);
        admin.Verify(x => x.DeleteKeysAsync(It.IsAny<IReadOnlyList<string>>()), Times.Never);
    }

    [Fact]
    public async Task ClearAsync_ShouldDoNothingWithoutRedis()
    {
        var cleaner = CreateCleaner(null, "Configuration");

        (await cleaner.ClearAsync()).Should().Be(0);
    }

    [Fact]
    public async Task ClearAsync_ShouldKeepRedisAdminProtectedKeys()
    {
        var redis = new Mock<IRedisClient>();
        var admin = redis.As<IRedisKeyAdmin>();
        IReadOnlyList<string>? deletedKeys = null;

        admin.Setup(x => x.ScanKeysAsync("biapp:aiassistant:*", It.IsAny<int>()))
            .ReturnsAsync(["biapp:aiassistant:run:1", "biapp:aiassistant:conversation:1", "biapp:aiassistant:knowledge-indexer-lock", "biapp:aiassistant:translation-memory:tr:1"]);
        admin.Setup(x => x.DeleteKeysAsync(It.IsAny<IReadOnlyList<string>>()))
            .Callback<IReadOnlyList<string>>(keys => deletedKeys = keys)
            .ReturnsAsync(1);

        var services = new ServiceCollection();

        services.AddOptions();
        services.AddSingleton(redis.Object);

        var cleaner = new BoltCacheCleaner(
            services.BuildServiceProvider(),
            Options.Create(new BiAppOptions { Environment = BiAppEnvironments.Production, Domain = "AiAssistant" }),
            Options.Create(new BoltCacheOptions()),
            NullLogger<BoltCacheCleaner>.Instance);

        (await cleaner.ClearAsync()).Should().Be(1);

        deletedKeys.Should().BeEquivalentTo("biapp:aiassistant:translation-memory:tr:1");
    }

    private static BoltCacheCleaner CreateCleaner(IRedisClient? redis, string domain, params string[] keepPatterns)
    {
        var services = new ServiceCollection();

        if (redis is not null)
        {
            services.AddSingleton(redis);
        }

        var cacheOptions = new BoltCacheOptions();
        cacheOptions.KeepPatterns.AddRange(keepPatterns);

        return new BoltCacheCleaner(
            services.BuildServiceProvider(),
            Options.Create(new BiAppOptions { Environment = BiAppEnvironments.Production, Domain = domain }),
            Options.Create(cacheOptions),
            NullLogger<BoltCacheCleaner>.Instance);
    }
}