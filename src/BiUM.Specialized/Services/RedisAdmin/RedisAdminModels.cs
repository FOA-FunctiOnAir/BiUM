using BiUM.Contract.Models.MessageBroker;
using System.Collections.Generic;

namespace BiUM.Specialized.Services.RedisAdmin;

public sealed class RedisAdminOptions
{
    public bool Enabled { get; set; } = true;

    public List<string> ProtectedPatterns { get; } =
    [
        "biapp:authentication:revoked-login:*",
        "bium:lock:*",
        "bium:bolt-push:*",
        "bium:bolt-status:*",
        "bium:license-exceeded:*",
        "biapp:subscription:quota:*",
        "biapp:subscription:quota-user:*",
        "biapp:authentication:app-mau:*",
        "biapp:aiassistant:run:*",
        "biapp:aiassistant:waiting-run:*",
        "biapp:aiassistant:user-token:*",
        "biapp:aiassistant:conversation:*",
        "biapp:aiassistant:knowledge-indexer-lock",
        "biapp:aiassistant:query-learning-lock",
        "biapp:messaging:ai-response:*",
        "biapp:gateway:captcha:used:*"
    ];
}

public record RedisKeysQuery : IBaseQuery
{
    public string? Pattern { get; init; }

    public string? Q { get; init; }

    public Dictionary<string, string>? Filters { get; init; }

    public string? SortBy { get; init; }

    public SortDirection? SortDirection { get; init; }

    public int? PageStart { get; init; }

    public int? PageSize { get; init; }
}

public class RedisKeyDto
{
    public required string Key { get; set; }

    public required string Type { get; set; }

    public long? TtlSeconds { get; set; }

    public long? Size { get; set; }

    public bool Protected { get; set; }
}

public class RedisKeyDetailDto : RedisKeyDto
{
    public string? Value { get; set; }

    public IReadOnlyList<RedisKeyItemDto> Items { get; set; } = [];

    public string? ItemsJson { get; set; }

    public bool Truncated { get; set; }
}

public class RedisKeyItemDto
{
    public string? Field { get; set; }

    public string? Value { get; set; }

    public double? Score { get; set; }
}

public class RedisDeletePreviewDto
{
    public required string Pattern { get; set; }

    public int Count { get; set; }

    public int ProtectedCount { get; set; }

    public bool LimitReached { get; set; }

    public IReadOnlyList<string> Sample { get; set; } = [];

    public string? SampleText { get; set; }
}

public class RedisDeleteResultDto
{
    public long Deleted { get; set; }

    public int Skipped { get; set; }
}

public sealed class RedisKeyCommand
{
    public string? Key { get; set; }
}

public sealed class RedisKeyTtlCommand
{
    public string? Key { get; set; }

    public long? TtlSeconds { get; set; }
}

public sealed class RedisKeyValueCommand
{
    public string? Key { get; set; }

    public string? Field { get; set; }

    public string? Value { get; set; }
}

public sealed class RedisPatternCommand
{
    public string? Pattern { get; set; }
}