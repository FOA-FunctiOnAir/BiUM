using System;
using System.Collections.Generic;

namespace BiUM.Bolt.Services;

public sealed class BoltBulkPushJobDto
{
    public Guid Id { get; init; }

    public required string Status { get; init; }

    public DateTime StartedAt { get; init; }

    public DateTime? FinishedAt { get; init; }

    public string? CurrentSource { get; init; }

    public int Total { get; init; }

    public int Processed { get; init; }

    public int Failed { get; init; }

    public IReadOnlyList<string> Errors { get; init; } = [];
}