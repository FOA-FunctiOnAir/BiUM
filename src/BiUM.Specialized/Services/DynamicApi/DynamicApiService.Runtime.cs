using BiUM.Contract.Models.Api;
using BiUM.Core.Constants;
using BiUM.Specialized.Database;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Specialized.Services.DynamicApi;

public partial class DynamicApiService
{
    public async Task<object> ExecuteAsync(
        string code,
        Guid expectedHttpType,
        Dictionary<string, object?> parameters,
        int? pageStart,
        int? pageSize,
        CancellationToken cancellationToken)
    {
        var version = await GetPublishedRuntimeVersionAsync(code, cancellationToken);

        if (version.HttpType != expectedHttpType)
        {
            throw new InvalidOperationException("dynamic_api_http_method_mismatch");
        }

        EnsureRunnable(version);

        var timeoutSeconds = Math.Max(1, _options.TimeoutSeconds);
        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));

        var database = DbContext.Database;
        var isRelational = database.IsRelational();
        var previousCommandTimeout = isRelational ? database.GetCommandTimeout() : null;

        if (isRelational)
        {
            database.SetCommandTimeout(timeoutSeconds);
        }

        try
        {
            var http = new DynamicApiHttp(_httpClientsService);

            try
            {
                return await RunHandlerAsync(version, expectedHttpType, parameters, pageStart, pageSize, http, timeoutSource.Token);
            }
            catch (Exception ex) when (IsBindingFailure(ex))
            {
                var canRetry = !http.HasCalls && (!isRelational || database.CurrentTransaction is null);
                var recompiled = await RecompileInSeparateUnitOfWorkAsync(version, timeoutSource.Token);

                if (recompiled is null)
                {
                    throw new InvalidOperationException("dynamic_api_republish_required", ex);
                }

                if (!canRetry)
                {
                    throw new InvalidOperationException("dynamic_api_recompiled_retry_request", ex);
                }

                if (DbContext is Microsoft.EntityFrameworkCore.DbContext efContext)
                {
                    efContext.ChangeTracker.Clear();
                }

                return await RunHandlerAsync(recompiled, expectedHttpType, parameters, pageStart, pageSize, new DynamicApiHttp(_httpClientsService), timeoutSource.Token);
            }
        }
        catch (OperationCanceledException ex) when (timeoutSource.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("dynamic_api_timeout", ex);
        }
        finally
        {
            if (isRelational)
            {
                database.SetCommandTimeout(previousCommandTimeout);
            }
        }
    }

    internal static bool IsBindingFailure(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is MissingMemberException or TypeLoadException or BadImageFormatException)
            {
                return true;
            }
        }

        return false;
    }

    internal static string BuildCacheKeyPrefix(Guid dynamicApiId) => $"dynamic-api:{dynamicApiId:N}:";

    internal static string BuildCacheKey(DynamicApiRuntimeVersion version) =>
        $"{BuildCacheKeyPrefix(version.DynamicApiId)}{version.Version}:{version.AssemblyHash}";

    private async Task<object> RunHandlerAsync(
        DynamicApiRuntimeVersion version,
        Guid httpType,
        Dictionary<string, object?> parameters,
        int? pageStart,
        int? pageSize,
        DynamicApiHttp http,
        CancellationToken cancellationToken)
    {
        var handler = await _runtimeCache.GetOrLoadAsync(
            BuildCacheKey(version),
            ct => LoadAssemblyBytesAsync(version.Id, ct),
            version.EntryPointTypeName!,
            cancellationToken);

        var tenantId = CorrelationContext.TenantId;
        var context = new DynamicApiExecutionContext(
            DbContext,
            parameters,
            pageStart,
            pageSize,
            CorrelationContext,
            version.DynamicApiId,
            http,
            new DynamicApiCache(version.DynamicApiId, tenantId, _redisClient),
            new DynamicApiMemoryCache(version.DynamicApiId, tenantId, _memoryCache),
            new DynamicApiEvents(_eventPublisher),
            _dbType,
            httpType == Ids.Parameter.HttpType.Values.Get,
            Math.Max(1, _options.TimeoutSeconds));

        return await InvokeHandlerAsync(handler, context, httpType, cancellationToken);
    }

    internal async Task<object> InvokeHandlerAsync(
        IDynamicApiHandler handler,
        DynamicApiExecutionContext context,
        Guid httpType,
        CancellationToken cancellationToken)
    {
        var tenantId = CorrelationContext.TenantId;
        var restrictTenant = tenantId is { } value && value != Guid.Empty && value != Ids.Customer.System.Id;
        var writeBlocked = restrictTenant || httpType == Ids.Parameter.HttpType.Values.Get;
        var efContext = DbContext as Microsoft.EntityFrameworkCore.DbContext;
        using var scope = (DbContext as BaseDbContext)?.BeginDynamicApiScope(restrictTenant ? tenantId : null, writeBlocked);
        object result;

        try
        {
            result = await handler.ExecuteAsync(context, cancellationToken);
        }
        catch
        {
            if (writeBlocked)
            {
                efContext?.ChangeTracker.Clear();
            }

            throw;
        }

        if (writeBlocked && efContext is not null && efContext.ChangeTracker.HasChanges())
        {
            efContext.ChangeTracker.Clear();

            throw new InvalidOperationException(DynamicApiDbWriteNotAllowedCode);
        }

        if (result is ApiResponse)
        {
            return result;
        }

        throw new InvalidOperationException("dynamic_api_invalid_response_type");
    }

    internal const string DynamicApiDbWriteNotAllowedCode = "dynamic_api_db_write_not_allowed";

    private static void EnsureRunnable(DynamicApiRuntimeVersion version)
    {
        if (!version.HasAssembly || string.IsNullOrEmpty(version.EntryPointTypeName))
        {
            throw new InvalidOperationException("dynamic_api_republish_required");
        }
    }

    private Task<byte[]?> LoadAssemblyBytesAsync(Guid versionId, CancellationToken cancellationToken) =>
        DbContext.DomainDynamicApiVersions
            .AsNoTracking()
            .Where(v => v.Id == versionId)
            .Select(v => v.CompiledAssembly)
            .FirstOrDefaultAsync(cancellationToken);

    private async Task<DynamicApiRuntimeVersion> GetPublishedRuntimeVersionAsync(string code, CancellationToken cancellationToken)
    {
        var definition = await DbContext.DomainDynamicApis
            .AsNoTracking()
            .Where(a => a.Code == code)
            .Select(a => new { a.Id, a.Active, a.PublishedVersion })
            .FirstOrDefaultAsync(cancellationToken) ?? throw new InvalidOperationException("dynamic_api_not_found");

        if (!definition.Active)
        {
            throw new InvalidOperationException("dynamic_api_inactive");
        }

        if (definition.PublishedVersion is not { } publishedVersion)
        {
            throw new InvalidOperationException("dynamic_api_not_published");
        }

        var version = await DbContext.DomainDynamicApiVersions
            .AsNoTracking()
            .Where(v => v.DynamicApiId == definition.Id && v.Version == publishedVersion)
            .Select(v => new DynamicApiRuntimeVersion(
                v.Id,
                v.DynamicApiId,
                v.Version,
                v.HttpType,
                v.EntryPointTypeName,
                v.AssemblyHash,
                v.CompiledAssembly != null))
            .FirstOrDefaultAsync(cancellationToken);

        return version ?? throw new InvalidOperationException("dynamic_api_not_found");
    }
}

public sealed record DynamicApiRuntimeVersion(
    Guid Id,
    Guid DynamicApiId,
    int Version,
    Guid HttpType,
    string? EntryPointTypeName,
    string? AssemblyHash,
    bool HasAssembly);