using BiUM.Contract.Models;
using System;

namespace BiUM.Core.Authorization;

public static class CorrelationContextAccessorExtensions
{
    public static IDisposable BeginScope(this ICorrelationContextAccessor accessor, CorrelationContext? correlationContext)
    {
        ArgumentNullException.ThrowIfNull(accessor);

        var previous = accessor.CorrelationContext;

        accessor.CorrelationContext = correlationContext;

        return new CorrelationContextRestorer(accessor, previous);
    }

    public static IDisposable BeginTenantScope(this ICorrelationContextAccessor accessor, Guid tenantId, Guid? applicationId = null)
    {
        ArgumentNullException.ThrowIfNull(accessor);

        var current = accessor.CorrelationContext ?? CorrelationContext.Empty.WithCorrelationId(Guid.NewGuid());

        return accessor.BeginScope(current.WithTenant(tenantId, applicationId));
    }

    private sealed class CorrelationContextRestorer : IDisposable
    {
        private readonly ICorrelationContextAccessor _accessor;
        private readonly CorrelationContext? _previous;
        private bool _disposed;

        public CorrelationContextRestorer(ICorrelationContextAccessor accessor, CorrelationContext? previous)
        {
            _accessor = accessor;
            _previous = previous;
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;

            _accessor.CorrelationContext = _previous;
        }
    }
}