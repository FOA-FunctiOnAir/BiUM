using BiUM.Core.Licensing;
using BiUM.Specialized.Services;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.DependencyInjection;
using System.Threading.Tasks;

namespace BiUM.Specialized.Common.API;

public sealed class LicenseExceptionFilter : IAsyncExceptionFilter
{
    public async Task OnExceptionAsync(ExceptionContext context)
    {
        if (context.ExceptionHandled || context.Exception is not LicenseException licenseException)
        {
            return;
        }

        var translationService = context.HttpContext.RequestServices.GetService<ITranslationService>();

        context.Result = await LicenseApiResults.CreateAsync(licenseException.Result, translationService, context.HttpContext.RequestAborted);
        context.HttpContext.Items[ApiResponseTransactionRollbackFilter.RollbackRequestedKey] = true;
        context.ExceptionHandled = true;
    }
}