using BiUM.Contract.Enums;
using BiUM.Contract.Models.Api;
using BiUM.Core.Common.Configs;
using BiUM.Core.Constants;
using Grpc.Core;
using MagicOnion;
using MagicOnion.Server;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using System.Reflection;
using System.Threading.Tasks;

namespace BiUM.Infrastructure.MagicOnion.Filters.Server;

[SuppressMessage("Design", "CA1019: Define accessors for attribute arguments", Justification = "Dependencies are injected via constructor")]
public class GlobalApiResponseFilter : MagicOnionFilterAttribute
{
    private const string UnhandledExceptionOccurred = "An unhandled exception occurred";

    private static readonly ConcurrentDictionary<MethodInfo, Func<ServiceContext, Exception, bool, object>?> _responseFactoryCache = new();

    private readonly ILogger<GlobalApiResponseFilter> _logger;

    private readonly bool _isNotProductionLike;

    public GlobalApiResponseFilter(
        IHostEnvironment environment,
        IOptions<BiAppOptions> appOptionsAccessor,
        ILogger<GlobalApiResponseFilter> logger)
    {
        _logger = logger;

        _isNotProductionLike =
            environment.IsDevelopment() ||
            appOptionsAccessor.Value is not { Environment: BiAppEnvironments.Production or BiAppEnvironments.Sandbox or "Staging" or "QA" };

        Order = 0;
    }

    public override async ValueTask Invoke(ServiceContext context, Func<ServiceContext, ValueTask> next)
    {
        try
        {
            await next.Invoke(context);
        }
        catch (Exception ex)
        {
            if (ex is OperationCanceledException)
            {
                _logger.LogWarning(ex, "A gRPC request was canceled. Method: {Method}.", context.MethodInfo.Name);
            }
            else
            {
                _logger.LogError(ex, "An unhandled exception occurred while processing gRPC request. Method: {Method}.", context.MethodInfo.Name);
            }

            var responseFactory = _responseFactoryCache.GetOrAdd(context.MethodInfo, CreateResponseFactory);

            if (responseFactory is not null)
            {
                var response = responseFactory.Invoke(context, ex, _isNotProductionLike);

                context.SetRawResponse(response);
            }
            else
            {
                throw;
            }
        }

        MarkFailedApiResponse(context);
    }

    private static void MarkFailedApiResponse(ServiceContext context)
    {
        if (context.GetRawResponse() is not ApiResponse { Success: false } response)
        {
            return;
        }

        MarkFailedApiResponse(context.CallContext.GetHttpContext(), response);
    }

    internal static void MarkFailedApiResponse(HttpContext? httpContext, object? response)
    {
        if (httpContext is null || response is not ApiResponse { Success: false })
        {
            return;
        }

        httpContext.Items[HttpContextItemKeys.ApiResponseFailed] = true;
    }

    private static Func<ServiceContext, Exception, bool, object>? CreateResponseFactory(MethodInfo methodInfo)
    {
        var returnType = methodInfo.ReturnType;

        if (!returnType.IsGenericType || returnType.GetGenericTypeDefinition() != typeof(UnaryResult<>))
        {
            return null;
        }

        var responseType = returnType.GetGenericArguments()[0];

        if (!typeof(ApiResponse).IsAssignableFrom(responseType))
        {
            return null;
        }

        // Compile a constructor delegate once per response type — avoids Activator.CreateInstance
        // overhead on every exception path invocation.
        var ctor = responseType.GetConstructor(Type.EmptyTypes)
            ?? throw new InvalidOperationException($"Response type '{responseType.Name}' must have a public parameterless constructor.");
        var factory = Expression.Lambda<Func<ApiResponse>>(
            Expression.Convert(Expression.New(ctor), typeof(ApiResponse))).Compile();

        return (context, exception, isNotProductionLike) =>
        {
            var responseInstance = factory();

            SetStatusCode(context, StatusCode.OK, string.Empty);

            if (isNotProductionLike)
            {
                responseInstance.AddMessage(new ResponseMessage()
                {
                    Code = GetCode(exception),
                    Message = exception.Message,
                    Exception = exception.ToString(),
                    Severity = MessageSeverity.Error
                });
            }
            else
            {
                responseInstance.AddMessage(new ResponseMessage()
                {
                    Code = GetCode(exception),
                    Message = UnhandledExceptionOccurred,
                    Exception = exception.Message,
                    Severity = MessageSeverity.Error
                });
            }

            return responseInstance;
        };
    }

    private static string GetCode(Exception exception)
    {
        var type = exception.GetType().Name;

        if (type.EndsWith(nameof(Exception), StringComparison.Ordinal))
        {
            type = type.Remove(type.Length - nameof(Exception).Length);
        }

        return type.ToSnakeCase();
    }
}