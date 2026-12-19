using System;
using System.Collections.Generic;

namespace BiUM.Bolt.Services;

public static class BoltJobStatuses
{
    public const string Running = "Running";
    public const string Completed = "Completed";
    public const string CompletedWithErrors = "CompletedWithErrors";
    public const string Failed = "Failed";
}

public static class BoltEqualizeTriggers
{
    public const string Startup = "Startup";
    public const string Manual = "Manual";
}

public static class BoltCompareKinds
{
    public const string New = "New";
    public const string Changed = "Changed";
    public const string Deleted = "Deleted";
    public const string BoltOnly = "BoltOnly";
    public const string Error = "Error";
}

public sealed class BoltEqualizeResult
{
    public int PendingGroups { get; init; }

    public int AppliedGroups { get; init; }

    public int AppliedRows { get; init; }

    public long ClearedKeys { get; init; }

    public string? Error { get; init; }
}

public sealed class BoltPendingInfo
{
    public int PendingGroups { get; init; }

    public int PendingTransactions { get; init; }

    public DateTime? LastAppliedTransactionAt { get; init; }

    public string? LastError { get; init; }
}

public sealed class BoltEqualizeRunDto
{
    public Guid Id { get; init; }

    public required string Trigger { get; init; }

    public required string Status { get; set; }

    public DateTime StartedAt { get; init; }

    public DateTime? FinishedAt { get; set; }

    public int PendingGroups { get; set; }

    public int AppliedGroups { get; set; }

    public long ClearedKeys { get; set; }

    public string? Error { get; set; }
}

public sealed class BoltEqualizeStatusDto
{
    public int PendingGroups { get; init; }

    public int PendingTransactions { get; init; }

    public DateTime? LastAppliedTransactionAt { get; init; }

    public string? LastError { get; init; }

    public BoltEqualizeRunDto? LastRun { get; init; }
}

public sealed class BoltCompareJobDto
{
    public Guid Id { get; init; }

    public required string Status { get; set; }

    public DateTime StartedAt { get; init; }

    public DateTime? FinishedAt { get; set; }

    public string? CurrentSource { get; set; }

    public int Total { get; set; }

    public int Processed { get; set; }

    public int DifferenceCount { get; set; }

    public int ErrorCount { get; set; }

    public string? Error { get; set; }
}

public sealed class BoltCompareEntryDto
{
    public int Order { get; init; }

    public required string Table { get; init; }

    public Guid RowId { get; init; }

    public required string Kind { get; init; }

    public bool Dependency { get; init; }

    public IReadOnlyList<BoltCompareColumnDto> Columns { get; init; } = [];
}

public sealed class BoltCompareColumnDto
{
    public required string Name { get; init; }

    public string? DevValue { get; init; }

    public string? BoltValue { get; init; }
}

public sealed class BoltCompareItemDto
{
    public required string Key { get; init; }

    public required string Source { get; init; }

    public int SourceOrder { get; init; }

    public Guid RootId { get; init; }

    public string? RootName { get; init; }

    public string? RootTable { get; init; }

    public required string Kind { get; init; }

    public string? Tables { get; init; }

    public int ChangeCount { get; init; }

    public int DependencyCount { get; init; }

    public bool Truncated { get; init; }

    public string? Error { get; init; }

    public IReadOnlyList<BoltCompareEntryDto> Entries { get; init; } = [];
}

public sealed class BoltServiceStatusDto
{
    public required string ServiceKey { get; init; }

    public BoltBulkPushJobDto? Push { get; init; }

    public BoltCompareJobDto? Compare { get; init; }

    public BoltEqualizeRunDto? Equalize { get; init; }
}