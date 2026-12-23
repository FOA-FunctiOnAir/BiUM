using System;

namespace BiUM.Specialized.Services.DynamicApi;

internal static class DynamicApiCacheKeyHelper
{
    internal static string Build(Guid dynamicApiId, Guid? tenantId, string key) =>
        $"{dynamicApiId}-{tenantId ?? Guid.Empty}-{key}";
}