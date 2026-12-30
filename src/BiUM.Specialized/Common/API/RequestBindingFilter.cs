using BiUM.Contract.Enums;
using BiUM.Contract.Models.Api;
using BiUM.Core.Common.Configs;
using BiUM.Core.Constants;
using BiUM.Specialized.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;

namespace BiUM.Specialized.Common.API;

public sealed class RequestBindingFilter : IAsyncActionFilter
{
    public const int FilterOrder = -2000;
    public const string MessageCode = "request_invalid";
    public const string HandledKey = "__BiUM.RequestBindingFailed";

    private const string DefaultMessage = "The request could not be processed. Please try again later; if the problem persists, contact support.";

    private static readonly string[] _toleratedValues = ["null", "undefined"];

    private readonly ILogger<RequestBindingFilter> _logger;
    private readonly bool _showDetails;

    public RequestBindingFilter(ILogger<RequestBindingFilter> logger, IOptions<BiAppOptions> appOptions, IHostEnvironment hostEnvironment)
    {
        _logger = logger;
        _showDetails = hostEnvironment.IsDevelopment() || appOptions.Value.Environment is BiAppEnvironments.Development or BiAppEnvironments.PreDevelopment;
    }

    internal static void Register(MvcOptions options)
    {
        RequestBindingMessages.Configure(options.ModelBindingMessageProvider);

        options.Filters.Add<RequestBindingFilter>(FilterOrder);
    }

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var failures = new List<RequestBindingFailure>();

        CollectBodyFailures(context, failures);
        CollectConversionFailures(context.ModelState, failures);

        if (failures.Count == 0)
        {
            await next();

            return;
        }

        var request = context.HttpContext.Request;
        var details = string.Join(" | ", failures.Select(failure => failure.ToString()));

        _logger.LogError(
            "Request binding failed for {Method} {Path} (content type {ContentType}, content length {ContentLength}): {BindingErrors}",
            request.Method,
            request.Path.Value,
            request.ContentType,
            request.ContentLength,
            details);

        context.HttpContext.Items[HandledKey] = true;
        context.Result = await CreateResultAsync(context.HttpContext, details);
    }

    private static void CollectBodyFailures(ActionExecutingContext context, List<RequestBindingFailure> failures)
    {
        foreach (var parameter in context.ActionDescriptor.Parameters)
        {
            if (parameter.BindingInfo?.BindingSource != BindingSource.Body)
            {
                continue;
            }

            context.ActionArguments.TryGetValue(parameter.Name, out var value);

            if (value is not null && value is not JsonElement { ValueKind: JsonValueKind.Undefined })
            {
                continue;
            }

            if (HasBody(context.HttpContext.Request))
            {
                var errors = context.ModelState
                    .Where(entry => entry.Value is { Errors.Count: > 0 })
                    .SelectMany(entry => entry.Value!.Errors.Select(error => new RequestBindingFailure(parameter.Name, entry.Key, DescribeError(error))))
                    .Where(failure => !RequestBindingMessages.TryGetConversionError(failure.Message, out _))
                    .ToList();

                if (errors.Count == 0)
                {
                    errors.Add(new RequestBindingFailure(parameter.Name, string.Empty, "The request body could not be read."));
                }

                failures.AddRange(errors);

                continue;
            }

            if (!IsBodyOptional(parameter))
            {
                failures.Add(new RequestBindingFailure(parameter.Name, string.Empty, "A non-empty request body is required."));
            }
        }
    }

    private static void CollectConversionFailures(ModelStateDictionary modelState, List<RequestBindingFailure> failures)
    {
        foreach (var (key, entry) in modelState)
        {
            if (entry.Errors.Count == 0 || IsTolerated(entry.AttemptedValue))
            {
                continue;
            }

            foreach (var error in entry.Errors)
            {
                if (RequestBindingMessages.TryGetConversionError(error.ErrorMessage, out var text))
                {
                    failures.Add(new RequestBindingFailure(null, key, text));
                }
            }
        }
    }

    private static bool HasBody(HttpRequest request)
    {
        var bodyDetection = request.HttpContext.Features.Get<IHttpRequestBodyDetectionFeature>();

        if (bodyDetection is not null)
        {
            return bodyDetection.CanHaveBody && request.ContentLength is not 0;
        }

        return request.ContentLength > 0;
    }

    private static bool IsBodyOptional(ParameterDescriptor parameter)
    {
        if (parameter.BindingInfo?.EmptyBodyBehavior == EmptyBodyBehavior.Allow || parameter.ParameterType.IsValueType)
        {
            return true;
        }

        if (parameter is not ControllerParameterDescriptor { ParameterInfo: var parameterInfo })
        {
            return false;
        }

        if (parameterInfo.HasDefaultValue)
        {
            return true;
        }

        return new NullabilityInfoContext().Create(parameterInfo).WriteState == NullabilityState.Nullable;
    }

    private static bool IsTolerated(string? attemptedValue)
    {
        if (string.IsNullOrWhiteSpace(attemptedValue))
        {
            return true;
        }

        var value = attemptedValue.Trim();

        return _toleratedValues.Any(tolerated => string.Equals(value, tolerated, StringComparison.OrdinalIgnoreCase));
    }

    private static string DescribeError(ModelError error)
    {
        if (!string.IsNullOrEmpty(error.ErrorMessage))
        {
            return error.ErrorMessage;
        }

        return error.Exception is null ? "Unknown binding error." : $"{error.Exception.GetType().Name}: {error.Exception.Message}";
    }

    private async Task<ObjectResult> CreateResultAsync(HttpContext httpContext, string details)
    {
        var translationService = httpContext.RequestServices.GetService<ITranslationService>();
        string? message = null;

        if (translationService is not null)
        {
            message = await translationService.GetValueAsync(MessageCode, httpContext.RequestAborted);
        }

        var response = new ApiResponse();

        response.AddMessage(new ResponseMessage
        {
            Code = MessageCode,
            Message = string.IsNullOrWhiteSpace(message) ? DefaultMessage : message,
            Exception = _showDetails ? details : null,
            Severity = MessageSeverity.Error
        });

        return new ObjectResult(response)
        {
            StatusCode = StatusCodes.Status400BadRequest
        };
    }

    private sealed record RequestBindingFailure(string? Parameter, string Key, string Message)
    {
        public override string ToString()
        {
            if (string.IsNullOrEmpty(Key))
            {
                return $"{Parameter ?? "request"}: {Message}";
            }

            return Parameter is null ? $"{Key}: {Message}" : $"{Parameter} {Key}: {Message}";
        }
    }
}