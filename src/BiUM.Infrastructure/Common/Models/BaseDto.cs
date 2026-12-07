using BiUM.Core.Mapping;
using System;

namespace BiUM.Infrastructure.Common.Models;

public class BaseDto
{
    public Guid Id { get; set; }
    public Guid CorrelationId { get; set; }
    public bool Active { get; set; }
    public DateOnly Created { get; set; }
    public TimeOnly CreatedTime { get; set; }
    [IgnoreMap]
    public DateTimeOffset? CreatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public DateOnly? Updated { get; set; }
    public TimeOnly? UpdatedTime { get; set; }
    [IgnoreMap]
    public DateTimeOffset? UpdatedAt { get; set; }
    public Guid? UpdatedBy { get; set; }
    public bool Test { get; set; }
}