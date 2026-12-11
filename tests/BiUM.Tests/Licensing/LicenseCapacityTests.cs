using BiUM.Core.Licensing;
using BiUM.Specialized.Services.Licensing;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BiUM.Tests.Licensing;

public sealed class LicenseCapacityTests
{
    private const string SeatCode = "USER_COUNT";
    private const string MeterCode = "ENERGY_METER";

    private static ServiceProvider BuildSeats(Guid tenantId, HolderEntitlements entitlements, RecordingDistributedLock distributedLock)
    {
        var source = new FakeLicenseEntitlementSource();

        source.Entitlements[tenantId] = entitlements;

        return LicenseTestSupport.Build(tenantId, source, distributedLock, services =>
            services.AddLicenseCapacity<LicenseSeatEntity>(SeatCode, e => e.Active));
    }

    private static ServiceProvider BuildMeters(Guid tenantId, Guid customerId, HolderEntitlements entitlements)
    {
        var source = new FakeLicenseEntitlementSource();

        source.Entitlements[customerId] = entitlements;

        return LicenseTestSupport.Build(tenantId, source, new RecordingDistributedLock(), services =>
            services.AddLicenseCapacity<LicenseMeterEntity>(MeterCode, e => e.Active, e => e.CustomerId, CapacityExceededBehavior.MarkPending));
    }

    [Fact]
    public async Task Reject_throws_when_added_rows_exceed_the_limit()
    {
        var tenantId = Guid.NewGuid();
        var distributedLock = new RecordingDistributedLock();

        await using var sp = BuildSeats(tenantId, LicenseTestSupport.Entitlements(tenantId, LicenseStatus.Active, new EntitlementLimit { FeatureCode = SeatCode, Quantity = 2 }), distributedLock);

        using (var scope = sp.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<LicenseTestDbContext>();

            context.Seats.AddRange(new LicenseSeatEntity { Id = Guid.NewGuid() }, new LicenseSeatEntity { Id = Guid.NewGuid() });

            await context.SaveChangesAsync();
        }

        using (var scope = sp.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<LicenseTestDbContext>();

            context.Seats.Add(new LicenseSeatEntity { Id = Guid.NewGuid() });

            var act = () => context.SaveChangesAsync();

            var exception = (await act.Should().ThrowAsync<LicenseException>()).Which;

            exception.Result.MessageCode.Should().Be(LicenseMessageCodes.LimitExceeded);
            exception.Result.FeatureCode.Should().Be(SeatCode);
            exception.Result.Limit.Should().Be(2);
            exception.Result.Used.Should().Be(2);
        }

        distributedLock.Acquired.Should().Contain($"license-capacity:{tenantId}:{SeatCode}");
    }

    [Fact]
    public async Task Reject_counts_reactivated_rows_and_ignores_inactive_ones()
    {
        var tenantId = Guid.NewGuid();

        await using var sp = BuildSeats(tenantId, LicenseTestSupport.Entitlements(tenantId, LicenseStatus.Active, new EntitlementLimit { FeatureCode = SeatCode, Quantity = 1 }), new RecordingDistributedLock());

        var inactiveId = Guid.NewGuid();

        using (var scope = sp.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<LicenseTestDbContext>();

            context.Seats.AddRange(new LicenseSeatEntity { Id = Guid.NewGuid() }, new LicenseSeatEntity { Id = inactiveId, Active = false });

            await context.SaveChangesAsync();
        }

        using (var scope = sp.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<LicenseTestDbContext>();

            var inactive = await context.Seats.SingleAsync(s => s.Id == inactiveId);

            inactive.Active = true;

            var act = () => context.SaveChangesAsync();

            await act.Should().ThrowAsync<LicenseException>();
        }
    }

    [Fact]
    public async Task Reject_allows_swapping_an_active_row_in_the_same_save()
    {
        var tenantId = Guid.NewGuid();

        await using var sp = BuildSeats(tenantId, LicenseTestSupport.Entitlements(tenantId, LicenseStatus.Active, new EntitlementLimit { FeatureCode = SeatCode, Quantity = 1 }), new RecordingDistributedLock());

        var activeId = Guid.NewGuid();

        using (var scope = sp.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<LicenseTestDbContext>();

            context.Seats.Add(new LicenseSeatEntity { Id = activeId });

            await context.SaveChangesAsync();
        }

        using (var scope = sp.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<LicenseTestDbContext>();

            var active = await context.Seats.SingleAsync(s => s.Id == activeId);

            active.Active = false;
            context.Seats.Add(new LicenseSeatEntity { Id = Guid.NewGuid() });

            await context.SaveChangesAsync();

            (await context.Seats.CountAsync(s => s.Active)).Should().Be(1);
        }
    }

    [Fact]
    public async Task Read_only_status_rejects_new_rows()
    {
        var tenantId = Guid.NewGuid();

        await using var sp = BuildSeats(tenantId, LicenseTestSupport.Entitlements(tenantId, LicenseStatus.ReadOnly, new EntitlementLimit { FeatureCode = SeatCode, Quantity = 10 }), new RecordingDistributedLock());

        using var scope = sp.CreateScope();

        var context = scope.ServiceProvider.GetRequiredService<LicenseTestDbContext>();

        context.Seats.Add(new LicenseSeatEntity { Id = Guid.NewGuid() });

        var act = () => context.SaveChangesAsync();

        (await act.Should().ThrowAsync<LicenseException>()).Which.Result.MessageCode.Should().Be(LicenseMessageCodes.ReadOnly);
    }

    [Fact]
    public async Task Missing_limit_rejects_with_feature_required()
    {
        var tenantId = Guid.NewGuid();

        await using var sp = BuildSeats(tenantId, LicenseTestSupport.Entitlements(tenantId, LicenseStatus.None), new RecordingDistributedLock());

        using var scope = sp.CreateScope();

        var context = scope.ServiceProvider.GetRequiredService<LicenseTestDbContext>();

        context.Seats.Add(new LicenseSeatEntity { Id = Guid.NewGuid() });

        var act = () => context.SaveChangesAsync();

        (await act.Should().ThrowAsync<LicenseException>()).Which.Result.MessageCode.Should().Be(LicenseMessageCodes.FeatureRequired);
    }

    [Fact]
    public async Task Suppression_scope_skips_the_check()
    {
        var tenantId = Guid.NewGuid();

        await using var sp = BuildSeats(tenantId, LicenseTestSupport.Entitlements(tenantId, LicenseStatus.None), new RecordingDistributedLock());

        using var scope = sp.CreateScope();

        var context = scope.ServiceProvider.GetRequiredService<LicenseTestDbContext>();

        context.Seats.Add(new LicenseSeatEntity { Id = Guid.NewGuid() });

        using (LicenseCheckSuppressionScope.Begin())
        {
            await context.SaveChangesAsync();
        }

        (await context.Seats.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task MarkPending_saves_rows_over_the_limit_as_pending_and_does_not_count_them()
    {
        var tenantId = Guid.NewGuid();
        var customerId = Guid.NewGuid();

        await using var sp = BuildMeters(tenantId, customerId, LicenseTestSupport.Entitlements(customerId, LicenseStatus.Active, new EntitlementLimit { FeatureCode = MeterCode, Quantity = 2 }));

        using (var scope = sp.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<LicenseTestDbContext>();

            context.Meters.AddRange(
                new LicenseMeterEntity { Id = Guid.NewGuid(), CustomerId = customerId },
                new LicenseMeterEntity { Id = Guid.NewGuid(), CustomerId = customerId },
                new LicenseMeterEntity { Id = Guid.NewGuid(), CustomerId = customerId });

            await context.SaveChangesAsync();
        }

        using (var scope = sp.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<LicenseTestDbContext>();

            (await context.Meters.CountAsync(m => !m.LicensePending)).Should().Be(2);
            (await context.Meters.CountAsync(m => m.LicensePending)).Should().Be(1);

            context.Meters.Add(new LicenseMeterEntity { Id = Guid.NewGuid(), CustomerId = customerId });

            await context.SaveChangesAsync();

            (await context.Meters.CountAsync(m => m.LicensePending)).Should().Be(2);

            var usage = await ((LicenseService)scope.ServiceProvider.GetRequiredService<ILicenseService>()).CountUsageAsync(MeterCode, customerId, CancellationToken.None);

            usage.Should().Be(2);
        }
    }

    [Fact]
    public async Task MarkPending_keeps_a_pending_row_pending_when_reactivated_over_the_limit()
    {
        var tenantId = Guid.NewGuid();
        var customerId = Guid.NewGuid();

        await using var sp = BuildMeters(tenantId, customerId, LicenseTestSupport.Entitlements(customerId, LicenseStatus.Active, new EntitlementLimit { FeatureCode = MeterCode, Quantity = 1 }));

        var pendingId = Guid.NewGuid();

        using (var scope = sp.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<LicenseTestDbContext>();

            context.Meters.AddRange(
                new LicenseMeterEntity { Id = Guid.NewGuid(), CustomerId = customerId },
                new LicenseMeterEntity { Id = pendingId, CustomerId = customerId });

            await context.SaveChangesAsync();
        }

        using (var scope = sp.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<LicenseTestDbContext>();

            var pending = await context.Meters.SingleAsync(m => m.Id == pendingId);

            pending.LicensePending.Should().BeTrue();

            pending.LicensePending = false;

            await context.SaveChangesAsync();

            (await context.Meters.SingleAsync(m => m.Id == pendingId)).LicensePending.Should().BeTrue();
        }
    }

    [Fact]
    public void MarkPending_requires_a_pending_entity()
    {
        var act = () => new LicenseCapacityRegistration<LicenseSeatEntity>(SeatCode, e => e.Active, null, CapacityExceededBehavior.MarkPending);

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Default_holder_requires_a_tenant_entity()
    {
        var act = () => new LicenseCapacityRegistration<LicenseMeterEntity>(MeterCode, e => e.Active, null, CapacityExceededBehavior.Reject);

        act.Should().Throw<ArgumentException>();
    }
}