using System;

namespace BiUM.Specialized.Services.DynamicApi;

internal interface IDynamicApiRuntimeInternals
{
    Guid DynamicApiId { get; }

    string DatabaseType { get; }

    bool IsReadOnlyRequest { get; }

    int CommandTimeoutSeconds { get; }
}