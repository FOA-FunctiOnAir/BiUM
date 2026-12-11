using BiUM.Core.Authorization;
using BiUM.Core.Common.Configs;
using BiUM.Core.Constants;
using BiUM.Core.MessageBroker.Events;
using BiUM.Core.MessageBroker.RabbitMQ;
using BiUM.Core.Observability;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System;
using System.Diagnostics;
using System.Threading.Tasks;

namespace BiUM.Infrastructure.Middlewares;

public class ServiceCallMetricsMiddleware
{
    private const string GrpcContentType = "application/grpc";
    private const string GrpcStatusKey = "grpc-status";

    private readonly BiAppOptions? _biAppOptions;
    private readonly RequestDelegate _next;
    private readonly IRabbitMQClient? _rabbitMQClient;
    private readonly ILogger<ServiceCallMetricsMiddleware> _logger;

    public ServiceCallMetricsMiddleware(
        RequestDelegate next,
        IRabbitMQClient? rabbitMQClient,
        IOptions<BiAppOptions>? biAppOptions,
        ILogger<ServiceCallMetricsMiddleware> logger)
    {
        _biAppOptions = biAppOptions?.Value;
        _next = next;
        _rabbitMQClient = rabbitMQClient;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context, ICorrelationContextProvider correlationContextProvider)
    {
        if (_rabbitMQClient is null || _biAppOptions is null || ShouldIgnoreRequest(context))
        {
            await _next.Invoke(context);

            return;
        }

        var stopwatch = Stopwatch.StartNew();
        var exceptionThrown = false;

        try
        {
            await _next(context);
        }
        catch (Exception)
        {
            exceptionThrown = true;

            throw;
        }
        finally
        {
            stopwatch.Stop();

            PublishServiceCalledEvent(context, correlationContextProvider, _rabbitMQClient, _biAppOptions, stopwatch.ElapsedMilliseconds, exceptionThrown);
        }
    }

    private void PublishServiceCalledEvent(
        HttpContext context,
        ICorrelationContextProvider correlationContextProvider,
        IRabbitMQClient rabbitMQClient,
        BiAppOptions biAppOptions,
        long elapsedMilliseconds,
        bool exceptionThrown)
    {
        try
        {
            if (IsMetricDisabled(context) || IsHubEndpoint(context))
            {
                return;
            }

            var correlationContext = correlationContextProvider.Get();
            var statusCode = exceptionThrown ? StatusCodes.Status500InternalServerError : context.Response.StatusCode;

            var serviceCalledEvent = new ServiceCalledEvent
            {
                ApplicationId = correlationContext?.ApplicationId ?? Guid.Empty,
                TenantId = correlationContext?.TenantId,
                UserId = correlationContext?.User?.Id,
                ApplicationClientId = correlationContext?.ClientId,
                MicroserviceId = ReadGuidHeader(context, HeaderKeys.MicroserviceId),
                ServiceId = ReadGuidHeader(context, HeaderKeys.ServiceId),
                ServiceName = FormatServiceName(biAppOptions.Domain),
                Endpoint = context.Request.Path.Value ?? string.Empty,
                QueryString = context.Request.QueryString.HasValue ? context.Request.QueryString.Value : null,
                HttpMethod = context.Request.Method,
                StatusCode = statusCode,
                ExecutionTimeMs = elapsedMilliseconds,
                Success = IsSuccess(context, statusCode, exceptionThrown)
            };

            _ = SafePublishAsync(rabbitMQClient.PublishAsync(serviceCalledEvent));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to build ServiceCalledEvent for {Path}", context.Request.Path);
        }
    }

    private async Task SafePublishAsync(Task publishTask)
    {
        try
        {
            await publishTask;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Background publish failed for ServiceCalledEvent");
        }
    }

    internal static bool IsMetricDisabled(HttpContext context)
    {
        return context.GetEndpoint()?.Metadata.GetMetadata<ServiceCallMetricAttribute>()?.Enabled == false;
    }

    internal static bool IsHubEndpoint(HttpContext context)
    {
        return context.GetEndpoint()?.Metadata.GetMetadata<HubMetadata>() is not null || IsHubPath(context.Request.Path.Value);
    }

    internal static bool IsHubPath(string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return false;
        }

        return path.Contains("/hubs/", StringComparison.OrdinalIgnoreCase) ||
               path.EndsWith("/hubs", StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsSuccess(HttpContext context, int statusCode, bool exceptionThrown)
    {
        if (exceptionThrown || statusCode >= StatusCodes.Status400BadRequest)
        {
            return false;
        }

        if (IsItemSet(context, HttpContextItemKeys.TransactionRollbackRequested) || IsItemSet(context, HttpContextItemKeys.ApiResponseFailed))
        {
            return false;
        }

        if (IsGrpcRequest(context))
        {
            var grpcStatus = GetGrpcStatus(context);

            return string.IsNullOrEmpty(grpcStatus) || grpcStatus == "0";
        }

        return true;
    }

    private static bool IsItemSet(HttpContext context, string key)
    {
        return context.Items.TryGetValue(key, out var value) && value is true;
    }

    internal static bool IsGrpcRequest(HttpContext context)
    {
        var contentType = context.Request.ContentType;

        return !string.IsNullOrEmpty(contentType) && contentType.StartsWith(GrpcContentType, StringComparison.OrdinalIgnoreCase);
    }

    private static string? GetGrpcStatus(HttpContext context)
    {
        var trailers = context.Features.Get<IHttpResponseTrailersFeature>()?.Trailers;

        if (trailers is not null && trailers.TryGetValue(GrpcStatusKey, out var trailerValue) && !string.IsNullOrEmpty(trailerValue))
        {
            return trailerValue.ToString();
        }

        return context.Response.Headers.TryGetValue(GrpcStatusKey, out var headerValue) ? headerValue.ToString() : null;
    }

    internal static Guid? ReadGuidHeader(HttpContext context, string headerName)
    {
        if (!context.Request.Headers.TryGetValue(headerName, out var value))
        {
            return null;
        }

        return Guid.TryParse(value.ToString(), out var id) && id != Guid.Empty ? id : null;
    }

    private static bool ShouldIgnoreRequest(HttpContext context)
    {
        var path = context.Request.Path.Value ?? string.Empty;

        return path.StartsWith("/health", StringComparison.OrdinalIgnoreCase) ||
               path.StartsWith("/swagger", StringComparison.OrdinalIgnoreCase) ||
               path.StartsWith("/version", StringComparison.OrdinalIgnoreCase) ||
               path.StartsWith("/index.html", StringComparison.OrdinalIgnoreCase) ||
               path.StartsWith("/favicon.ico", StringComparison.OrdinalIgnoreCase) ||
               IsHubPath(path);
    }

    private static string FormatServiceName(string serviceName)
    {
        if (string.IsNullOrEmpty(serviceName))
        {
            return "Unknown";
        }

        return serviceName.StartsWith("BiApp.", StringComparison.OrdinalIgnoreCase) ? serviceName : $"BiApp.{serviceName}";
    }
}