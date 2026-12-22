using BiUM.Core.Common.Utils;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using System;

namespace BiUM.Infrastructure.Persistence.ValueConverters;

public sealed class UtcDateTimeValueConverter : ValueConverter<DateTime, DateTime>
{
    public UtcDateTimeValueConverter()
        : base(
            v => UserTimeZone.AsUtc(v),
            v => DateTime.SpecifyKind(v, DateTimeKind.Utc))
    {
    }
}