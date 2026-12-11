using BiUM.Core.Licensing;
using BiUM.Infrastructure.Common.Licensing;
using BiUM.Specialized.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Specialized.Common.API;

public static class LicenseApiResults
{
    public static async Task<ObjectResult> CreateAsync(LicenseCheckResult result, ITranslationService? translationService, CancellationToken cancellationToken)
    {
        var code = string.IsNullOrWhiteSpace(result.MessageCode) ? LicenseMessageCodes.LimitExceeded : result.MessageCode;

        string? message = null;

        if (translationService is not null)
        {
            message = await translationService.GetValueAsync(code, cancellationToken);
        }

        return new ObjectResult(LicenseApiResponse.Create(result, message))
        {
            StatusCode = StatusCodes.Status402PaymentRequired
        };
    }
}