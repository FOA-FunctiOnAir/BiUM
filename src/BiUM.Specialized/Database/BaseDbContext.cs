using BiUM.Core.Authorization;
using BiUM.Core.Common.Configs;
using BiUM.Core.Compensation;
using BiUM.Core.Constants;
using BiUM.Infrastructure.Common.Models;
using BiUM.Infrastructure.Persistence.Extensions;
using BiUM.Infrastructure.Persistence.ValueConverters;
using BiUM.Specialized.Interceptors;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System;
using System.Collections.Concurrent;
using System.Linq.Expressions;
using System.Reflection;
using System.Threading.Tasks;

namespace BiUM.Specialized.Database;

public class BaseDbContext : DbContext, IDbContext
{
    private bool _hardDeleteEnabled;
    private Guid? _dynamicApiTenantFilterId;
    private bool _dynamicApiWriteBlocked;

    private static readonly PropertyInfo _dynamicApiTenantFilterIdProperty =
        typeof(BaseDbContext).GetProperty(nameof(DynamicApiTenantFilterId), BindingFlags.Instance | BindingFlags.NonPublic)!;

    private static readonly PropertyInfo _dynamicApiTenantFilterActiveProperty =
        typeof(BaseDbContext).GetProperty(nameof(DynamicApiTenantFilterActive), BindingFlags.Instance | BindingFlags.NonPublic)!;

    private static readonly MethodInfo _efConstantMethod =
        typeof(EF).GetMethod(nameof(EF.Constant))!.MakeGenericMethod(typeof(bool));

    private readonly EntitySaveChangesInterceptor? _entitySaveChangesInterceptor;
    private readonly SaveChangesInterceptor? _boltSaveChangesInterceptor;
    private readonly LazyTransactionBeginInterceptor _lazyTransactionBeginInterceptor = new();
    private readonly ICorrelationContextAccessor? _correlationContextAccessor;
    private readonly ILogger<BaseDbContext>? _logger;
    protected BiAppOptions BiAppOptions { get; }

    private static readonly MethodInfo _applyCompensationMethodDef =
        typeof(BaseDbContext).GetMethod(nameof(ApplyCompensationFilter), BindingFlags.Instance | BindingFlags.NonPublic)!;

    private static readonly MethodInfo _applyReadableMethodDef =
        typeof(BaseDbContext).GetMethod(nameof(ApplyReadableCompensationFilter), BindingFlags.Instance | BindingFlags.NonPublic)!;

    private static readonly ConcurrentDictionary<Type, Action<BaseDbContext, ModelBuilder>> _compensationFilterDelegates = new();
    private static readonly ConcurrentDictionary<Type, Action<BaseDbContext, ModelBuilder>> _readableFilterDelegates = new();

    public BaseDbContext(
        IServiceProvider serviceProvider,
        DbContextOptions options,
        EntitySaveChangesInterceptor entitySaveChangesInterceptor
    ) : base(options)
    {
        _entitySaveChangesInterceptor = entitySaveChangesInterceptor;
        _correlationContextAccessor = serviceProvider.GetService<ICorrelationContextAccessor>();
        _logger = serviceProvider.GetService<ILogger<BaseDbContext>>();
        _lazyTransactionBeginInterceptor.CaptureStackTrace = _logger?.IsEnabled(LogLevel.Debug) == true;

        BiAppOptions = serviceProvider.GetRequiredService<IOptions<BiAppOptions>>().Value;
    }

    public BaseDbContext(
        IServiceProvider serviceProvider,
        DbContextOptions options,
        SaveChangesInterceptor boltSaveChangesInterceptor
    ) : base(options)
    {
        _boltSaveChangesInterceptor = boltSaveChangesInterceptor;
        _correlationContextAccessor = serviceProvider.GetService<ICorrelationContextAccessor>();
        _logger = serviceProvider.GetService<ILogger<BaseDbContext>>();
        _lazyTransactionBeginInterceptor.CaptureStackTrace = _logger?.IsEnabled(LogLevel.Debug) == true;

        BiAppOptions = serviceProvider.GetRequiredService<IOptions<BiAppOptions>>().Value;
    }

    public DbSet<DomainCompensationSnapshot> DomainCompensationSnapshots => Set<DomainCompensationSnapshot>();
    public DbSet<DomainPendingEvent> DomainPendingEvents => Set<DomainPendingEvent>();
    public DbSet<DomainCrud> DomainCruds => Set<DomainCrud>();
    public DbSet<DomainCrudColumn> DomainCrudColumns => Set<DomainCrudColumn>();
    public DbSet<DomainCrudPartialUpdate> DomainCrudPartialUpdates => Set<DomainCrudPartialUpdate>();
    public DbSet<DomainCrudPartialUpdateColumn> DomainCrudPartialUpdateColumns => Set<DomainCrudPartialUpdateColumn>();
    public DbSet<DomainCrudTranslation> DomainCrudTranslations => Set<DomainCrudTranslation>();
    public DbSet<DomainCrudVersion> DomainCrudVersions => Set<DomainCrudVersion>();
    public DbSet<DomainCrudVersionColumn> DomainCrudVersionColumns => Set<DomainCrudVersionColumn>();
    public DbSet<DomainCrudVersionPartialUpdate> DomainCrudVersionPartialUpdates => Set<DomainCrudVersionPartialUpdate>();
    public DbSet<DomainCrudVersionPartialUpdateColumn> DomainCrudVersionPartialUpdateColumns => Set<DomainCrudVersionPartialUpdateColumn>();
    public DbSet<DomainDynamicApi> DomainDynamicApis => Set<DomainDynamicApi>();
    public DbSet<DomainDynamicApiParameter> DomainDynamicApiParameters => Set<DomainDynamicApiParameter>();
    public DbSet<DomainDynamicApiTable> DomainDynamicApiTables => Set<DomainDynamicApiTable>();
    public DbSet<DomainDynamicApiTranslation> DomainDynamicApiTranslations => Set<DomainDynamicApiTranslation>();
    public DbSet<DomainDynamicApiVersion> DomainDynamicApiVersions => Set<DomainDynamicApiVersion>();
    public DbSet<DomainDynamicApiVersionParameter> DomainDynamicApiVersionParameters => Set<DomainDynamicApiVersionParameter>();
    public DbSet<DomainDynamicExportRequest> DomainDynamicExportRequests => Set<DomainDynamicExportRequest>();
    public DbSet<DomainDynamicExportFile> DomainDynamicExportFiles => Set<DomainDynamicExportFile>();
    public DbSet<DomainTranslation> DomainTranslations => Set<DomainTranslation>();
    public DbSet<DomainTranslationDetail> DomainTranslationDetails => Set<DomainTranslationDetail>();

    public bool HardDeleteEnabled => _hardDeleteEnabled;

    internal Guid? DynamicApiTenantFilterId => _dynamicApiTenantFilterId;

    internal bool DynamicApiTenantFilterActive => _dynamicApiTenantFilterId.HasValue;

    internal bool DynamicApiWriteBlocked => _dynamicApiWriteBlocked;

    internal IDisposable BeginDynamicApiScope(Guid? tenantFilterId, bool writeBlocked)
    {
        var previousTenantFilterId = _dynamicApiTenantFilterId;
        var previousWriteBlocked = _dynamicApiWriteBlocked;

        _dynamicApiTenantFilterId = tenantFilterId;
        _dynamicApiWriteBlocked = writeBlocked;

        return new DynamicApiScope(this, previousTenantFilterId, previousWriteBlocked);
    }

    protected void EnableHardDelete()
    {
        _hardDeleteEnabled = true;
    }

    protected void DisableHardDelete()
    {
        _hardDeleteEnabled = false;
    }

    private Guid? GetCurrentCompensationSessionId()
        => _correlationContextAccessor?.CorrelationContext?.CompensationSessionId;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<DomainCompensationSnapshot>().HasIndex(c => c.CompensationSessionId);
        modelBuilder.Entity<DomainCompensationSnapshot>().HasIndex(c => new { c.EntityId, c.CompensationSessionId });
        modelBuilder.Entity<DomainPendingEvent>().HasIndex(e => new { e.CompensationSessionId, e.Dispatched });
        modelBuilder.Entity<DomainCrud>().HasIndex(c => c.Deleted);
        modelBuilder.Entity<DomainCrudColumn>().HasIndex(c => c.Deleted);
        modelBuilder.Entity<DomainCrudPartialUpdate>().HasIndex(c => new { c.CrudId, c.Code }).IsUnique();
        modelBuilder.Entity<DomainCrudVersionPartialUpdate>().HasIndex(c => new { c.CrudVersionId, c.Code }).IsUnique();
        modelBuilder.Entity<DomainCrudVersion>().HasIndex(c => c.Deleted);
        modelBuilder.Entity<DomainCrudVersionColumn>().HasIndex(c => c.Deleted);
        modelBuilder.Entity<DomainDynamicApi>().HasIndex(c => c.Deleted);
        modelBuilder.Entity<DomainDynamicApi>().HasIndex(c => c.Code).IsUnique().HasFilter(GetNotDeletedIndexFilter());
        modelBuilder.Entity<DomainDynamicApiParameter>().HasIndex(c => c.Deleted);
        modelBuilder.Entity<DomainDynamicApiTable>().HasIndex(c => c.Deleted);
        modelBuilder.Entity<DomainDynamicApiTable>().HasIndex(c => new { c.Schema, c.TableName });
        modelBuilder.Entity<DomainDynamicApiTable>().HasIndex(c => new { c.DynamicApiId, c.Schema, c.TableName }).IsUnique();
        modelBuilder.Entity<DomainDynamicApiVersion>().HasIndex(c => c.Deleted);
        modelBuilder.Entity<DomainDynamicApiVersion>().HasIndex(c => new { c.Code, c.Version }).IsDescending(false, true);
        modelBuilder.Entity<DomainDynamicApiVersion>().HasIndex(c => new { c.DynamicApiId, c.Version });
        modelBuilder.Entity<DomainDynamicApiVersionParameter>().HasIndex(c => c.Deleted);
        modelBuilder.Entity<DomainDynamicExportRequest>().HasIndex(c => c.Deleted);
        modelBuilder.Entity<DomainDynamicExportRequest>().HasIndex(c => new { c.TenantId, c.CreatedBy });
        modelBuilder.Entity<DomainDynamicExportFile>().HasIndex(c => c.Deleted);
        modelBuilder.Entity<DomainDynamicExportFile>().HasIndex(c => c.ExportRequestId).IsUnique();
        modelBuilder.Entity<DomainTranslation>().HasIndex(c => c.Deleted);
        modelBuilder.Entity<DomainTranslationDetail>().HasIndex(c => c.Deleted);

        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            if (!typeof(IBaseEntity).IsAssignableFrom(entityType.ClrType))
            {
                continue;
            }

            var parameter = Expression.Parameter(entityType.ClrType, "e");
            var deletedProp = Expression.Property(parameter, nameof(BaseEntity.Deleted));
            modelBuilder.Entity(entityType.ClrType).HasIndex(deletedProp.Member.Name);

            if (typeof(ICompensation).IsAssignableFrom(entityType.ClrType))
            {
                var del = _compensationFilterDelegates.GetOrAdd(entityType.ClrType, static (t, m) =>
                {
                    var selfParam = Expression.Parameter(typeof(BaseDbContext), "self");
                    var mbParam = Expression.Parameter(typeof(ModelBuilder), "mb");
                    var call = Expression.Call(selfParam, m.MakeGenericMethod(t), mbParam);

                    return Expression.Lambda<Action<BaseDbContext, ModelBuilder>>(call, selfParam, mbParam).Compile();
                }, _applyCompensationMethodDef);
                del(this, modelBuilder);
            }
            else if (typeof(IReadableCompensation).IsAssignableFrom(entityType.ClrType))
            {
                var del = _readableFilterDelegates.GetOrAdd(entityType.ClrType, static (t, m) =>
                {
                    var selfParam = Expression.Parameter(typeof(BaseDbContext), "self");
                    var mbParam = Expression.Parameter(typeof(ModelBuilder), "mb");
                    var call = Expression.Call(selfParam, m.MakeGenericMethod(t), mbParam);

                    return Expression.Lambda<Action<BaseDbContext, ModelBuilder>>(call, selfParam, mbParam).Compile();
                }, _applyReadableMethodDef);
                del(this, modelBuilder);
            }
            else
            {
                var filter = Expression.Lambda(Expression.Equal(deletedProp, Expression.Constant(false)), parameter);
                modelBuilder.Entity(entityType.ClrType).HasQueryFilter(WithDynamicApiTenantFilter(entityType.ClrType, filter));
            }
        }

        if (!string.IsNullOrEmpty(BiAppOptions?.EncryptionKey))
        {
            modelBuilder.ApplyEncryptedDataConversion(BiAppOptions.EncryptionKey);
        }
        else
        {
            LogMissingEncryptionKey(modelBuilder);
        }

        base.OnModelCreating(modelBuilder);
    }

    private LambdaExpression WithDynamicApiTenantFilter(Type clrType, LambdaExpression filter)
    {
        if (!typeof(ITenantBaseEntity).IsAssignableFrom(clrType))
        {
            return filter;
        }

        var parameter = filter.Parameters[0];
        var tenantId = Expression.Property(parameter, nameof(ITenantBaseEntity.TenantId));
        var context = Expression.Constant(this, typeof(BaseDbContext));
        var scopeTenantId = Expression.Property(context, _dynamicApiTenantFilterIdProperty);
        var scopeInactive = Expression.Not(Expression.Call(_efConstantMethod, Expression.Property(context, _dynamicApiTenantFilterActiveProperty)));
        var ownRow = Expression.Equal(Expression.Convert(tenantId, typeof(Guid?)), scopeTenantId);
        var systemRow = Expression.Equal(tenantId, Expression.Constant(Ids.Customer.System.Id));
        var sharedRow = Expression.Equal(tenantId, Expression.Constant(Guid.Empty));
        var tenantFilter = Expression.OrElse(scopeInactive, Expression.OrElse(ownRow, Expression.OrElse(systemRow, sharedRow)));

        return Expression.Lambda(Expression.AndAlso(filter.Body, tenantFilter), parameter);
    }

    private sealed class DynamicApiScope : IDisposable
    {
        private readonly BaseDbContext _context;
        private readonly Guid? _previousTenantFilterId;
        private readonly bool _previousWriteBlocked;
        private bool _disposed;

        public DynamicApiScope(BaseDbContext context, Guid? previousTenantFilterId, bool previousWriteBlocked)
        {
            _context = context;
            _previousTenantFilterId = previousTenantFilterId;
            _previousWriteBlocked = previousWriteBlocked;
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _context._dynamicApiTenantFilterId = _previousTenantFilterId;
            _context._dynamicApiWriteBlocked = _previousWriteBlocked;
        }
    }

    private string? GetNotDeletedIndexFilter()
    {
        var providerName = Database.ProviderName ?? string.Empty;

        if (providerName.Contains("Npgsql", StringComparison.OrdinalIgnoreCase))
        {
            return "NOT \"DELETED\"";
        }

        if (providerName.Contains("SqlServer", StringComparison.OrdinalIgnoreCase))
        {
            return "[DELETED] = 0";
        }

        if (providerName.Contains("Sqlite", StringComparison.OrdinalIgnoreCase))
        {
            return "\"DELETED\" = 0";
        }

        return null;
    }

    private void LogMissingEncryptionKey(ModelBuilder modelBuilder)
    {
        var propertyNames = modelBuilder.GetEncryptedDataPropertyNames();

        if (propertyNames.Count == 0)
        {
            return;
        }

        _logger?.LogError(
            "{DbContext} has encrypted properties but '{EncryptionKeySetting}' is empty, values are stored as plain text: {EncryptedProperties}",
            GetType().Name,
            $"{BiAppOptions.Name}:{nameof(BiAppOptions.EncryptionKey)}",
            string.Join(", ", propertyNames));
    }

    // ICompensation: sadece commit edilmiş veya kendi session'ına ait pending kayıtlar görünür.
    private void ApplyCompensationFilter<TEntity>(ModelBuilder modelBuilder)
        where TEntity : class, IBaseEntity, ICompensation
    {
        Expression<Func<TEntity, bool>> filter = e =>
            !e.Deleted &&
            (e.CStatus == null ||
             e.CStatus == CompensationStatusCodes.Committed ||
             e.CompensationSessionId == GetCurrentCompensationSessionId());

        modelBuilder.Entity(typeof(TEntity)).HasQueryFilter(WithDynamicApiTenantFilter(typeof(TEntity), filter));
    }

    // IReadableCompensation: commit edilmiş + UR/DR (herkese açık pending) + kendi session'ının pending kayıtları görünür.
    private void ApplyReadableCompensationFilter<TEntity>(ModelBuilder modelBuilder)
        where TEntity : class, IBaseEntity, IReadableCompensation
    {
        Expression<Func<TEntity, bool>> filter = e =>
            !e.Deleted &&
            (e.CStatus == null ||
             e.CStatus == CompensationStatusCodes.Committed ||
             e.CStatus == CompensationStatusCodes.UpdateReadable ||
             e.CStatus == CompensationStatusCodes.DeleteReadable ||
             e.CompensationSessionId == GetCurrentCompensationSessionId());

        modelBuilder.Entity(typeof(TEntity)).HasQueryFilter(WithDynamicApiTenantFilter(typeof(TEntity), filter));
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        base.ConfigureConventions(configurationBuilder);

        if (Database.IsNpgsql())
        {
            return;
        }

        configurationBuilder.Properties<DateTime>().HaveConversion<UtcDateTimeValueConverter>();
        configurationBuilder.Properties<DateTime?>().HaveConversion<UtcDateTimeValueConverter>();
    }

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        if (_entitySaveChangesInterceptor is not null)
        {
            optionsBuilder.AddInterceptors(_entitySaveChangesInterceptor);
        }

        if (_boltSaveChangesInterceptor is not null)
        {
            optionsBuilder.AddInterceptors(_boltSaveChangesInterceptor);
        }
        else
        {
            optionsBuilder.AddInterceptors(_lazyTransactionBeginInterceptor);
        }

        base.OnConfiguring(optionsBuilder);
    }

    public override void Dispose()
    {
        WarnIfTransactionLeaked();

        base.Dispose();
    }

    public override async ValueTask DisposeAsync()
    {
        WarnIfTransactionLeaked();

        await base.DisposeAsync();
    }

    private void WarnIfTransactionLeaked()
    {
        IDbContextTransaction? transaction;

        try
        {
            transaction = Database.CurrentTransaction;
        }
        catch (ObjectDisposedException)
        {
            return;
        }

        if (transaction is null)
        {
            return;
        }

        _logger?.LogError(
            "DbContext of type {DbContextType} was disposed with an open, uncommitted transaction. This indicates a missing commit/rollback wrapper on the code path that triggered this SaveChanges. Transaction was begun at: {BeginStackTrace}",
            GetType().Name,
            _lazyTransactionBeginInterceptor.LastBeginStackTrace ?? "(enable Debug logging to capture)");
    }
}