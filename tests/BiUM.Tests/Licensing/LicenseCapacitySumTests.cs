using BiUM.Core.Constants;
using BiUM.Core.Licensing;
using BiUM.Specialized.Services.Licensing;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BiUM.Tests.Licensing;

public sealed class LicenseCapacitySumTests
{
    private const string PowerCode = "ENERGY_POWER";
    private const int GridMeter = 1;
    private const int SolarMeter = 2;

    private sealed class Fixture(ServiceProvider provider, RecordingDistributedLock distributedLock, Guid tenantId, Guid customerId) : IAsyncDisposable
    {
        public ServiceProvider Provider { get; } = provider;
        public RecordingDistributedLock Lock { get; } = distributedLock;
        public Guid TenantId { get; } = tenantId;
        public Guid CustomerId { get; } = customerId;

        public ValueTask DisposeAsync()
        {
            return Provider.DisposeAsync();
        }
    }

    private static HolderEntitlements Limit(Guid holderId, long quantity, bool enforced = true, LicenseStatus status = LicenseStatus.Active)
    {
        return new HolderEntitlements
        {
            HolderId = holderId,
            Status = status,
            Limits = [new EntitlementLimit { FeatureCode = PowerCode, Quantity = quantity }],
            Enforced = enforced
        };
    }

    private static Fixture Create(Func<Guid, HolderEntitlements> entitlements, CapacityExceededBehavior onExceeded = CapacityExceededBehavior.Reject, Guid? customerId = null, Guid? tenantId = null, Guid? otherHolderId = null)
    {
        var tenant = tenantId ?? Guid.NewGuid();
        var customer = customerId ?? Guid.NewGuid();
        var source = new FakeLicenseEntitlementSource();
        var distributedLock = new RecordingDistributedLock();

        source.Entitlements[customer] = entitlements(customer);

        if (otherHolderId is { } otherHolder)
        {
            source.Entitlements[otherHolder] = entitlements(otherHolder);
        }

        var provider = LicenseTestSupport.Build(tenant, source, distributedLock, services =>
        {
            services.AddLicenseCapacitySum<LicenseSumMeterEntity>(
                PowerCode,
                m => m.Active,
                m => m.MeterType == GridMeter ? m.ContractPower ?? 0 : m.MeterType == SolarMeter ? m.InstalledPower ?? 0 : 0,
                m => m.Site!.CustomerId,
                onExceeded);
            services.AddLicenseCapacitySum<LicenseSumStorageEntity>(
                PowerCode,
                s => s.Active,
                s => Math.Max(s.MaxChargePower, s.MaxDischargePower),
                s => s.Meter!.Site!.CustomerId,
                onExceeded);
        });

        return new Fixture(provider, distributedLock, tenant, customer);
    }

    private static async Task<(Guid SiteId, Guid MeterId)> SeedAsync(Fixture fixture, decimal contractPower, Guid? customerId = null)
    {
        using var scope = fixture.Provider.CreateScope();

        var context = scope.ServiceProvider.GetRequiredService<LicenseTestDbContext>();

        var site = new LicenseSumSiteEntity { Id = Guid.NewGuid(), CustomerId = customerId ?? fixture.CustomerId };
        var meter = new LicenseSumMeterEntity { Id = Guid.NewGuid(), SiteId = site.Id, MeterType = GridMeter, ContractPower = contractPower };

        context.SumSites.Add(site);
        context.SumMeters.Add(meter);

        await context.SaveChangesAsync();

        return (site.Id, meter.Id);
    }

    [Fact]
    public async Task Values_of_two_entity_types_are_summed_per_holder()
    {
        await using var fixture = Create(c => Limit(c, 100));

        var (_, meterId) = await SeedAsync(fixture, 60);

        using (var scope = fixture.Provider.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<LicenseTestDbContext>();

            context.SumStorages.Add(new LicenseSumStorageEntity { Id = Guid.NewGuid(), MeterId = meterId, MaxChargePower = 30, MaxDischargePower = 40 });

            await context.SaveChangesAsync();
        }

        using (var scope = fixture.Provider.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<LicenseTestDbContext>();

            context.SumStorages.Add(new LicenseSumStorageEntity { Id = Guid.NewGuid(), MeterId = meterId, MaxChargePower = 0.5m, MaxDischargePower = 0.1m });

            var act = () => context.SaveChangesAsync();

            var exception = (await act.Should().ThrowAsync<LicenseException>()).Which;

            exception.Result.MessageCode.Should().Be(LicenseMessageCodes.LimitExceeded);
            exception.Result.Limit.Should().Be(100);
            exception.Result.Used.Should().Be(100);
        }

        fixture.Lock.Acquired.Should().Contain($"license-capacity:{fixture.CustomerId}:{PowerCode}");
    }

    [Fact]
    public async Task Holder_is_resolved_through_unloaded_navigations()
    {
        await using var fixture = Create(c => Limit(c, 50));

        var (siteId, meterId) = await SeedAsync(fixture, 40);

        using (var scope = fixture.Provider.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<LicenseTestDbContext>();

            context.SumMeters.Add(new LicenseSumMeterEntity { Id = Guid.NewGuid(), SiteId = siteId, MeterType = SolarMeter, InstalledPower = 11 });

            var act = () => context.SaveChangesAsync();

            await act.Should().ThrowAsync<LicenseException>();
        }

        using (var scope = fixture.Provider.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<LicenseTestDbContext>();

            context.SumStorages.Add(new LicenseSumStorageEntity { Id = Guid.NewGuid(), MeterId = meterId, MaxChargePower = 11 });

            var act = () => context.SaveChangesAsync();

            await act.Should().ThrowAsync<LicenseException>();
        }

        using (var scope = fixture.Provider.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<LicenseTestDbContext>();

            context.SumStorages.Add(new LicenseSumStorageEntity { Id = Guid.NewGuid(), MeterId = meterId, MaxDischargePower = 10 });

            await context.SaveChangesAsync();

            (await context.SumStorages.CountAsync()).Should().Be(1);
        }
    }

    [Fact]
    public async Task New_site_and_meter_in_the_same_save_are_checked()
    {
        await using var fixture = Create(c => Limit(c, 10));

        using var scope = fixture.Provider.CreateScope();

        var context = scope.ServiceProvider.GetRequiredService<LicenseTestDbContext>();

        var site = new LicenseSumSiteEntity { Id = Guid.NewGuid(), CustomerId = fixture.CustomerId };

        context.SumSites.Add(site);
        context.SumMeters.Add(new LicenseSumMeterEntity { Id = Guid.NewGuid(), SiteId = site.Id, MeterType = GridMeter, ContractPower = 10.5m });

        var act = () => context.SaveChangesAsync();

        await act.Should().ThrowAsync<LicenseException>();
    }

    [Fact]
    public async Task Value_increase_is_checked_and_decrease_is_not_blocked()
    {
        await using var fixture = Create(c => Limit(c, 100));

        var (_, meterId) = await SeedAsync(fixture, 90);

        using (var scope = fixture.Provider.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<LicenseTestDbContext>();

            var meter = await context.SumMeters.SingleAsync(m => m.Id == meterId);

            meter.ContractPower = 101;

            var act = () => context.SaveChangesAsync();

            await act.Should().ThrowAsync<LicenseException>();
        }

        using (var scope = fixture.Provider.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<LicenseTestDbContext>();

            var meter = await context.SumMeters.SingleAsync(m => m.Id == meterId);

            meter.ContractPower = 100;

            await context.SaveChangesAsync();
        }

        using (var scope = fixture.Provider.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<LicenseTestDbContext>();

            using (LicenseCheckSuppressionScope.Begin())
            {
                var meter = await context.SumMeters.SingleAsync(m => m.Id == meterId);

                meter.ContractPower = 150;

                await context.SaveChangesAsync();
            }
        }

        fixture.Lock.Acquired.Clear();

        using (var scope = fixture.Provider.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<LicenseTestDbContext>();

            var meter = await context.SumMeters.SingleAsync(m => m.Id == meterId);

            meter.ContractPower = 120;

            await context.SaveChangesAsync();

            (await context.SumMeters.SingleAsync(m => m.Id == meterId)).ContractPower.Should().Be(120);
        }

        fixture.Lock.Acquired.Should().BeEmpty();
    }

    [Fact]
    public async Task Deleting_and_adding_in_the_same_save_counts_the_net_total()
    {
        await using var fixture = Create(c => Limit(c, 50));

        var (siteId, meterId) = await SeedAsync(fixture, 50);

        using var scope = fixture.Provider.CreateScope();

        var context = scope.ServiceProvider.GetRequiredService<LicenseTestDbContext>();

        context.SumMeters.Remove(await context.SumMeters.SingleAsync(m => m.Id == meterId));
        context.SumMeters.Add(new LicenseSumMeterEntity { Id = Guid.NewGuid(), SiteId = siteId, MeterType = GridMeter, ContractPower = 45 });

        await context.SaveChangesAsync();

        (await context.SumMeters.SingleAsync()).ContractPower.Should().Be(45);
    }

    [Fact]
    public async Task Moving_a_meter_to_another_holder_checks_the_new_holder()
    {
        var otherCustomerId = Guid.NewGuid();

        await using var fixture = Create(c => Limit(c, 100), otherHolderId: otherCustomerId);

        var (_, meterId) = await SeedAsync(fixture, 80);
        var (otherSiteId, _) = await SeedAsync(fixture, 30, otherCustomerId);

        using var scope = fixture.Provider.CreateScope();

        var context = scope.ServiceProvider.GetRequiredService<LicenseTestDbContext>();

        var meter = await context.SumMeters.SingleAsync(m => m.Id == meterId);

        meter.SiteId = otherSiteId;

        var act = () => context.SaveChangesAsync();

        var exception = (await act.Should().ThrowAsync<LicenseException>()).Which;

        exception.Result.MessageCode.Should().Be(LicenseMessageCodes.LimitExceeded);
        exception.Result.Used.Should().Be(30);
    }

    [Fact]
    public async Task MarkPending_marks_the_record_that_causes_the_increase()
    {
        await using var fixture = Create(c => Limit(c, 100), CapacityExceededBehavior.MarkPending);

        var (siteId, meterId) = await SeedAsync(fixture, 70);

        using (var scope = fixture.Provider.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<LicenseTestDbContext>();

            context.SumMeters.Add(new LicenseSumMeterEntity { Id = Guid.NewGuid(), SiteId = siteId, MeterType = GridMeter, ContractPower = 40 });
            context.SumStorages.Add(new LicenseSumStorageEntity { Id = Guid.NewGuid(), MeterId = meterId, MaxChargePower = 20 });

            await context.SaveChangesAsync();
        }

        using (var scope = fixture.Provider.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<LicenseTestDbContext>();

            (await context.SumMeters.SingleAsync(m => m.ContractPower == 40)).LicensePending.Should().BeTrue();
            (await context.SumStorages.SingleAsync()).LicensePending.Should().BeFalse();

            var service = (LicenseService)scope.ServiceProvider.GetRequiredService<ILicenseService>();

            (await service.SumUsageAsync(PowerCode, fixture.CustomerId, CancellationToken.None)).Should().Be(90);
        }
    }

    [Fact]
    public async Task Observe_mode_saves_without_blocking_or_marking()
    {
        await using var fixture = Create(c => Limit(c, 10, enforced: false), CapacityExceededBehavior.MarkPending);

        var (siteId, _) = await SeedAsync(fixture, 50);

        using var scope = fixture.Provider.CreateScope();

        var context = scope.ServiceProvider.GetRequiredService<LicenseTestDbContext>();

        context.SumMeters.Add(new LicenseSumMeterEntity { Id = Guid.NewGuid(), SiteId = siteId, MeterType = GridMeter, ContractPower = 40 });

        await context.SaveChangesAsync();

        (await context.SumMeters.CountAsync(m => !m.LicensePending)).Should().Be(2);
    }

    [Fact]
    public async Task Unlimited_limit_skips_the_lock_and_the_sum()
    {
        await using var fixture = Create(c => Limit(c, -1));

        await SeedAsync(fixture, 100000);

        fixture.Lock.Acquired.Should().BeEmpty();
    }

    [Fact]
    public async Task System_holder_is_exempt()
    {
        await using var fixture = Create(c => LicenseTestSupport.Entitlements(c, LicenseStatus.None));

        await SeedAsync(fixture, 500, Ids.Customer.System.Id);

        fixture.Lock.Acquired.Should().BeEmpty();

        var act = () => SeedAsync(fixture, 500);

        (await act.Should().ThrowAsync<LicenseException>()).Which.Result.MessageCode.Should().Be(LicenseMessageCodes.FeatureRequired);
    }

    [Fact]
    public async Task Read_only_status_rejects_an_increase()
    {
        await using var fixture = Create(c => Limit(c, 100, status: LicenseStatus.ReadOnly));

        var act = () => SeedAsync(fixture, 5);

        (await act.Should().ThrowAsync<LicenseException>()).Which.Result.MessageCode.Should().Be(LicenseMessageCodes.ReadOnly);
    }

    [Fact]
    public async Task CheckCapacityAsync_compares_the_db_total_plus_the_additional_value()
    {
        await using var fixture = Create(c => Limit(c, 100));

        await SeedAsync(fixture, 60.5m);

        using var scope = fixture.Provider.CreateScope();

        var service = scope.ServiceProvider.GetRequiredService<ILicenseService>();

        var allowed = await service.CheckCapacityAsync(fixture.CustomerId, PowerCode, 39.5m, CancellationToken.None);
        var denied = await service.CheckCapacityAsync(fixture.CustomerId, PowerCode, 39.6m, CancellationToken.None);
        var none = await service.CheckCapacityAsync(fixture.CustomerId, PowerCode, 0, CancellationToken.None);
        var exempt = await service.CheckCapacityAsync(Ids.Customer.System.Id, PowerCode, 1000, CancellationToken.None);

        allowed.Allowed.Should().BeTrue();
        denied.Allowed.Should().BeFalse();
        denied.MessageCode.Should().Be(LicenseMessageCodes.LimitExceeded);
        denied.Used.Should().Be(61);
        denied.Limit.Should().Be(100);
        none.Allowed.Should().BeTrue();
        exempt.Allowed.Should().BeTrue();
    }

    [Fact]
    public async Task CheckCapacityAsync_observes_when_enforcement_is_off()
    {
        await using var fixture = Create(c => Limit(c, 10, enforced: false));

        await SeedAsync(fixture, 50);

        using var scope = fixture.Provider.CreateScope();

        var result = await scope.ServiceProvider.GetRequiredService<ILicenseService>().CheckCapacityAsync(fixture.CustomerId, PowerCode, 1, CancellationToken.None);

        result.Allowed.Should().BeTrue();
        result.Observed.Should().BeTrue();
        result.MessageCode.Should().Be(LicenseMessageCodes.LimitExceeded);
    }

    [Fact]
    public async Task GetUsage_returns_the_sum_for_sum_features()
    {
        var holderId = Guid.NewGuid();

        await using var fixture = Create(c => Limit(c, 1000), customerId: holderId, tenantId: holderId);

        var (_, meterId) = await SeedAsync(fixture, 12.25m);

        using (var scope = fixture.Provider.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<LicenseTestDbContext>();

            context.SumStorages.Add(new LicenseSumStorageEntity { Id = Guid.NewGuid(), MeterId = meterId, MaxChargePower = 5, MaxDischargePower = 7.5m });

            await context.SaveChangesAsync();
        }

        using (var scope = fixture.Provider.CreateScope())
        {
            var response = await scope.ServiceProvider.GetRequiredService<ILicenseUsageService>().GetUsageAsync(holderId, CancellationToken.None);

            response.Success.Should().BeTrue();

            var usage = response.Value!.Single(u => u.FeatureCode == PowerCode);

            usage.UsedAmount.Should().Be(19.75m);
            usage.Used.Should().Be(20);
        }
    }

    [Fact]
    public void Count_and_sum_registrations_cannot_share_a_feature_code()
    {
        var services = new ServiceCollection();

        services.AddLicenseCapacity<LicenseMeterEntity>(PowerCode, m => m.Active, m => m.CustomerId);

        var act = () => services.AddLicenseCapacitySum<LicenseSumMeterEntity>(PowerCode, m => m.Active, m => m.ContractPower ?? 0, m => m.Site!.CustomerId);

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Holder_must_be_a_property_path()
    {
        var act = () => new LicenseCapacitySumRegistration<LicenseSumMeterEntity>(PowerCode, m => m.Active, m => m.ContractPower ?? 0, m => Guid.NewGuid(), CapacityExceededBehavior.Reject);

        act.Should().Throw<ArgumentException>();
    }
}