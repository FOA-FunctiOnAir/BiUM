using BiUM.Contract.Models;
using BiUM.Core.Authorization;
using BiUM.Core.Compensation;
using BiUM.Core.Extensions;
using BiUM.Core.MessageBroker;
using BiUM.Core.MessageBroker.RabbitMQ;
using BiUM.Infrastructure.Common.Models;
using BiUM.Specialized.Database;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Specialized.Services.Compensation;

public sealed class CompensationService : ICompensationService
{
    private const string DbTypePostgresql = "PostgreSQL";

    private readonly BaseDbContext _dbContext;
    private readonly IConfiguration _configuration;
    private readonly ICorrelationContextAccessor _correlationContextAccessor;
    private readonly IRabbitMQClient? _rabbitMQClient;
    private readonly IRabbitMQSerializer? _serializer;
    private readonly ILogger<CompensationService>? _logger;
    private readonly IEnumerable<ICompensationCommitHookDispatcher> _hookDispatchers;

    public CompensationService(
        IDbContext dbContext,
        IConfiguration configuration,
        ICorrelationContextAccessor correlationContextAccessor,
        IRabbitMQClient? rabbitMQClient = null,
        IRabbitMQSerializer? serializer = null,
        ILogger<CompensationService>? logger = null,
        IEnumerable<ICompensationCommitHookDispatcher>? hookDispatchers = null)
    {
        _dbContext = dbContext as BaseDbContext
            ?? throw new ArgumentException("IDbContext must be BaseDbContext for compensation.", nameof(dbContext));
        _configuration = configuration;
        _correlationContextAccessor = correlationContextAccessor;
        _rabbitMQClient = rabbitMQClient;
        _serializer = serializer;
        _logger = logger;
        _hookDispatchers = hookDispatchers ?? [];
    }

    // CommitSessionAsync/RollbackSessionAsync'in kendi SaveChangesAsync çağrısı, EntitySaveChangesInterceptor'ı
    // tekrar tetikler; CorrelationContext.CompensationSessionId hala doluyken bu, az önce Committed/RolledBack
    // olarak işaretlediğimiz entity'leri yeni bir Pending snapshot olarak tekrar track eder. Save sırasında
    // session id'yi geçici olarak temizleyip Apply()'ı no-op finalize yoluna düşürüyoruz.
    private async Task SaveChangesWithoutReprocessingAsync(CancellationToken cancellationToken)
    {
        var originalContext = _correlationContextAccessor.CorrelationContext;

        if (originalContext is not null)
        {
            _correlationContextAccessor.CorrelationContext = originalContext.WithCompensationSessionId(Guid.Empty);
        }

        try
        {
            _ = await _dbContext.SaveChangesAsync(cancellationToken);
        }
        finally
        {
            if (originalContext is not null)
            {
                _correlationContextAccessor.CorrelationContext = originalContext;
            }
        }
    }

    public async Task CommitSessionAsync(Guid compensationSessionId, CancellationToken cancellationToken)
    {
        await RunInTransactionAsync(async () =>
        {
            var pending = await _dbContext.DomainCompensationSnapshots
                .AsNoTracking()
                .Where(s => s.CompensationSessionId == compensationSessionId && s.State == (int)CompensationSnapshotRowState.Pending)
                .OrderBy(s => s.Version)
                .ToListAsync(cancellationToken);

            var claimed = await ClaimSnapshotsAsync(pending, CompensationSnapshotRowState.Committed, cancellationToken);

            if (claimed.Count == 0)
            {
                return;
            }

            await PrefetchEntitiesAsync(claimed, cancellationToken);

            var hookEntries = new List<(object Entity, CompensationSnapshotOperationType OperationType)>();

            foreach (var snap in claimed)
            {
                if (!string.IsNullOrEmpty(snap.EntityClrTypeName))
                {
                    var clr = ResolveEntityType(snap.EntityClrTypeName);

                    if (clr is null)
                    {
                        continue;
                    }

                    var entity = await _dbContext.FindAsync(clr, [snap.EntityId], cancellationToken);

                    if (entity is null)
                    {
                        continue;
                    }

                    hookEntries.Add((entity, (CompensationSnapshotOperationType)snap.OperationType));

                    if (entity is ICompensatableEntity c)
                    {
                        c.CStatus = CompensationStatusCodes.Committed;
                        c.CompensationSessionId = null;
                    }
                }
                else if (snap.ApplicationId.HasValue && !string.IsNullOrEmpty(snap.SnapshotTableName))
                {
                    await CommitCrudRowAsync(snap, cancellationToken);
                }
            }

            await DispatchHooksAsync(hookEntries, rollback: false, cancellationToken);

            await SaveChangesWithoutReprocessingAsync(cancellationToken);
        }, cancellationToken);
    }

    private async Task RunInTransactionAsync(Func<Task> work, CancellationToken cancellationToken)
    {
        var database = _dbContext.Database;

        if (!database.IsRelational() || database.CurrentTransaction is not null)
        {
            await work();

            return;
        }

        var strategy = database.CreateExecutionStrategy();

        await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await database.BeginTransactionAsync(cancellationToken);

            await work();

            await transaction.CommitAsync(cancellationToken);
        });
    }

    private async Task<List<DomainCompensationSnapshot>> ClaimSnapshotsAsync(
        List<DomainCompensationSnapshot> pending,
        CompensationSnapshotRowState target,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;

        if (!_dbContext.Database.IsRelational())
        {
            var tracked = new List<DomainCompensationSnapshot>();

            foreach (var snap in pending)
            {
                var entity = await _dbContext.DomainCompensationSnapshots.FindAsync([snap.Id], cancellationToken);

                if (entity is null || entity.State != (int)CompensationSnapshotRowState.Pending)
                {
                    continue;
                }

                entity.State = (int)target;
                entity.ProcessedAt = now;

                tracked.Add(snap);
            }

            return tracked;
        }

        var claimed = new List<DomainCompensationSnapshot>();

        foreach (var snap in pending)
        {
            var affected = await _dbContext.DomainCompensationSnapshots
                .IgnoreQueryFilters()
                .Where(s => s.Id == snap.Id && s.State == (int)CompensationSnapshotRowState.Pending)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(x => x.State, (int)target)
                    .SetProperty(x => x.ProcessedAt, now), cancellationToken);

            if (affected == 1)
            {
                claimed.Add(snap);
            }
        }

        return claimed;
    }

    private async Task DispatchHooksAsync(
        List<(object Entity, CompensationSnapshotOperationType OperationType)> entries,
        bool rollback,
        CancellationToken cancellationToken)
    {
        if (entries.Count == 0)
        {
            return;
        }

        var dispatchers = _hookDispatchers.ToList();

        if (dispatchers.Count == 0)
        {
            return;
        }

        var merged = entries
            .GroupBy(e => e.Entity, ReferenceEqualityComparer.Instance)
            .Select(g =>
            {
                var operations = g.Select(x => x.OperationType).ToList();

                var operation = operations.Contains(CompensationSnapshotOperationType.Insert)
                    ? CompensationSnapshotOperationType.Insert
                    : operations.Contains(CompensationSnapshotOperationType.Delete)
                        ? CompensationSnapshotOperationType.Delete
                        : CompensationSnapshotOperationType.Update;

                return (Entity: g.Key, OperationType: operation);
            })
            .ToList();

        foreach (var dispatcher in dispatchers)
        {
            var matching = merged
                .Where(e => dispatcher.EntityType.IsInstanceOfType(e.Entity))
                .ToList();

            if (matching.Count == 0)
            {
                continue;
            }

            if (rollback)
            {
                await dispatcher.RollbackAsync(matching, cancellationToken);
            }
            else
            {
                await dispatcher.CommitAsync(matching, cancellationToken);
            }
        }
    }

    private static readonly MethodInfo _prefetchMethodDef =
        typeof(CompensationService).GetMethod(nameof(PrefetchEntityTypeAsync), BindingFlags.NonPublic | BindingFlags.Instance)!;

    // Compiled open delegates cached per entity type — MakeGenericMethod runs once per type,
    // subsequent calls are a delegate invoke (no MethodInfo.Invoke overhead).
    private static readonly ConcurrentDictionary<Type, Func<CompensationService, List<Guid>, CancellationToken, Task>> _prefetchDelegateCache = new();

    private async Task PrefetchEntitiesAsync(List<DomainCompensationSnapshot> snapshots, CancellationToken ct)
    {
        var byType = snapshots
            .Where(s => !string.IsNullOrEmpty(s.EntityClrTypeName))
            .GroupBy(s => s.EntityClrTypeName!);

        foreach (var group in byType)
        {
            var clr = ResolveEntityType(group.Key);

            if (clr is null) continue;

            var ids = group.Select(s => s.EntityId).Distinct().ToList();

            var del = _prefetchDelegateCache.GetOrAdd(clr, static t =>
                (Func<CompensationService, List<Guid>, CancellationToken, Task>)
                    _prefetchMethodDef.MakeGenericMethod(t).CreateDelegate(
                        typeof(Func<CompensationService, List<Guid>, CancellationToken, Task>)));

            await del(this, ids, ct);
        }
    }

    private Task PrefetchEntityTypeAsync<T>(List<Guid> ids, CancellationToken ct)
        where T : class, IBaseEntity
        => _dbContext.Set<T>().Where(e => ids.Contains(e.Id)).ToListAsync(ct);

    public async Task RollbackSessionAsync(Guid compensationSessionId, CancellationToken cancellationToken)
    {
        await RunInTransactionAsync(async () =>
        {
            var pending = await _dbContext.DomainCompensationSnapshots
                .AsNoTracking()
                .Where(s => s.CompensationSessionId == compensationSessionId && s.State == (int)CompensationSnapshotRowState.Pending)
                .OrderByDescending(s => s.Version)
                .ToListAsync(cancellationToken);

            var claimed = await ClaimSnapshotsAsync(pending, CompensationSnapshotRowState.RolledBack, cancellationToken);

            if (claimed.Count > 0)
            {
                var hookEntries = new List<(object Entity, CompensationSnapshotOperationType OperationType)>();

                foreach (var snap in claimed)
                {
                    if (string.IsNullOrEmpty(snap.EntityClrTypeName) || (CompensationSnapshotOperationType)snap.OperationType == CompensationSnapshotOperationType.Delete)
                    {
                        continue;
                    }

                    var clr = ResolveEntityType(snap.EntityClrTypeName);

                    if (clr is null)
                    {
                        continue;
                    }

                    var entity = await _dbContext.FindAsync(clr, [snap.EntityId], cancellationToken);

                    if (entity is not null)
                    {
                        hookEntries.Add((entity, (CompensationSnapshotOperationType)snap.OperationType));
                    }
                }

                await DispatchHooksAsync(hookEntries, rollback: true, cancellationToken);

                foreach (var snap in claimed)
                {
                    if (!string.IsNullOrEmpty(snap.EntityClrTypeName))
                    {
                        await RollbackEntitySnapshotAsync(snap, cancellationToken);
                    }
                    else if (snap.ApplicationId.HasValue && !string.IsNullOrEmpty(snap.SnapshotTableName))
                    {
                        await RollbackCrudSnapshotAsync(snap, cancellationToken);
                    }
                }

                await SaveChangesWithoutReprocessingAsync(cancellationToken);
            }

            await DiscardPendingEventsAsync(compensationSessionId, cancellationToken);
        }, cancellationToken);
    }

    public async Task DispatchPendingEventsAsync(Guid compensationSessionId, CancellationToken cancellationToken)
    {
        if (_rabbitMQClient is null || _serializer is null)
        {
            _logger?.LogWarning(
                "DispatchPendingEventsAsync skipped for session {SessionId}: RabbitMQClient or serializer is not available (RabbitMQClient={HasClient}, Serializer={HasSerializer})",
                compensationSessionId,
                _rabbitMQClient is not null,
                _serializer is not null);

            return;
        }

        try
        {
            var pendingEvents = await _dbContext.DomainPendingEvents
                .Where(e => e.CompensationSessionId == compensationSessionId && !e.Dispatched && e.Active)
                .OrderBy(e => e.Created).ThenBy(e => e.CreatedTime)
                .AsNoTracking()
                .ToListAsync(cancellationToken);

            if (pendingEvents.Count == 0)
            {
                return;
            }

            var dbType = _configuration.GetDatabaseType();
            var table = dbType == DbTypePostgresql ? $"{QuotePg("dbo")}.{QuotePg("__PENDING_EVENT")}" : "[dbo].[__PENDING_EVENT]";
            var idCol = dbType == DbTypePostgresql ? QuotePg("ID") : QuoteMs("ID");
            var dispatchedCol = dbType == DbTypePostgresql ? QuotePg("DISPATCHED") : QuoteMs("DISPATCHED");
            var dispatchedAtCol = dbType == DbTypePostgresql ? QuotePg("DISPATCHED_AT") : QuoteMs("DISPATCHED_AT");

            foreach (var pendingEvent in pendingEvents)
            {
                // Atomically claim this single row (compare-and-swap via WHERE DISPATCHED = false) so two
                // concurrent dispatch calls for the same session (e.g. the originator's synchronous
                // RequestTransactionMiddleware dispatch racing a self-consumed CompensationSessionFinalizedEvent)
                // can never both see the same row as undispatched and publish it twice.
                var claimSql = $"UPDATE {table} SET {dispatchedCol} = {{1}}, {dispatchedAtCol} = {{2}} WHERE {idCol} = {{0}} AND {dispatchedCol} = {{3}}";
                var claimed = await _dbContext.Database.ExecuteSqlRawAsync(
                    claimSql,
                    [pendingEvent.Id, true, DateTime.UtcNow, false],
                    cancellationToken);

                if (claimed == 0)
                {
                    continue;
                }

                var type = ResolveEntityType(pendingEvent.EventClrTypeName);

                if (type is null)
                {
                    _logger?.LogError(
                        "Unresolvable pending event type {EventClrTypeName} for compensation session {SessionId}",
                        pendingEvent.EventClrTypeName, compensationSessionId);

                    continue;
                }

                if (await _serializer.DeserializeAsync(pendingEvent.Payload, type, cancellationToken) is IBaseEvent message)
                {
                    await PublishWithOriginalCorrelationAsync(message, cancellationToken);
                }
                else
                {
                    _logger?.LogError(
                        "Pending event {EventClrTypeName} for compensation session {SessionId} deserialized to null/non-IBaseEvent; marking dispatched without publishing",
                        pendingEvent.EventClrTypeName, compensationSessionId);
                }
            }
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Failed to dispatch pending events for compensation session {SessionId}", compensationSessionId);
        }
    }

    private async Task PublishWithOriginalCorrelationAsync(IBaseEvent message, CancellationToken cancellationToken)
    {
        var originalContext = _correlationContextAccessor.CorrelationContext;

        if (message.CorrelationId != Guid.Empty)
        {
            _correlationContextAccessor.CorrelationContext = new CorrelationContext
            {
                CorrelationId = message.CorrelationId,
                ApplicationId = originalContext?.ApplicationId ?? Guid.Empty,
                TenantId = originalContext?.TenantId,
                LanguageId = originalContext?.LanguageId ?? CorrelationContext.DefaultLanguageId
            };
        }

        try
        {
            await _rabbitMQClient!.PublishAsync(message, cancellationToken);
        }
        finally
        {
            _correlationContextAccessor.CorrelationContext = originalContext;
        }
    }

    private async Task DiscardPendingEventsAsync(Guid compensationSessionId, CancellationToken cancellationToken)
    {
        try
        {
            var pendingEvents = await _dbContext.DomainPendingEvents
                .Where(e => e.CompensationSessionId == compensationSessionId && !e.Dispatched && e.Active)
                .ToListAsync(cancellationToken);

            if (pendingEvents.Count == 0)
            {
                return;
            }

            foreach (var pendingEvent in pendingEvents)
            {
                pendingEvent.Active = false;
            }

            await SaveChangesWithoutReprocessingAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Failed to discard pending events for compensation session {SessionId}", compensationSessionId);
        }
    }

    private async Task CommitCrudRowAsync(DomainCompensationSnapshot snap, CancellationToken cancellationToken)
    {
        var dbType = _configuration.GetDatabaseType();
        var schema = ResolveSchema(snap.ApplicationId!.Value, snap.TenantId);
        var tableName = snap.SnapshotTableName ?? string.Empty;
        var table = dbType == DbTypePostgresql
            ? $"{QuotePg(schema)}.{QuotePg(tableName)}"
            : $"[{schema}].[{tableName}]";

        var idCol = dbType == DbTypePostgresql ? QuotePg("ID") : QuoteMs("ID");
        var cStatusCol = dbType == DbTypePostgresql ? QuotePg("C_STATUS") : QuoteMs("C_STATUS");
        var sessionCol = dbType == DbTypePostgresql ? QuotePg("COMPENSATION_SESSION_ID") : QuoteMs("COMPENSATION_SESSION_ID");

        var sql = $"UPDATE {table} SET {cStatusCol} = {{1}}, {sessionCol} = NULL WHERE {idCol} = {{0}}";

        _ = await _dbContext.Database.ExecuteSqlRawAsync(sql, [snap.EntityId, CompensationStatusCodes.Committed], cancellationToken);
    }

    private async Task RollbackCrudSnapshotAsync(DomainCompensationSnapshot snap, CancellationToken cancellationToken)
    {
        var dbType = _configuration.GetDatabaseType();
        var schema = ResolveSchema(snap.ApplicationId!.Value, snap.TenantId);
        var tableName = snap.SnapshotTableName ?? string.Empty;
        var table = dbType == DbTypePostgresql
            ? $"{QuotePg(schema)}.{QuotePg(tableName)}"
            : $"[{schema}].[{tableName}]";

        var idCol = dbType == DbTypePostgresql ? QuotePg("ID") : QuoteMs("ID");

        switch ((CompensationSnapshotOperationType)snap.OperationType)
        {
            case CompensationSnapshotOperationType.Insert:
                {
                    var sql = $"DELETE FROM {table} WHERE {idCol} = {{0}}";
                    _ = await _dbContext.Database.ExecuteSqlRawAsync(sql, [snap.EntityId], cancellationToken);

                    break;
                }

            case CompensationSnapshotOperationType.Update:
                {
                    if (string.IsNullOrEmpty(snap.OldDataJson))
                    {
                        break;
                    }

                    var dict = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(snap.OldDataJson);

                    if (dict is null || dict.Count == 0)
                    {
                        break;
                    }

                    var setParts = new List<string>();
                    var prms = new List<object> { snap.EntityId };
                    var p = 1;

                    foreach (var kv in dict)
                    {
                        if (string.Equals(kv.Key, "Id", StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        var col = kv.Key;
                        var dbCol = dbType == DbTypePostgresql ? QuotePg(col) : QuoteMs(col);
                        setParts.Add($"{dbCol} = {{{p}}}");
                        prms.Add(JsonElementToObject(kv.Value) ?? (object)DBNull.Value);
                        p++;
                    }

                    var cStatusCol = dbType == DbTypePostgresql ? QuotePg("C_STATUS") : QuoteMs("C_STATUS");
                    setParts.Add($"{cStatusCol} = {{{p}}}");
                    prms.Add(CompensationStatusCodes.Committed);

                    var setSql = string.Join(",", setParts);
                    var sqlU = $"UPDATE {table} SET {setSql} WHERE {idCol} = {{0}}";

                    _ = await _dbContext.Database.ExecuteSqlRawAsync(sqlU, prms, cancellationToken);

                    break;
                }

            case CompensationSnapshotOperationType.Delete:
                {
                    if (string.IsNullOrEmpty(snap.OldDataJson))
                    {
                        break;
                    }

                    var dict = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(snap.OldDataJson);

                    if (dict is null || dict.Count == 0)
                    {
                        break;
                    }

                    var cols = new List<string>();
                    var vals = new List<string>();
                    var prms = new List<object>();
                    var p = 0;

                    foreach (var kv in dict.OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase))
                    {
                        var dbCol = dbType == DbTypePostgresql ? QuotePg(kv.Key) : QuoteMs(kv.Key);
                        cols.Add(dbCol);
                        vals.Add($"{{{p}}}");
                        prms.Add(JsonElementToObject(kv.Value) ?? (object)DBNull.Value);
                        p++;
                    }

                    var sqlI = $"INSERT INTO {table} ({string.Join(",", cols)}) VALUES ({string.Join(",", vals)})";

                    _ = await _dbContext.Database.ExecuteSqlRawAsync(sqlI, prms, cancellationToken);

                    break;
                }
        }
    }

    private static object? JsonElementToObject(JsonElement el)
    {
        return el.ValueKind switch
        {
            JsonValueKind.String => el.GetString(),
            JsonValueKind.Number => el.TryGetInt32(out var i) ? i : el.GetDouble(),
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Null => null,
            _ => el.GetRawText()
        };
    }

    private async Task RollbackEntitySnapshotAsync(DomainCompensationSnapshot snap, CancellationToken cancellationToken)
    {
        var clr = ResolveEntityType(snap.EntityClrTypeName!);

        if (clr is null)
        {
            return;
        }

        switch ((CompensationSnapshotOperationType)snap.OperationType)
        {
            case CompensationSnapshotOperationType.Insert:
                {
                    var e = await _dbContext.FindAsync(clr, new object[] { snap.EntityId }, cancellationToken);

                    if (e is not null)
                    {
                        _dbContext.Remove(e);
                    }

                    break;
                }

            case CompensationSnapshotOperationType.Delete:
                {
                    if (string.IsNullOrEmpty(snap.OldDataJson))
                    {
                        return;
                    }

                    // GetUninitializedObject skips the constructor entirely — safe here because
                    // ApplyJsonToEntity immediately overwrites every property from OldDataJson.
                    // This also avoids the silent failure that Activator.CreateInstance causes
                    // when the entity has no public parameterless constructor.
                    var instance = RuntimeHelpers.GetUninitializedObject(clr);

                    ApplyJsonToEntity(instance, snap.OldDataJson);

                    if (instance is IBaseEntity b)
                    {
                        b.Id = snap.EntityId;
                    }

                    _ = _dbContext.Add(instance);

                    break;
                }

            case CompensationSnapshotOperationType.Update:
                {
                    if (string.IsNullOrEmpty(snap.OldDataJson))
                    {
                        return;
                    }

                    var entity = await _dbContext.FindAsync(clr, new object[] { snap.EntityId }, cancellationToken);

                    if (entity is null)
                    {
                        return;
                    }

                    ApplyJsonToEntity(entity, snap.OldDataJson);

                    if (entity is ICompensatableEntity c)
                    {
                        c.CStatus = CompensationStatusCodes.Committed;
                        c.CompensationSessionId = null;
                    }

                    break;
                }
        }
    }

    // H-3: cache PropertyInfo lookups per (Type, propertyName) to avoid reflection on every rollback.
    private static readonly ConcurrentDictionary<(Type, string), PropertyInfo?> _propCache = new();

    private static void ApplyJsonToEntity(object entity, string json)
    {
        var dict = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json);

        if (dict is null)
        {
            return;
        }

        var type = entity.GetType();

        foreach (var kv in dict)
        {
            var prop = _propCache.GetOrAdd((type, kv.Key), static key =>
            {
                var p = key.Item1.GetProperty(key.Item2, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);

                return p?.CanWrite == true ? p : null;
            });

            if (prop is null)
            {
                continue;
            }

            try
            {
                var v = JsonSerializer.Deserialize(kv.Value.GetRawText(), prop.PropertyType);

                prop.SetValue(entity, v);
            }
            catch
            {
            }
        }
    }

    // H-4: cache type resolution per assembly-qualified name — assembly scan runs at most once per type name.
    private static readonly ConcurrentDictionary<string, Type?> _typeCache = new();

    private static Type? ResolveEntityType(string assemblyQualifiedName)
    {
        return _typeCache.GetOrAdd(assemblyQualifiedName, static name =>
        {
            // Fast path: Type.GetType resolves via load context.
            var direct = Type.GetType(name);

            if (direct is not null)
            {
                return direct;
            }

            // Fallback: scan loaded assemblies by simple type name.
            // Assembly version string may differ from what was serialized into EntityClrTypeName.
            var typeName = name.Split(',')[0].Trim();

            return AppDomain.CurrentDomain.GetAssemblies()
                .Select(a => a.GetType(typeName, throwOnError: false))
                .FirstOrDefault(t => t is not null);
        });
    }

    private static string ResolveSchema(Guid applicationId, Guid tenantId)
    {
        var applicationIdString = applicationId.ToString("N");
        var tenantIdString = tenantId.ToString("N");
        var shorty = $"{applicationIdString[..16]}_{tenantIdString[..16]}";

        return $"t_{shorty}";
    }

    private static string QuotePg(string ident) => $"\"{ident.Replace("\"", "\"\"")}\"";

    private static string QuoteMs(string ident) => $"[{ident.Replace("]", "]]")}]";
}