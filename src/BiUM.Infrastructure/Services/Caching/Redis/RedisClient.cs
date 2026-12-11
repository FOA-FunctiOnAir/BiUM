using BiUM.Contract.Models.Caching.Redis;
using BiUM.Core.Caching.Redis;
using BiUM.Core.Common.Configs;
using BiUM.Infrastructure.Common.Services;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StackExchange.Redis;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Infrastructure.Services.Caching.Redis;

public class RedisClient : IRedisClient, IRedisKeyAdmin
{
    private readonly string _optionsName;
    private readonly RedisOptions _redisClientOptions;
    private readonly IDateTimeService _dateTimeService;
    private readonly ILogger<RedisClient> _logger;

    private readonly IConnectionMultiplexer? _connectionMultiplexer;
    private readonly IDatabase? _database;
    private readonly TimeSpan? _defaultCacheTimeout;

    public RedisClient(
        IOptionsMonitor<RedisOptions> redisClientOptionsMonitor,
        string optionsName,
        IDateTimeService dateTimeService,
        ILogger<RedisClient> logger)
    {
        _optionsName = optionsName ?? throw new ArgumentNullException(nameof(optionsName));
        _redisClientOptions = redisClientOptionsMonitor.Get(_optionsName);
        _dateTimeService = dateTimeService;
        _logger = logger;

        if (!_redisClientOptions.Enable)
        {
            return;
        }

        var configurationOptions = ConfigurationOptions.Parse(_redisClientOptions.ConnectionString ?? "");
        configurationOptions.AllowAdmin = true;

        try
        {
            _connectionMultiplexer = ConnectionMultiplexer.Connect(configurationOptions);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Redis client '{OptionsName}' failed to connect to {Endpoints}.", _optionsName, RedactConnectionString(_redisClientOptions.ConnectionString));

            throw;
        }

        _connectionMultiplexer.ConnectionFailed += OnConnectionFailed;
        _connectionMultiplexer.ConnectionRestored += OnConnectionRestored;

        _database = _connectionMultiplexer.GetDatabase();
        _defaultCacheTimeout = _redisClientOptions.DefaultCacheTimeout;
    }

    internal RedisClient(
        IDatabase database,
        RedisOptions redisClientOptions,
        string optionsName,
        IDateTimeService dateTimeService,
        ILogger<RedisClient> logger)
    {
        _optionsName = optionsName;
        _redisClientOptions = redisClientOptions;
        _dateTimeService = dateTimeService;
        _logger = logger;
        _database = database;
        _defaultCacheTimeout = redisClientOptions.DefaultCacheTimeout;
    }

    private void OnConnectionFailed(object? sender, ConnectionFailedEventArgs e)
    {
        _logger.LogError(e.Exception, "Redis client '{OptionsName}' lost connection to endpoint {Endpoint} (failureType={FailureType}). Reads/writes on this client will fail until the connection is restored.", _optionsName, e.EndPoint, e.FailureType);
    }

    private void OnConnectionRestored(object? sender, ConnectionFailedEventArgs e)
    {
        _logger.LogInformation("Redis client '{OptionsName}' connection restored for endpoint {Endpoint}.", _optionsName, e.EndPoint);
    }

    private string DescribeEndpoints()
    {
        if (_connectionMultiplexer is not null)
        {
            try
            {
                var endpoints = _connectionMultiplexer.GetEndPoints();

                if (endpoints.Length > 0)
                {
                    return string.Join(",", endpoints.Select(static e => e.ToString()));
                }
            }
            catch
            {
                // fall through to connection-string-based description
            }
        }

        return RedactConnectionString(_redisClientOptions.ConnectionString);
    }

    private static string RedactConnectionString(string? connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return "(no connection string configured)";
        }

        return string.Join(
            ",",
            connectionString.Split(',').Select(static part =>
                part.TrimStart().StartsWith("password=", StringComparison.OrdinalIgnoreCase) ? "password=***" : part));
    }

    /// <summary>
    /// The GetAsync method retrieves a cache item with a specific key from Redis database asynchronously.
    /// </summary>
    /// <typeparam name="T">The type of the cache item value.</typeparam>
    /// <param name="key">A string that represents the unique key of the cache item.</param>
    /// <returns>
    /// A Task object representing an asynchronous operation that returns a CacheItem<T> object if the cache item exists; otherwise, null.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown if the key parameter is null or an empty string.</exception>
    public async Task<CacheItem<T>> GetAsync<T>(string key)
    {
        _ = _database ?? throw new InvalidOperationException("Redis client is not enabled");

        if (string.IsNullOrEmpty(key))
        {
            throw new ArgumentNullException(nameof(key), "Key cannot be null or empty.");
        }

        RedisValue redisValue;

        try
        {
            redisValue = await _database.StringGetAsync(key, CommandFlags.PreferReplica);
        }
        catch (RedisException ex)
        {
            _logger.LogError(ex, "Redis GET failed for key '{Key}' on client '{OptionsName}' (endpoint(s): {Endpoints}); could not connect to or read from Redis.", key, _optionsName, DescribeEndpoints());

            throw;
        }

        return RedisValueExtensions.RedisValueToCacheValue<T>(redisValue, _logger, key);
    }

    /// <summary>
    /// The GetAllAsync method retrieves multiple cache items with the specified keys from Redis database asynchronously. It takes in an IEnumerable<string> keys parameter that represents the unique identifiers of the cache items being retrieved. The method returns a Task<IDictionary<string, CacheItem<T>>>, where T is the type of the cache item value, containing the cache items that exist in the database.
    /// </summary>
    /// <typeparam name="T">The type of the cache item value.</typeparam>
    /// <param name="keys">An IEnumerable<string> representing the unique keys of the cache items.</param>
    /// <returns>A Task object representing an asynchronous operation that returns a dictionary containing the cache items that exist in the database.</returns>
    /// <exception cref="ArgumentNullException">Thrown if the keys parameter is null.</exception>
    public async Task<IDictionary<string, CacheItem<T>>> GetAllAsync<T>(IEnumerable<string> keys)
    {
        _ = _database ?? throw new InvalidOperationException("Redis client is not enabled");

        var keyArray = keys.ToArray();
        RedisValue[] values;

        try
        {
            values = await _database.StringGetAsync(keyArray.Select(k => (RedisKey)k).ToArray(), CommandFlags.PreferReplica);
        }
        catch (RedisException ex)
        {
            _logger.LogError(ex, "Redis MGET failed for {Count} keys on client '{OptionsName}' (endpoint(s): {Endpoints}); could not connect to or read from Redis.", keyArray.Length, _optionsName, DescribeEndpoints());

            throw;
        }

        var result = new Dictionary<string, CacheItem<T>>();

        for (var i = 0; i < keyArray.Length; i++)
        {
            result.Add(keyArray[i], RedisValueExtensions.RedisValueToCacheValue<T>(values[i], _logger, keyArray[i]));
        }

        return result;
    }

    /// <summary>
    /// The AddAsync method adds a cache item to the Redis database asynchronously. It takes in a string key parameter which represents the unique identifier of the cache item, a generic T value which represents the cache item value, and an optional TimeSpan expiresIn parameter that represents the cache item expiration time. The method returns a Task<bool>, indicating whether the cache item was added successfully or not.
    /// </summary>
    /// <typeparam name="T">The type of the cache item value.</typeparam>
    /// <param name="key">A string that represents the unique key of the cache item.</param>
    /// <param name="value">A generic T value that represents the cache item value.</param>
    /// <param name="expiresIn">An optional TimeSpan parameter that represents the cache item expiration time. Default is null.</param>
    /// <returns>A Task object representing an asynchronous operation that returns a boolean value indicating whether the cache item was added successfully or not.</returns>
    /// <exceptions>
    /// <exception cref="ArgumentNullException">Thrown if the key parameter is null or an empty string or the value parameter is null.</exception>
    /// </exceptions>
    public async Task<bool> AddAsync<T>(string key, T value, TimeSpan? expiresIn = null)
    {
        _ = _database ?? throw new InvalidOperationException("Redis client is not enabled");

        if (key is null)
        {
            throw new ArgumentNullException(nameof(key), "Key cannot be null or empty.");
        }

        if (value is null)
        {
            throw new ArgumentNullException(nameof(value), "Value cannot be null or empty.");
        }

        if (expiresIn?.Ticks < 0)
        {
            await RemoveAsync(key);

            return false;
        }

        if (!expiresIn.HasValue)
        {
            if (_defaultCacheTimeout > TimeSpan.FromMilliseconds(0))
            {
                expiresIn = _defaultCacheTimeout;
            }
            else
            {
                expiresIn = TimeSpan.FromTicks(_dateTimeService.Now.AddMinutes(1).Ticks);
            }
        }

        return await _database.StringSetAsync(key, JsonSerializer.Serialize(value), expiresIn, When.Always, CommandFlags.None);
    }

    public async Task<bool> AddIfNotExistsAsync<T>(string key, T value, TimeSpan expiresIn)
    {
        _ = _database ?? throw new InvalidOperationException("Redis client is not enabled");

        if (string.IsNullOrEmpty(key))
        {
            throw new ArgumentNullException(nameof(key), "Key cannot be null or empty.");
        }

        if (value is null)
        {
            throw new ArgumentNullException(nameof(value), "Value cannot be null or empty.");
        }

        return await _database.StringSetAsync(key, JsonSerializer.Serialize(value), expiresIn, When.NotExists, CommandFlags.None);
    }

    public async Task AddAllAsync<T>(IReadOnlyDictionary<string, T> items, TimeSpan expiresIn)
    {
        _ = _database ?? throw new InvalidOperationException("Redis client is not enabled");

        if (items.Count == 0)
        {
            return;
        }

        var batch = _database.CreateBatch();

        var tasks = items
            .Select(item => batch.StringSetAsync(item.Key, JsonSerializer.Serialize(item.Value), expiresIn, When.Always, CommandFlags.None))
            .ToList();

        batch.Execute();

        await Task.WhenAll(tasks);
    }

    /// <summary>
    /// The ExistsAsync method checks whether a cache item with a specific key exists in Redis database asynchronously. It takes in a string key parameter which represents the unique identifier of the cache item that is being checked for existence. The method returns a Task<bool> that indicates whether the cache item exists (true) or not (false).
    /// </summary>
    /// <param name="key">A string that represents the unique key of the cache item.</param>
    /// <returns>A Task object representing an asynchronous operation that returns a boolean value indicating whether the cache item exists (true) or not (false).</returns>
    /// <exceptions>ArgumentNullException: Thrown if the key parameter is null or an empty string.</exceptions>
    public Task<bool> ExistsAsync(string key)
    {
        _ = _database ?? throw new InvalidOperationException("Redis client is not enabled");

        if (string.IsNullOrEmpty(key))
        {
            throw new ArgumentNullException(nameof(key), "Key cannot be null or empty.");
        }

        return _database.KeyExistsAsync(key);
    }

    /// <summary>
    /// The GetExpirationAsync method retrieves the expiration time of a cache item with a specific key from Redis database asynchronously. It takes in a string key parameter which represents the unique identifier of the cache item that is being queried. The method returns a Task<TimeSpan?>, which represents the expiration time of the cache item if it exists, and null if the cache item does not exist or it does not have an expiration time.
    /// </summary>
    /// <param name="key">A string that represents the unique key of the cache item.</param>
    /// <returns>A Task object representing an asynchronous operation that returns a TimeSpan? object, which represents the expiration time of the cache item if it exists, and null if the cache item does not exist or it does not have an expiration time.</returns>
    /// <exceptions>ArgumentNullException: Thrown if the key parameter is null or an empty string.</exceptions>
    public async Task<TimeSpan?> GetExpirationAsync(string key)
    {
        _ = _database ?? throw new InvalidOperationException("Redis client is not enabled");

        if (string.IsNullOrEmpty(key))
        {
            throw new ArgumentNullException(nameof(key), "Key cannot be null or empty.");
        }

        return await _database.KeyTimeToLiveAsync(key);
    }

    /// <summary>
    /// The RemoveAllAsync method removes all cache items from the Redis database asynchronously. It takes an optional IEnumerable<string> keys parameter that represents the specific cache items to remove. If the keys parameter is not specified, all cache items in the database will be removed.
    /// </summary>
    /// <typeparam name="T">The type of the cache items being removed.</typeparam>
    /// <param name="keys">An optional IEnumerable of strings that represent the keys of the cache items to be removed. If null, all cache items in the database will be removed.</param>
    /// <returns>A Task object representing an asynchronous operation that returns the number of cache items removed from the database.</returns>
    /// <remarks>If the database connection is lost during the operation, some cache items may not be removed. To ensure that all cache items are removed, it is recommended to retry the operation if necessary.</remarks>
    public async Task<int> RemoveAllAsync<T>(IEnumerable<string>? keys = null)
    {
        _ = _connectionMultiplexer ?? throw new InvalidOperationException("Redis client is not enabled");
        _ = _database ?? throw new InvalidOperationException("Redis client is not enabled");

        var keyCount = 0;

        if (keys is null)
        {
            var endpoints = _connectionMultiplexer.GetEndPoints();

            if (endpoints.Length == 0)
            {
                return 0;
            }

            foreach (var endpoint in endpoints)
            {
                var server = _connectionMultiplexer.GetServer(endpoint);

                if (server.IsReplica)
                {
                    continue;
                }

                try
                {
                    await foreach (var key in server.KeysAsync(pattern: "*"))
                    {
                        await _database.KeyDeleteAsync(key);

                        keyCount++;
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error clearing redis database");
                }
            }
        }
        else
        {
            var redisKeys = keys.Where(k => !string.IsNullOrEmpty(k)).Select(k => (RedisKey)k).ToArray();

            if (redisKeys.Length > 0)
            {
                return (int)await _database.KeyDeleteAsync(redisKeys);
            }
        }

        return keyCount;
    }

    /// <summary>
    /// The RemoveAsync method deletes a cache item with a specific key from Redis database asynchronously. It takes in a string key parameter which represents the unique identifier of the cache item that is being deleted. The method returns a Task<bool>, which completes with a value of True if the cache item is successfully deleted; otherwise, False.
    /// </summary>
    /// <param name="key">A string that represents the unique key of the cache item.</param>
    /// <returns>A Task object representing an asynchronous operation that returns a Boolean value indicating whether the cache item is successfully deleted from the Redis database.</returns>
    /// <exceptions>ArgumentNullException: Thrown if the key parameter is null or an empty string.</exceptions>
    public Task<bool> RemoveAsync(string key)
    {
        _ = _database ?? throw new InvalidOperationException("Redis client is not enabled");

        return _database.KeyDeleteAsync(key);
    }

    public async Task<bool> RemoveIfEqualsAsync<T>(string key, T expected)
    {
        _ = _database ?? throw new InvalidOperationException("Redis client is not enabled");

        if (string.IsNullOrEmpty(key))
        {
            throw new ArgumentNullException(nameof(key), "Key cannot be null or empty.");
        }

        RedisValue expectedValue = JsonSerializer.Serialize(expected);
        var redisResult = await _database.ScriptEvaluateAsync(RedisScripts.RemoveIfEqualScript, [(RedisKey)key], [expectedValue]);
        var result = (int)redisResult;

        return result > 0;
    }

    /// <summary>
    /// The ReplaceAsync method updates the value of an existing cache item with a specific key or inserts a new cache item with the specified key and value into the Redis database asynchronously. It takes in a string key parameter which represents the unique identifier of the cache item being updated or inserted, a generic T value parameter which represents the value of the cache item, and an optional TimeSpan expiresIn parameter which represents the expiration time of the cache item. If the cache item already exists, the method updates the value of the cache item with the specified key; otherwise, it inserts a new cache item with the specified key and value. The method returns a Task<bool> representing an asynchronous operation that returns true if the operation succeeded; otherwise, false.
    /// </summary>
    /// <typeparam name="T">The type of the cache item value.</typeparam>
    /// <param name="key">A string that represents the unique key of the cache item.</param>
    /// <param name="value">The value of the cache item to be inserted or updated.</param>
    /// <param name="expiresIn">An optional TimeSpan parameter that specifies the expiration time of the cache item. If null, the default cache timeout value is used. If there is no default cache timeout value, a default of one minute is used.</param>
    /// <returns>A Task object representing an asynchronous operation that returns a boolean value indicating if the operation was successful or not.</returns>
    /// <exceptions>ArgumentNullException: Thrown if the key parameter is null or an empty string.</exceptions>
    public Task<bool> ReplaceAsync<T>(string key, T value, TimeSpan? expiresIn = null)
    {
        _ = _database ?? throw new InvalidOperationException("Redis client is not enabled");

        if (string.IsNullOrEmpty(key))
        {
            throw new ArgumentNullException(nameof(key), "Key cannot be null or empty.");
        }

        if (!expiresIn.HasValue)
        {
            if (_defaultCacheTimeout > TimeSpan.FromMilliseconds(0))
            {
                expiresIn = _defaultCacheTimeout;
            }
            else
            {
                expiresIn = TimeSpan.FromTicks(_dateTimeService.Now.AddMinutes(1).Ticks);
            }
        }

        return _database.StringSetAsync(key, JsonSerializer.Serialize(value), expiresIn, When.Always, CommandFlags.None);
    }

    public async Task<bool> ReplaceIfEqualsAsync<T>(string key, T value, T expected, TimeSpan? expiresIn = null)
    {
        _ = _database ?? throw new InvalidOperationException("Redis client is not enabled");

        if (string.IsNullOrEmpty(key))
        {
            throw new ArgumentNullException(nameof(key), "Key cannot be null or empty.");
        }

        RedisValue redisValue = JsonSerializer.Serialize(value);
        RedisValue expectedValue = JsonSerializer.Serialize(expected);
        RedisValue expires = expiresIn.HasValue ? (long)expiresIn.Value.TotalMilliseconds : string.Empty;

        var redisResult = await _database.ScriptEvaluateAsync(RedisScripts.ReplaceIfEqualScript, [(RedisKey)key], [redisValue, expectedValue, expires]);

        var result = (int)redisResult;

        return result > 0;
    }

    /// <summary>
    /// The SetExpirationAsync method sets an expiration time on a cache item with a specific key in Redis database asynchronously. It takes in a string key parameter which represents the unique identifier of the cache item, and a TimeSpan expiresIn parameter that specifies the amount of time for the cache item to be valid. If the value of expiresIn parameter is negative, the cache item will be removed from the cache. The method returns a Task<bool> object representing an asynchronous operation that returns true if the expiration time was set successfully; otherwise, false.
    /// </summary>
    /// <param name="key">A string that represents the unique key of the cache item.</param>
    /// <param name="expiresIn">A TimeSpan that specifies the amount of time for the cache item to be valid.</param>
    /// <returns>A Task object representing an asynchronous operation that returns true if the expiration time was set successfully; otherwise, false.</returns>
    /// <exceptions>ArgumentNullException: Thrown if the key parameter is null or an empty string.</exceptions>
    public Task<bool> SetExpirationAsync(string key, TimeSpan expiresIn)
    {
        _ = _database ?? throw new InvalidOperationException("Redis client is not enabled");

        if (string.IsNullOrEmpty(key))
        {
            throw new ArgumentNullException(nameof(key), "Key cannot be null or empty.");
        }

        if (expiresIn.Ticks < 0)
        {
            return RemoveAsync(key);
        }

        return _database.KeyExpireAsync(key, expiresIn);
    }

    public async Task<long> IncrementAsync(string key, TimeSpan? expiry = null, CancellationToken cancellationToken = default)
    {
        _ = _database ?? throw new InvalidOperationException("Redis client is not enabled");

        if (string.IsNullOrEmpty(key))
        {
            throw new ArgumentNullException(nameof(key), "Key cannot be null or empty.");
        }

        cancellationToken.ThrowIfCancellationRequested();

        RedisValue expires = expiry.HasValue && expiry.Value > TimeSpan.Zero ? (long)Math.Ceiling(expiry.Value.TotalMilliseconds) : string.Empty;

        try
        {
            var redisResult = await _database.ScriptEvaluateAsync(RedisScripts.IncrementWithExpiryScript, [(RedisKey)key], [expires]);

            return (long)redisResult;
        }
        catch (RedisException ex)
        {
            _logger.LogError(ex, "Redis INCR failed for key '{Key}' on client '{OptionsName}' (endpoint(s): {Endpoints}).", key, _optionsName, DescribeEndpoints());

            throw;
        }
    }

    public async Task<long> IncrementAsync(string key, long amount, TimeSpan? expiry = null, CancellationToken cancellationToken = default)
    {
        _ = _database ?? throw new InvalidOperationException("Redis client is not enabled");

        if (string.IsNullOrEmpty(key))
        {
            throw new ArgumentNullException(nameof(key), "Key cannot be null or empty.");
        }

        cancellationToken.ThrowIfCancellationRequested();

        RedisValue expires = expiry.HasValue && expiry.Value > TimeSpan.Zero ? (long)Math.Ceiling(expiry.Value.TotalMilliseconds) : string.Empty;

        try
        {
            var redisResult = await _database.ScriptEvaluateAsync(RedisScripts.IncrementByWithExpiryScript, [(RedisKey)key], [amount, expires]);

            return (long)redisResult;
        }
        catch (RedisException ex)
        {
            _logger.LogError(ex, "Redis INCRBY failed for key '{Key}' on client '{OptionsName}' (endpoint(s): {Endpoints}).", key, _optionsName, DescribeEndpoints());

            throw;
        }
    }

    public async Task<string?> GetRawAsync(string key)
    {
        _ = _database ?? throw new InvalidOperationException("Redis client is not enabled");

        var value = await _database.StringGetAsync(key, CommandFlags.PreferReplica);

        return value.HasValue ? value.ToString() : null;
    }

    public async Task<IDictionary<string, string>> GetServerInfoAsync()
    {
        _ = _connectionMultiplexer ?? throw new InvalidOperationException("Redis client is not enabled");

        var result = new Dictionary<string, string>();
        var endpoints = _connectionMultiplexer.GetEndPoints();

        foreach (var endpoint in endpoints)
        {
            var server = _connectionMultiplexer.GetServer(endpoint);

            if (server.IsReplica)
            {
                continue;
            }

            var sections = await server.InfoAsync();

            foreach (var section in sections)
            {
                foreach (var entry in section)
                {
                    result[entry.Key] = entry.Value;
                }
            }

            break;
        }

        return result;
    }

    public async Task<IEnumerable<string>> ScanKeysAsync(string pattern = "*")
    {
        _ = _connectionMultiplexer ?? throw new InvalidOperationException("Redis client is not enabled");
        _ = _database ?? throw new InvalidOperationException("Redis client is not enabled");

        var keys = new List<string>();
        var endpoints = _connectionMultiplexer.GetEndPoints();

        foreach (var endpoint in endpoints)
        {
            var server = _connectionMultiplexer.GetServer(endpoint);

            if (server.IsReplica)
            {
                continue;
            }

            await foreach (var key in server.KeysAsync(pattern: pattern, pageSize: 250))
            {
                keys.Add(key.ToString());
            }

            break;
        }

        return keys;
    }

    async Task<IReadOnlyList<string>> IRedisKeyAdmin.ScanKeysAsync(string pattern, int limit)
    {
        _ = _connectionMultiplexer ?? throw new InvalidOperationException("Redis client is not enabled");

        var keys = new List<string>();

        foreach (var endpoint in _connectionMultiplexer.GetEndPoints())
        {
            var server = _connectionMultiplexer.GetServer(endpoint);

            if (server.IsReplica)
            {
                continue;
            }

            await foreach (var key in server.KeysAsync(pattern: string.IsNullOrWhiteSpace(pattern) ? "*" : pattern, pageSize: 1000))
            {
                keys.Add(key.ToString());

                if (keys.Count >= limit)
                {
                    break;
                }
            }

            break;
        }

        return keys;
    }

    public async Task<IReadOnlyList<RedisKeySummary>> DescribeKeysAsync(IReadOnlyList<string> keys)
    {
        _ = _database ?? throw new InvalidOperationException("Redis client is not enabled");

        var batch = _database.CreateBatch();
        var typeTasks = keys.Select(key => batch.KeyTypeAsync(key)).ToList();
        var ttlTasks = keys.Select(key => batch.KeyTimeToLiveAsync(key)).ToList();

        batch.Execute();

        await Task.WhenAll(typeTasks.Cast<Task>().Concat(ttlTasks));

        var result = new List<RedisKeySummary>(keys.Count);

        for (var i = 0; i < keys.Count; i++)
        {
            var type = typeTasks[i].Result;

            if (type == RedisType.None)
            {
                continue;
            }

            result.Add(new RedisKeySummary
            {
                Key = keys[i],
                Type = ToTypeName(type),
                TtlSeconds = ToSeconds(ttlTasks[i].Result),
                Size = await GetSizeAsync(keys[i], type)
            });
        }

        return result;
    }

    public async Task<RedisKeyDetail?> GetKeyAsync(string key, int itemLimit)
    {
        _ = _database ?? throw new InvalidOperationException("Redis client is not enabled");

        var type = await _database.KeyTypeAsync(key);

        if (type == RedisType.None)
        {
            return null;
        }

        var ttl = ToSeconds(await _database.KeyTimeToLiveAsync(key));
        var size = await GetSizeAsync(key, type);
        string? value = null;
        var items = new List<RedisKeyItem>();

        switch (type)
        {
            case RedisType.String:
                value = await _database.StringGetAsync(key);
                break;
            case RedisType.Hash:
                await foreach (var entry in _database.HashScanAsync(key, pageSize: 250))
                {
                    items.Add(new RedisKeyItem { Field = entry.Name, Value = entry.Value });

                    if (items.Count >= itemLimit)
                    {
                        break;
                    }
                }

                break;
            case RedisType.List:
                items.AddRange((await _database.ListRangeAsync(key, 0, itemLimit - 1)).Select(v => new RedisKeyItem { Value = v }));
                break;
            case RedisType.Set:
                await foreach (var member in _database.SetScanAsync(key, pageSize: 250))
                {
                    items.Add(new RedisKeyItem { Value = member });

                    if (items.Count >= itemLimit)
                    {
                        break;
                    }
                }

                break;
            case RedisType.SortedSet:
                items.AddRange((await _database.SortedSetRangeByRankWithScoresAsync(key, 0, itemLimit - 1)).Select(e => new RedisKeyItem { Value = e.Element, Score = e.Score }));
                break;
        }

        return new RedisKeyDetail
        {
            Key = key,
            Type = ToTypeName(type),
            TtlSeconds = ttl,
            Size = size,
            Value = value,
            Items = items,
            Truncated = type != RedisType.String && size > items.Count
        };
    }

    public Task<bool> SetExpirationAsync(string key, TimeSpan? expiresIn)
    {
        _ = _database ?? throw new InvalidOperationException("Redis client is not enabled");

        return expiresIn is { } value ? _database.KeyExpireAsync(key, value) : _database.KeyPersistAsync(key);
    }

    public Task<bool> SetStringAsync(string key, string value)
    {
        _ = _database ?? throw new InvalidOperationException("Redis client is not enabled");

        return _database.StringSetAsync(key, value, null, true, When.Exists, CommandFlags.None);
    }

    public async Task<bool> SetHashFieldAsync(string key, string field, string value)
    {
        _ = _database ?? throw new InvalidOperationException("Redis client is not enabled");

        _ = await _database.HashSetAsync(key, field, value);

        return true;
    }

    public async Task<long> DeleteKeysAsync(IReadOnlyList<string> keys)
    {
        _ = _database ?? throw new InvalidOperationException("Redis client is not enabled");

        long deleted = 0;

        foreach (var chunk in keys.Where(k => !string.IsNullOrEmpty(k)).Chunk(500))
        {
            deleted += await _database.KeyDeleteAsync(chunk.Select(k => (RedisKey)k).ToArray());
        }

        return deleted;
    }

    private async Task<long?> GetSizeAsync(string key, RedisType type)
    {
        return type switch
        {
            RedisType.String => await _database!.StringLengthAsync(key),
            RedisType.Hash => await _database!.HashLengthAsync(key),
            RedisType.List => await _database!.ListLengthAsync(key),
            RedisType.Set => await _database!.SetLengthAsync(key),
            RedisType.SortedSet => await _database!.SortedSetLengthAsync(key),
            RedisType.Stream => await _database!.StreamLengthAsync(key),
            _ => null
        };
    }

    private static long? ToSeconds(TimeSpan? ttl)
    {
        return ttl is { } value ? (long)Math.Ceiling(value.TotalSeconds) : null;
    }

    private static string ToTypeName(RedisType type)
    {
        return type switch
        {
            RedisType.String => "string",
            RedisType.Hash => "hash",
            RedisType.List => "list",
            RedisType.Set => "set",
            RedisType.SortedSet => "zset",
            RedisType.Stream => "stream",
            _ => type.ToString().ToLowerInvariant()
        };
    }

    public void Dispose()
    {
        _connectionMultiplexer?.Dispose();
    }
}