using BiUM.Contract.Models;
using BiUM.Specialized.Database;
using System;
using System.Collections.Generic;

namespace BiUM.Specialized.Services.DynamicApi;

public sealed class DynamicApiExecutionContext : IDynamicApiExecutionContext, IDynamicApiRuntimeInternals
{
    private readonly Guid _dynamicApiId;
    private readonly string _databaseType;
    private readonly bool _isReadOnlyRequest;
    private readonly int _commandTimeoutSeconds;

    public DynamicApiExecutionContext(
        IDbContext db,
        IReadOnlyDictionary<string, object?> parameters,
        int? pageStart,
        int? pageSize,
        CorrelationContext? correlation,
        Guid dynamicApiId,
        IDynamicApiHttp http,
        IDynamicApiCache cache,
        IDynamicApiMemoryCache memoryCache,
        IDynamicApiEvents events,
        string databaseType,
        bool isReadOnlyRequest = false,
        int commandTimeoutSeconds = 300)
    {
        Db = db;
        Parameters = parameters;
        PageStart = pageStart;
        PageSize = pageSize;
        Correlation = correlation;
        _dynamicApiId = dynamicApiId;
        Http = http;
        Cache = cache;
        MemoryCache = memoryCache;
        Events = events;
        _databaseType = databaseType;
        _isReadOnlyRequest = isReadOnlyRequest;
        _commandTimeoutSeconds = commandTimeoutSeconds;
    }

    public IDbContext Db { get; }

    public IReadOnlyDictionary<string, object?> Parameters { get; }

    public int? PageStart { get; }

    public int? PageSize { get; }

    public CorrelationContext? Correlation { get; }

    public IDynamicApiHttp Http { get; }

    public IDynamicApiCache Cache { get; }

    public IDynamicApiMemoryCache MemoryCache { get; }

    public IDynamicApiEvents Events { get; }

    Guid IDynamicApiRuntimeInternals.DynamicApiId => _dynamicApiId;

    string IDynamicApiRuntimeInternals.DatabaseType => _databaseType;

    bool IDynamicApiRuntimeInternals.IsReadOnlyRequest => _isReadOnlyRequest;

    int IDynamicApiRuntimeInternals.CommandTimeoutSeconds => _commandTimeoutSeconds;

    internal Guid DynamicApiId => _dynamicApiId;

    internal string DatabaseType => _databaseType;
}