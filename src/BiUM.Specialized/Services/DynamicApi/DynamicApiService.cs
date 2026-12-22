using BiUM.Core.Caching.InMemory;
using BiUM.Core.Caching.Redis;
using BiUM.Core.Common.Configs;
using BiUM.Core.Extensions;
using BiUM.Core.HttpClients;
using BiUM.Specialized.Database;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using System;
using System.Collections.Concurrent;
using System.Threading;

namespace BiUM.Specialized.Services.DynamicApi;

public partial class DynamicApiService : BaseRepository, IDynamicApiService
{
    private readonly IHttpClientsService _httpClientsService;
    private readonly IRedisClient? _redisClient;
    private readonly IInMemoryClient? _inMemoryClient;
    private readonly IMemoryCache _memoryCache;
    private readonly IDynamicApiEventPublisher _eventPublisher;
    private readonly DynamicApiRuntimeCache _runtimeCache;
    private readonly string _dbType;
    private readonly DynamicApiOptions _options;
    private readonly IServiceProvider _serviceProvider;

    private static readonly ConcurrentDictionary<string, SemaphoreSlim> _localRecompileLocks = new(StringComparer.Ordinal);

    public DynamicApiService(
        IServiceProvider serviceProvider,
        IDbContext dbContext,
        DynamicApiRuntimeCache runtimeCache,
        IConfiguration configuration)
        : base(serviceProvider, dbContext)
    {
        _httpClientsService = serviceProvider.GetRequiredService<IHttpClientsService>();
        _redisClient = serviceProvider.GetService<IRedisClient>();
        _inMemoryClient = serviceProvider.GetService<IInMemoryClient>();
        _memoryCache = serviceProvider.GetRequiredService<IMemoryCache>();
        _eventPublisher = serviceProvider.GetService<IDynamicApiEventPublisher>() ?? new NoOpDynamicApiEventPublisher();
        _runtimeCache = runtimeCache;
        _dbType = configuration.GetDatabaseType();
        _options = serviceProvider.GetService<IOptions<DynamicApiOptions>>()?.Value ?? new DynamicApiOptions();
        _serviceProvider = serviceProvider;
    }
}