using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace BiUM.Core.Caching.Redis;

public interface IRedisKeyAdmin
{
    Task<IReadOnlyList<string>> ScanKeysAsync(string pattern, int limit);
    Task<IReadOnlyList<RedisKeySummary>> DescribeKeysAsync(IReadOnlyList<string> keys);
    Task<RedisKeyDetail?> GetKeyAsync(string key, int itemLimit);
    Task<bool> SetExpirationAsync(string key, TimeSpan? expiresIn);
    Task<bool> SetStringAsync(string key, string value);
    Task<bool> SetHashFieldAsync(string key, string field, string value);
    Task<long> DeleteKeysAsync(IReadOnlyList<string> keys);
}

public sealed class RedisKeySummary
{
    public required string Key { get; init; }

    public required string Type { get; init; }

    public long? TtlSeconds { get; init; }

    public long? Size { get; init; }
}

public sealed class RedisKeyDetail
{
    public required string Key { get; init; }

    public required string Type { get; init; }

    public long? TtlSeconds { get; init; }

    public long? Size { get; init; }

    public string? Value { get; init; }

    public IReadOnlyList<RedisKeyItem> Items { get; init; } = [];

    public bool Truncated { get; init; }
}

public sealed class RedisKeyItem
{
    public string? Field { get; init; }

    public string? Value { get; init; }

    public double? Score { get; init; }
}