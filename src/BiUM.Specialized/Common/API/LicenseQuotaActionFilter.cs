using BiUM.Contract.Models.Api;
using BiUM.Core.Licensing;
using BiUM.Specialized.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Concurrent;
using System.Reflection;
using System.Threading.Tasks;

namespace BiUM.Specialized.Common.API;

public sealed class LicenseQuotaActionFilter : IAsyncActionFilter
{
    private static readonly ConcurrentDictionary<MethodInfo, LicenseQuotaAttribute[]> AttributeCache = new();

    public static LicenseQuotaAttribute[] GetQuotaAttributes(ControllerActionDescriptor descriptor)
    {
        return AttributeCache.GetOrAdd(descriptor.MethodInfo, _ =>
            [
                .. descriptor.ControllerTypeInfo.GetCustomAttributes<LicenseQuotaAttribute>(inherit: true),
                .. descriptor.MethodInfo.GetCustomAttributes<LicenseQuotaAttribute>(inherit: true)
            ]);
    }

    public static bool IsSuccessful(ActionExecutedContext executedContext)
    {
        if (executedContext.Exception is not null && !executedContext.ExceptionHandled)
        {
            return false;
        }

        return executedContext.Result is ObjectResult { Value: ApiResponse response } objectResult
            && response.Success
            && (objectResult.StatusCode is null || objectResult.StatusCode < 400);
    }

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        if (context.ActionDescriptor is not ControllerActionDescriptor descriptor)
        {
            await next();

            return;
        }

        var attributes = GetQuotaAttributes(descriptor);

        if (attributes.Length == 0)
        {
            await next();

            return;
        }

        var services = context.HttpContext.RequestServices;
        var licenseService = services.GetService<ILicenseService>();

        if (licenseService is null)
        {
            await next();

            return;
        }

        var cancellationToken = context.HttpContext.RequestAborted;

        foreach (var attribute in attributes)
        {
            var result = await licenseService.CheckQuotaAsync(attribute.FeatureCode, attribute.Amount, attribute.Scope, cancellationToken);

            if (!result.Allowed)
            {
                context.Result = await LicenseApiResults.CreateAsync(result, services.GetService<ITranslationService>(), cancellationToken);

                return;
            }
        }

        var executedContext = await next();

        if (!IsSuccessful(executedContext))
        {
            return;
        }

        foreach (var attribute in attributes)
        {
            try
            {
                await licenseService.ConsumeQuotaAsync(attribute.FeatureCode, attribute.Amount, attribute.Scope, cancellationToken);
            }
            catch (Exception ex)
            {
                services.GetService<ILogger<LicenseQuotaActionFilter>>()?.LogError(
                    ex,
                    "Licence quota {FeatureCode} could not be consumed for {Action}",
                    attribute.FeatureCode,
                    descriptor.DisplayName);
            }
        }
    }
}