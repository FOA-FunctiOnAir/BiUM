using BiUM.Core.Licensing;
using BiUM.Specialized.Services.Licensing;
using FluentAssertions;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BiUM.Tests.Licensing;

public sealed class LicensePerformanceTests
{
    private const string SeatCode = "USER_COUNT";

    [Fact]
    public async Task Unlimited_capacity_does_not_take_the_lock()
    {
        var tenantId = Guid.NewGuid();
        var distributedLock = new RecordingDistributedLock();
        var source = new FakeLicenseEntitlementSource();

        source.Entitlements[tenantId] = LicenseTestSupport.Entitlements(tenantId, LicenseStatus.Active, new EntitlementLimit { FeatureCode = SeatCode, Quantity = -1 });

        await using var sp = LicenseTestSupport.Build(tenantId, source, distributedLock, services =>
            services.AddLicenseCapacity<LicenseSeatEntity>(SeatCode, e => e.Active));

        using var scope = sp.CreateScope();

        var context = scope.ServiceProvider.GetRequiredService<LicenseTestDbContext>();

        context.Seats.AddRange(new LicenseSeatEntity { Id = Guid.NewGuid() }, new LicenseSeatEntity { Id = Guid.NewGuid() });

        await context.SaveChangesAsync();

        distributedLock.Acquired.Should().BeEmpty();
    }

    [Fact]
    public async Task Limited_capacity_still_takes_the_lock()
    {
        var tenantId = Guid.NewGuid();
        var distributedLock = new RecordingDistributedLock();
        var source = new FakeLicenseEntitlementSource();

        source.Entitlements[tenantId] = LicenseTestSupport.Entitlements(tenantId, LicenseStatus.Active, new EntitlementLimit { FeatureCode = SeatCode, Quantity = 5 });

        await using var sp = LicenseTestSupport.Build(tenantId, source, distributedLock, services =>
            services.AddLicenseCapacity<LicenseSeatEntity>(SeatCode, e => e.Active));

        using var scope = sp.CreateScope();

        var context = scope.ServiceProvider.GetRequiredService<LicenseTestDbContext>();

        context.Seats.Add(new LicenseSeatEntity { Id = Guid.NewGuid() });

        await context.SaveChangesAsync();

        distributedLock.Acquired.Should().ContainSingle().Which.Should().Be($"license-capacity:{tenantId}:{SeatCode}");
    }

    [Fact]
    public async Task Missing_entitlements_are_remembered_until_invalidated()
    {
        var source = new NullLicenseEntitlementSource();
        var services = new ServiceCollection();

        services.AddSingleton<ILicenseEntitlementSource>(source);

        await using var provider = services.BuildServiceProvider();

        var store = new LicenseEntitlementStore(
            new MemoryCache(new MemoryCacheOptions()),
            provider.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<LicenseEntitlementStore>.Instance);

        var holderId = Guid.NewGuid();

        (await store.GetEntitlementsAsync(holderId)).Should().BeNull();
        (await store.GetEntitlementsAsync(holderId)).Should().BeNull();

        source.Calls.Should().Be(1);

        await store.InvalidateHolderAsync(holderId);

        (await store.GetEntitlementsAsync(holderId)).Should().BeNull();

        source.Calls.Should().Be(2);
        LicenseEntitlementStore.MissingTtl.Should().Be(TimeSpan.FromSeconds(60));
    }

    private sealed class NullLicenseEntitlementSource : ILicenseEntitlementSource
    {
        public int Calls { get; private set; }

        public Task<HolderEntitlements?> FetchEntitlementsAsync(Guid holderId, CancellationToken cancellationToken)
        {
            Calls++;

            return Task.FromResult<HolderEntitlements?>(null);
        }

        public Task<IReadOnlyList<LicensePackageContent>?> FetchPackageContentsAsync(CancellationToken cancellationToken)
        {
            return Task.FromResult<IReadOnlyList<LicensePackageContent>?>(null);
        }
    }
}