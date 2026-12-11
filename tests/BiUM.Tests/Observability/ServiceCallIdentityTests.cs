using BiUM.Contract.Models.Api;
using BiUM.Core.Constants;
using BiUM.Infrastructure.MagicOnion.Filters.Server;
using BiUM.Infrastructure.Services.HttpClients;
using BiUM.Specialized.Common.API;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace BiUM.Tests.Observability;

public sealed class ServiceCallIdentityTests
{
    [Fact]
    public void Internal_service_calls_carry_service_and_microservice_ids()
    {
        var serviceId = Guid.NewGuid();
        var microserviceId = Guid.NewGuid();
        var request = new HttpRequestMessage(HttpMethod.Get, "http://localhost/api/a/B/C");

        HttpClientService.AddServiceIdentityHeaders(request, serviceId, microserviceId);

        request.Headers.GetValues(HeaderKeys.ServiceId).Should().ContainSingle().Which.Should().Be(serviceId.ToString());
        request.Headers.GetValues(HeaderKeys.MicroserviceId).Should().ContainSingle().Which.Should().Be(microserviceId.ToString());
    }

    [Fact]
    public void Service_identity_headers_replace_existing_values_and_skip_empty_ids()
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "http://localhost/api/a/B/C");

        request.Headers.TryAddWithoutValidation(HeaderKeys.ServiceId, Guid.NewGuid().ToString());
        request.Headers.TryAddWithoutValidation(HeaderKeys.MicroserviceId, Guid.NewGuid().ToString());

        HttpClientService.AddServiceIdentityHeaders(request, Guid.Empty, Guid.Empty);

        request.Headers.Contains(HeaderKeys.ServiceId).Should().BeFalse();
        request.Headers.Contains(HeaderKeys.MicroserviceId).Should().BeFalse();
    }

    [Fact]
    public void Failed_grpc_api_response_is_marked_on_http_context()
    {
        var httpContext = new DefaultHttpContext();
        var response = new ApiResponse();

        response.AddMessage(new ResponseMessage { Code = "x", Message = "x", Severity = BiUM.Contract.Enums.MessageSeverity.Error });

        GlobalApiResponseFilter.MarkFailedApiResponse(httpContext, response);

        httpContext.Items[HttpContextItemKeys.ApiResponseFailed].Should().Be(true);
    }

    [Fact]
    public void Successful_or_non_api_grpc_responses_are_not_marked()
    {
        var httpContext = new DefaultHttpContext();

        GlobalApiResponseFilter.MarkFailedApiResponse(httpContext, new ApiResponse());
        GlobalApiResponseFilter.MarkFailedApiResponse(httpContext, "plain");
        GlobalApiResponseFilter.MarkFailedApiResponse(null, new ApiResponse());

        httpContext.Items.ContainsKey(HttpContextItemKeys.ApiResponseFailed).Should().BeFalse();
    }

    [Fact]
    public void Rollback_filter_uses_shared_item_key()
    {
        ApiResponseTransactionRollbackFilter.RollbackRequestedKey.Should().Be(HttpContextItemKeys.TransactionRollbackRequested);
    }
}