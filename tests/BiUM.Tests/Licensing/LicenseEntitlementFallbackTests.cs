using BiUM.Contract.Models;
using BiUM.Contract.Models.Caching.Redis;
using BiUM.Core.Caching.Redis;
using BiUM.Core.Licensing;
using BiUM.Infrastructure.Common.Services;
using BiUM.Specialized.Services.Licensing;
using BiUM.Tests.Helpers;
using FluentAssertions;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace BiUM.Tests.Licensing;

public sealed class LicenseEntitlementFallbackTests
{
    private const string Code = "ENERGY_METER";

    private static readonly DateTime Now = new(2026, 12, 30, 10, 0, 0, DateTimeKind.Utc);

    public enum SourceMode
    {
        Available,
        Failing,
        Throwing
    }

    private sealed class SwitchableLicenseEntitlementSource : ILicenseEntitlementSource
    {
        public Dictionary<Guid, HolderEntitlements> Entitlements { get; } = [];

        public SourceMode Mode { get; set; } = SourceMode.Available;

        public Task<HolderEntitlements?> FetchEntitlementsAsync(Guid holderId, CancellationToken cancellationToken)
        {
            if (Mode == SourceMode.Throwing)
            {
                throw new HttpRequestException("Subscription is not reachable");
            }

            if (Mode == SourceMode.Failing)
            {
                return Task.FromResult<HolderEntitlements?>(null);
            }

            return Task.FromResult<HolderEntitlements?>(Entitlements.TryGetValue(holderId, out var value) ? value : HolderEntitlements.Empty(holderId));
        }

        public Task<IReadOnlyList<LicensePackageContent>?> FetchPackageContentsAsync(CancellationToken cancellationToken)
        {
            return Task.FromResult<IReadOnlyList<LicensePackageContent>?>([]);
        }
    }

    private sealed record Fixture(LicenseService Service, LicenseEntitlementStore Store, SwitchableLicenseEntitlementSource Source, Mock<IRedisClient> Redis, Guid HolderId);

    private static Fixture Create(Mock<IRedisClient>? redis = null, SwitchableLicenseEntitlementSource? source = null, Guid? holderId = null)
    {
        var holder = holderId ?? Guid.NewGuid();
        var entitlementSource = source ?? new SwitchableLicenseEntitlementSource();

        entitlementSource.Entitlements.TryAdd(holder, LicenseTestSupport.Entitlements(holder, LicenseStatus.Active, new EntitlementLimit { FeatureCode = Code, Quantity = 10 }));

        var services = new ServiceCollection();

        services.AddSingleton<ILicenseEntitlementSource>(entitlementSource);

        var provider = services.BuildServiceProvider();
        var redisClient = redis ?? new Mock<IRedisClient>();

        var store = new LicenseEntitlementStore(
            new MemoryCache(new MemoryCacheOptions()),
            provider.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<LicenseEntitlementStore>.Instance,
            redisClient.Object);

        var accessor = new TestCorrelationContextAccessor
        {
            CorrelationContext = new CorrelationContext
            {
                CorrelationId = Guid.NewGuid(),
                TenantId = holder,
                ApplicationId = Guid.NewGuid(),
                LanguageId = CorrelationContext.DefaultLanguageId
            }
        };

        var dateTime = new Mock<IDateTimeService>();

        dateTime.Setup(d => d.Now).Returns(Now);

        var reporter = new LicenseExceededReporter(provider, dateTime.Object, NullLogger<LicenseExceededReporter>.Instance);
        var service = new LicenseService(store, accessor, dateTime.Object, provider, NullLogger<LicenseService>.Instance, reporter, redisClient.Object);

        return new Fixture(service, store, entitlementSource, redisClient, holder);
    }

    [Fact]
    public async Task Successful_fetch_writes_the_last_known_copy_to_redis()
    {
        var fixture = Create();

        await fixture.Service.GetEntitlementsAsync(fixture.HolderId, CancellationToken.None);

        fixture.Redis.Verify(r => r.AddAsync(LicenseCacheKeys.LastKnown(LicenseCacheKeys.HolderEntitlements(fixture.HolderId)), It.IsAny<HolderEntitlements>(), LicenseCacheKeys.LastKnownTtl), Times.Once);
    }

    [Theory]
    [InlineData(SourceMode.Failing)]
    [InlineData(SourceMode.Throwing)]
    public async Task Outage_after_a_successful_fetch_returns_the_last_known_licence_marked_stale(SourceMode mode)
    {
        var fixture = Create();

        var fresh = await fixture.Service.GetEntitlementsAsync(fixture.HolderId, CancellationToken.None);

        fresh.Stale.Should().BeFalse();

        await fixture.Store.InvalidateHolderAsync(fixture.HolderId);

        fixture.Source.Mode = mode;

        var result = await fixture.Service.GetEntitlementsAsync(fixture.HolderId, CancellationToken.None);

        result.Stale.Should().BeTrue();
        result.Unavailable.Should().BeFalse();
        result.Status.Should().Be(LicenseStatus.Active);
        result.FindLimit(Code, null).Should().Be(10);
    }

    [Fact]
    public async Task Outage_on_a_new_pod_uses_the_last_known_copy_from_redis()
    {
        var holderId = Guid.NewGuid();
        var redis = new Mock<IRedisClient>();
        var lastKnown = LicenseTestSupport.Entitlements(holderId, LicenseStatus.Active, new EntitlementLimit { FeatureCode = Code, Quantity = 7 });

        redis.Setup(r => r.GetAsync<HolderEntitlements>(LicenseCacheKeys.LastKnown(LicenseCacheKeys.HolderEntitlements(holderId))))
            .ReturnsAsync(new CacheItem<HolderEntitlements>(lastKnown));

        var fixture = Create(redis, new SwitchableLicenseEntitlementSource { Mode = SourceMode.Failing }, holderId);

        var result = await fixture.Service.GetEntitlementsAsync(holderId, CancellationToken.None);

        result.Stale.Should().BeTrue();
        result.FindLimit(Code, null).Should().Be(7);
    }

    [Fact]
    public async Task Outage_without_a_last_known_copy_returns_unavailable_in_observe_mode()
    {
        var fixture = Create(source: new SwitchableLicenseEntitlementSource { Mode = SourceMode.Throwing });

        var result = await fixture.Service.GetEntitlementsAsync(fixture.HolderId, CancellationToken.None);

        result.Unavailable.Should().BeTrue();
        result.Enforced.Should().BeFalse();
        result.Stale.Should().BeFalse();
        result.Status.Should().Be(LicenseStatus.None);
    }

    [Fact]
    public async Task Capacity_check_during_an_outage_uses_the_last_known_limit()
    {
        var fixture = Create();

        await fixture.Service.GetEntitlementsAsync(fixture.HolderId, CancellationToken.None);
        await fixture.Store.InvalidateHolderAsync(fixture.HolderId);

        fixture.Source.Mode = SourceMode.Failing;

        var result = await fixture.Service.CheckCapacityAsync(fixture.HolderId, Code, 20m, CancellationToken.None);

        result.Allowed.Should().BeFalse();
    }

    [Fact]
    public async Task Recovery_replaces_the_stale_copy_with_fresh_data()
    {
        var fixture = Create();

        await fixture.Service.GetEntitlementsAsync(fixture.HolderId, CancellationToken.None);
        await fixture.Store.InvalidateHolderAsync(fixture.HolderId);

        fixture.Source.Mode = SourceMode.Failing;

        (await fixture.Service.GetEntitlementsAsync(fixture.HolderId, CancellationToken.None)).Stale.Should().BeTrue();

        await fixture.Store.InvalidateHolderAsync(fixture.HolderId);

        fixture.Source.Mode = SourceMode.Available;
        fixture.Source.Entitlements[fixture.HolderId] = LicenseTestSupport.Entitlements(fixture.HolderId, LicenseStatus.Active, new EntitlementLimit { FeatureCode = Code, Quantity = 25 });

        var result = await fixture.Service.GetEntitlementsAsync(fixture.HolderId, CancellationToken.None);

        result.Stale.Should().BeFalse();
        result.FindLimit(Code, null).Should().Be(25);
    }
}