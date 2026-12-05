using BiUM.Contract.Models;
using BiUM.Core.Constants;
using Microsoft.AspNetCore.Http;
using System.Diagnostics.CodeAnalysis;

namespace BiUM.Infrastructure.Middlewares;

internal static class CorrelationContextPassthrough
{
    public static bool TryGetHeader(HttpContext? httpContext, CorrelationContext? currentContext, [NotNullWhen(true)] out string? header)
    {
        header = null;

        if (httpContext is null)
        {
            return false;
        }

        if (!httpContext.Items.TryGetValue(CorrelationContextHttpItems.PassthroughHeader, out var headerObj) ||
            headerObj is not string passthroughHeader ||
            string.IsNullOrEmpty(passthroughHeader))
        {
            return false;
        }

        if (currentContext is not null &&
            (!httpContext.Items.TryGetValue(CorrelationContextHttpItems.PassthroughContext, out var contextObj) ||
             !ReferenceEquals(contextObj, currentContext)))
        {
            return false;
        }

        header = passthroughHeader;

        return true;
    }
}