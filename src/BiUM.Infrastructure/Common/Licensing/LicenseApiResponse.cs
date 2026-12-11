using BiUM.Contract.Enums;
using BiUM.Contract.Models.Api;
using BiUM.Core.Licensing;

namespace BiUM.Infrastructure.Common.Licensing;

public static class LicenseApiResponse
{
    public static ApiResponse<LicenseCheckResult> Create(LicenseCheckResult result, string? message = null)
    {
        var code = string.IsNullOrWhiteSpace(result.MessageCode) ? LicenseMessageCodes.LimitExceeded : result.MessageCode;

        var response = new ApiResponse<LicenseCheckResult>(new LicenseCheckResult
        {
            Allowed = false,
            FeatureCode = result.FeatureCode,
            Limit = result.Limit,
            Used = result.Used,
            MessageCode = code
        });

        response.AddMessage(new ResponseMessage
        {
            Code = code,
            Message = string.IsNullOrWhiteSpace(message) ? code : message,
            Severity = MessageSeverity.Error
        });

        return response;
    }
}