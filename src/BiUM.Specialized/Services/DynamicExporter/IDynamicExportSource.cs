using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Specialized.Services.DynamicExporter;

public interface IDynamicExportSource
{
    string Key { get; }

    Task<DynamicExportDocument> BuildAsync(DynamicExportSourceContext context, CancellationToken cancellationToken);

    Task CompletedAsync(DynamicExportSourceContext context, bool succeeded, string? error, CancellationToken cancellationToken) => Task.CompletedTask;
}

public sealed class DynamicExportSourceContext
{
    public required Guid RequestId { get; init; }

    public required string Name { get; init; }

    public required string Format { get; init; }

    public string? Payload { get; init; }

    public required Guid TenantId { get; init; }

    public required Guid ApplicationId { get; init; }

    public required Guid UserId { get; init; }

    public required int MaxRows { get; init; }

    public required Func<CancellationToken, Task> KeepAliveAsync { get; init; }
}

public sealed class QueueSourceExportCommand
{
    public required string SourceKey { get; init; }

    public required string Name { get; init; }

    public string Format { get; init; } = DynamicExportFormats.Xlsx;

    public string? Payload { get; init; }

    public Guid? ApplicationId { get; init; }

    public Guid? TenantId { get; init; }
}

public sealed class DynamicExportClaimLostException : Exception
{
    public DynamicExportClaimLostException()
        : base("The export request is no longer claimed by this instance.")
    {
    }
}

public sealed class DynamicExportSourceException : Exception
{
    public DynamicExportSourceException(string messageCode)
        : base(messageCode)
    {
    }
}

public static class DynamicExportSources
{
    public const string Prefix = "source:";

    public static string Url(string key) => Prefix + key;

    public static bool TryGetKey(string? sourceUrl, out string key)
    {
        key = string.Empty;

        if (string.IsNullOrWhiteSpace(sourceUrl) || !sourceUrl.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        key = sourceUrl[Prefix.Length..].Trim();

        return key.Length > 0;
    }

    public static IServiceCollection AddDynamicExportSource<TSource>(this IServiceCollection services)
        where TSource : class, IDynamicExportSource
    {
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IDynamicExportSource, TSource>());

        return services;
    }
}