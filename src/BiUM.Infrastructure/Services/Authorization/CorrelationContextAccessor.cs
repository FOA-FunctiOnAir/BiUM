using BiUM.Contract.Models;
using BiUM.Core.Authorization;
using System.Threading;

namespace BiUM.Infrastructure.Services.Authorization;

public sealed class CorrelationContextAccessor : ICorrelationContextAccessor
{
    private static readonly AsyncLocal<CorrelationContextHolder> CorrelationContextCurrent = new();

    public CorrelationContext? CorrelationContext
    {
        get => CorrelationContextCurrent.Value?.Context;
        set
        {
            if (value is null)
            {
                CorrelationContextCurrent.Value?.Context = null;

                return;
            }

            CorrelationContextCurrent.Value = new CorrelationContextHolder { Context = value };
        }
    }

    private sealed class CorrelationContextHolder
    {
        public CorrelationContext? Context;
    }
}