using BiUM.Contract.Models.Caching.Redis;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Core.Caching.Redis;

public interface IRedisClient : IDisposable
{
    Task<CacheItem<T>> GetAsync<T>(string key);
    Task<IDictionary<string, CacheItem<T>>> GetAllAsync<T>(IEnumerable<string> keys);
    Task<bool> AddAsync<T>(string key, T value, TimeSpan? expiresIn = null);
    Task<bool> AddIfNotExistsAsync<T>(string key, T value, TimeSpan expiresIn);
    Task AddAllAsync<T>(IReadOnlyDictionary<string, T> items, TimeSpan expiresIn);
    Task<bool> RemoveAsync(string key);
    Task<bool> RemoveIfEqualsAsync<T>(string key, T expected);
    Task<int> RemoveAllAsync<T>(IEnumerable<string>? keys = null);
    Task<bool> ReplaceAsync<T>(string key, T value, TimeSpan? expiresIn = null);
    Task<bool> ReplaceIfEqualsAsync<T>(string key, T value, T expected, TimeSpan? expiresIn = null);
    Task<bool> ExistsAsync(string key);
    Task<TimeSpan?> GetExpirationAsync(string key);
    Task<bool> SetExpirationAsync(string key, TimeSpan expiresIn);
    Task<long> IncrementAsync(string key, TimeSpan? expiry = null, CancellationToken cancellationToken = default);
    Task<long> IncrementAsync(string key, long amount, TimeSpan? expiry = null, CancellationToken cancellationToken = default);
    Task<IEnumerable<string>> ScanKeysAsync(string pattern = "*");
    Task<string?> GetRawAsync(string key);
    Task<IDictionary<string, string>> GetServerInfoAsync();
}