using BiUM.Contract.Models;
using BiUM.Core.Licensing;
using BiUM.Core.Locking;
using BiUM.Infrastructure.Common.Models;
using BiUM.Specialized.Database;
using BiUM.Specialized.Interceptors;
using BiUM.Specialized.Services.Licensing;
using BiUM.Tests.Helpers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BiUM.Tests.Licensing;

public sealed class LicenseSeatEntity : TenantBaseEntity
{
    public string Name { get; set; } = string.Empty;
}

public sealed class LicenseMeterEntity : BaseEntity, ILicensePendingEntity
{
    public Guid CustomerId { get; set; }
    public bool LicensePending { get; set; }
}

public sealed class LicenseSumSiteEntity : BaseEntity
{
    public Guid CustomerId { get; set; }
}

public sealed class LicenseSumMeterEntity : BaseEntity, ILicensePendingEntity
{
    public Guid SiteId { get; set; }
    public LicenseSumSiteEntity? Site { get; set; }
    public int MeterType { get; set; }
    public decimal? ContractPower { get; set; }
    public decimal? InstalledPower { get; set; }
    public bool LicensePending { get; set; }
}

public sealed class LicenseSumStorageEntity : BaseEntity, ILicensePendingEntity
{
    public Guid MeterId { get; set; }
    public LicenseSumMeterEntity? Meter { get; set; }
    public decimal MaxChargePower { get; set; }
    public decimal MaxDischargePower { get; set; }
    public bool LicensePending { get; set; }
}

public sealed class LicenseTestDbContext : BaseDbContext
{
    public LicenseTestDbContext(IServiceProvider serviceProvider, DbContextOptions<LicenseTestDbContext> options, EntitySaveChangesInterceptor interceptor)
        : base(serviceProvider, options, interceptor)
    {
    }

    public DbSet<LicenseSeatEntity> Seats => Set<LicenseSeatEntity>();
    public DbSet<LicenseMeterEntity> Meters => Set<LicenseMeterEntity>();
    public DbSet<LicenseSumSiteEntity> SumSites => Set<LicenseSumSiteEntity>();
    public DbSet<LicenseSumMeterEntity> SumMeters => Set<LicenseSumMeterEntity>();
    public DbSet<LicenseSumStorageEntity> SumStorages => Set<LicenseSumStorageEntity>();
}

public sealed class FakeLicenseEntitlementSource : ILicenseEntitlementSource
{
    public Dictionary<Guid, HolderEntitlements> Entitlements { get; } = [];

    public int EntitlementCalls { get; private set; }

    public Task<HolderEntitlements?> FetchEntitlementsAsync(Guid holderId, CancellationToken cancellationToken)
    {
        EntitlementCalls++;

        return Task.FromResult<HolderEntitlements?>(Entitlements.TryGetValue(holderId, out var value) ? value : HolderEntitlements.Empty(holderId));
    }

    public Task<IReadOnlyList<LicensePackageContent>?> FetchPackageContentsAsync(CancellationToken cancellationToken)
    {
        return Task.FromResult<IReadOnlyList<LicensePackageContent>?>([]);
    }
}

public sealed class RecordingDistributedLock : IDistributedLock
{
    public List<string> Acquired { get; } = [];

    public Task<IDistributedLockHandle?> TryAcquireAsync(string name, CancellationToken cancellationToken = default)
    {
        return AcquireAsync(name, TimeSpan.Zero, cancellationToken);
    }

    public Task<IDistributedLockHandle?> AcquireAsync(string name, TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        Acquired.Add(name);

        return Task.FromResult<IDistributedLockHandle?>(new Handle(name));
    }

    private sealed class Handle(string key) : IDistributedLockHandle
    {
        public string Key { get; } = key;

        public CancellationToken LockLost => CancellationToken.None;

        public ValueTask DisposeAsync()
        {
            return ValueTask.CompletedTask;
        }
    }
}

public static class LicenseTestSupport
{
    public static HolderEntitlements Entitlements(Guid holderId, LicenseStatus status, params EntitlementLimit[] limits)
    {
        return new HolderEntitlements
        {
            HolderId = holderId,
            Status = status,
            Limits = limits
        };
    }

    public static ServiceProvider Build(
        Guid tenantId,
        FakeLicenseEntitlementSource source,
        RecordingDistributedLock distributedLock,
        Action<IServiceCollection> registerCapacity)
    {
        var correlation = new TestCorrelationContextProvider
        {
            Context = new CorrelationContext
            {
                CorrelationId = Guid.NewGuid(),
                TenantId = tenantId,
                ApplicationId = Guid.NewGuid(),
                LanguageId = CorrelationContext.DefaultLanguageId
            }
        };

        var databaseName = Guid.NewGuid().ToString("N");

        return BiUMServiceFactory.BuildInMemory(correlation, Guid.NewGuid().ToString("N"), services =>
        {
            services.AddLogging();
            services.AddScoped(sp => new LicenseTestDbContext(
                sp,
                new DbContextOptionsBuilder<LicenseTestDbContext>().UseInMemoryDatabase(databaseName).Options,
                sp.GetRequiredService<EntitySaveChangesInterceptor>()));
            services.AddScoped<IDbContext>(sp => sp.GetRequiredService<LicenseTestDbContext>());
            services.AddBiUMLicensing();
            services.AddSingleton<ILicenseEntitlementSource>(source);
            services.AddSingleton<IDistributedLock>(distributedLock);
            registerCapacity(services);
        });
    }
}