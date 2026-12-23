using BiUM.Core.Common.Configs;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using System;
using System.IO;
using System.Runtime.Loader;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Specialized.Services.DynamicApi;

public sealed class DynamicApiRuntimeCache : IDisposable
{
    private readonly MemoryCache _cache;
    private readonly TimeSpan _slidingExpiration;
    private readonly SemaphoreSlim _loadLock = new(1, 1);

    public DynamicApiRuntimeCache()
        : this(Options.Create(new DynamicApiOptions()))
    {
    }

    public DynamicApiRuntimeCache(IOptions<DynamicApiOptions> options)
    {
        var value = options.Value;

        _cache = new MemoryCache(new MemoryCacheOptions
        {
            SizeLimit = Math.Max(1, value.MaxLoadedAssemblies)
        });
        _slidingExpiration = TimeSpan.FromMinutes(Math.Max(1, value.AssemblySlidingExpirationMinutes));
    }

    public int Count => _cache.Count;

    public bool TryGet(string cacheKey, out IDynamicApiHandler handler)
    {
        if (_cache.TryGetValue(cacheKey, out LoadedHandler? loaded) && loaded is not null)
        {
            handler = loaded.Handler;

            return true;
        }

        handler = null!;

        return false;
    }

    public IDynamicApiHandler GetOrLoad(string cacheKey, byte[] assemblyBytes, string entryPointTypeName)
    {
        if (TryGet(cacheKey, out var cached))
        {
            return cached;
        }

        _loadLock.Wait();

        try
        {
            return LoadUnderLock(cacheKey, assemblyBytes, entryPointTypeName);
        }
        finally
        {
            _loadLock.Release();
        }
    }

    public async Task<IDynamicApiHandler> GetOrLoadAsync(
        string cacheKey,
        Func<CancellationToken, Task<byte[]?>> assemblyBytesFactory,
        string entryPointTypeName,
        CancellationToken cancellationToken)
    {
        if (TryGet(cacheKey, out var cached))
        {
            return cached;
        }

        var assemblyBytes = await assemblyBytesFactory(cancellationToken) ?? throw new InvalidOperationException("dynamic_api_not_published");

        await _loadLock.WaitAsync(cancellationToken);

        try
        {
            return LoadUnderLock(cacheKey, assemblyBytes, entryPointTypeName);
        }
        finally
        {
            _loadLock.Release();
        }
    }

    public void Invalidate(string cacheKey)
    {
        _cache.Remove(cacheKey);
    }

    public void InvalidateByPrefix(string cacheKeyPrefix)
    {
        foreach (var key in _cache.Keys)
        {
            if (key is string text && text.StartsWith(cacheKeyPrefix, StringComparison.Ordinal))
            {
                _cache.Remove(text);
            }
        }
    }

    public void Dispose()
    {
        _cache.Dispose();
        _loadLock.Dispose();
    }

    private IDynamicApiHandler LoadUnderLock(string cacheKey, byte[] assemblyBytes, string entryPointTypeName)
    {
        if (TryGet(cacheKey, out var cached))
        {
            return cached;
        }

        var loadContext = new DynamicApiAssemblyLoadContext();
        IDynamicApiHandler handler;

        try
        {
            using var stream = new MemoryStream(assemblyBytes);
            var assembly = loadContext.LoadFromStream(stream);
            var type = assembly.GetType(entryPointTypeName, throwOnError: true)!;

            handler = (IDynamicApiHandler)Activator.CreateInstance(type)!;
        }
        catch
        {
            loadContext.Unload();

            throw;
        }

        var options = new MemoryCacheEntryOptions
        {
            Size = 1,
            SlidingExpiration = _slidingExpiration
        };

        options.RegisterPostEvictionCallback(static (_, value, _, _) =>
        {
            if (value is LoadedHandler evicted)
            {
                evicted.LoadContext.Unload();
            }
        });

        _ = _cache.Set(cacheKey, new LoadedHandler(handler, loadContext), options);

        return handler;
    }

    internal static IsolatedHandler LoadIsolated(byte[] assemblyBytes, string entryPointTypeName)
    {
        var loadContext = new DynamicApiAssemblyLoadContext();

        try
        {
            using var stream = new MemoryStream(assemblyBytes);
            var assembly = loadContext.LoadFromStream(stream);
            var type = assembly.GetType(entryPointTypeName, throwOnError: true)!;

            return new IsolatedHandler((IDynamicApiHandler)Activator.CreateInstance(type)!, loadContext);
        }
        catch
        {
            loadContext.Unload();

            throw;
        }
    }

    internal sealed class IsolatedHandler : IDisposable
    {
        private readonly AssemblyLoadContext _loadContext;

        public IsolatedHandler(IDynamicApiHandler handler, AssemblyLoadContext loadContext)
        {
            Handler = handler;
            _loadContext = loadContext;
        }

        public IDynamicApiHandler Handler { get; }

        public void Dispose() => _loadContext.Unload();
    }

    private sealed record LoadedHandler(IDynamicApiHandler Handler, AssemblyLoadContext LoadContext);

    private sealed class DynamicApiAssemblyLoadContext : AssemblyLoadContext
    {
        public DynamicApiAssemblyLoadContext() : base(isCollectible: true)
        {
        }
    }
}