using BiUM.Contract.Enums;
using BiUM.Contract.Models.Api;
using BiUM.Core.Authorization;
using BiUM.Core.Caching.InMemory;
using BiUM.Core.Caching.Redis;
using BiUM.Core.Common.Configs;
using BiUM.Core.Constants;
using BiUM.Core.Serialization;
using BiUM.Infrastructure.Services.HttpClients;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using System.Net;
using System.Text;
using System.Text.Json;
using Xunit;

namespace BiUM.Tests.HttpClients;

public sealed class ExternalServiceErrorTests
{
    private const string ExternalUrl = "https://external.test/api/v2/job_templates/9/launch/";
    private const string ExternalPlainUrl = "https://external.test/v2/resources/";
    private const string UnauthorizedBody = """{"detail":"Authentication credentials were not provided."}""";

    private static readonly Guid ExternalServiceId = Guid.NewGuid();

    private sealed class StubHandler(HttpStatusCode status, string? body, string mediaType) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);

            if (request.RequestUri!.AbsolutePath == "/api/configuration/Service/GetService")
            {
                var service = $$"""{"value":{"id":"{{ExternalServiceId}}","microserviceId":"{{Guid.NewGuid()}}","microserviceRootPath":"configuration","type":"{{Ids.Parameter.ServiceType.Values.External}}","name":"Domain Ekleme Silme","url":"{{ExternalUrl}}","httpType":"{{Ids.Parameter.HttpType.Values.Post}}"},"messages":[],"success":true}""";

                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(service, Encoding.UTF8, "application/json")
                });
            }

            var response = new HttpResponseMessage(status);

            if (body is not null)
            {
                response.Content = new StringContent(body, Encoding.UTF8, mediaType);
            }

            return Task.FromResult(response);
        }
    }

    private sealed class StubFactory(StubHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name)
        {
            return new(handler, false);
        }
    }

    private sealed class CapturingLogger : ILogger<HttpClientService>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
        {
            return null;
        }

        public bool IsEnabled(LogLevel logLevel)
        {
            return true;
        }

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            Entries.Add((logLevel, formatter(state, exception)));
        }
    }

    private static (HttpClientService Service, StubHandler Handler, CapturingLogger Logger) Create(
        HttpStatusCode status,
        string? body,
        string environmentName = "Development",
        string mediaType = "application/json")
    {
        var handler = new StubHandler(status, body, mediaType);
        var logger = new CapturingLogger();
        var environment = new Mock<IHostEnvironment>();
        var jsonOptions = new JsonSerializerOptions();

        environment.SetupGet(item => item.EnvironmentName).Returns(environmentName);
        BiJsonOptions.Configure(jsonOptions);

        var service = new HttpClientService(
            new StubFactory(handler),
            Mock.Of<IHttpContextAccessor>(),
            environment.Object,
            Mock.Of<ICorrelationContextAccessor>(),
            Mock.Of<ICorrelationContextSerializer>(),
            jsonOptions,
            Options.Create(new BiAppOptions { Environment = environmentName, Domain = "Configuration" }),
            Options.Create(new HttpClientsOptions
            {
                Environment = environmentName,
                BaseUrl = "http://localhost",
                Domains = new Dictionary<string, string>
                {
                    ["configuration"] = "http://configuration"
                }
            }),
            Array.Empty<IRedisClient>(),
            Array.Empty<IInMemoryClient>(),
            new MemoryCache(new MemoryCacheOptions()),
            logger);

        return (service, handler, logger);
    }

    private static ResponseMessage SingleExternalError(ApiResponse result)
    {
        var summary = ApiResponseLogSummary.Format(result);

        result.Success.Should().BeFalse(summary);

        return result.Messages.Should().ContainSingle(m => m.Code == HttpClientService.ExternalServiceErrorCode, summary).Subject;
    }

    [Fact]
    public async Task CallService_WithExternalUnauthorized_ShouldFail()
    {
        var (service, _, _) = Create(HttpStatusCode.Unauthorized, UnauthorizedBody);

        var result = await service.CallService<object>(ExternalServiceId, new Dictionary<string, dynamic> { ["state"] = "present" });

        var message = SingleExternalError(result);

        message.Severity.Should().Be(MessageSeverity.Error);
        message.Message.Should().Be("The external service returned HTTP 401.");
        message.Exception.Should().Contain("HTTP 401").And.Contain("Authentication credentials were not provided.");
    }

    [Fact]
    public async Task CallService_NonGenericWithExternalServerError_ShouldFail()
    {
        var (service, _, _) = Create(HttpStatusCode.InternalServerError, "<html><body>Bad gateway</body></html>", mediaType: "text/html");

        var result = await service.CallService(ExternalServiceId, new Dictionary<string, dynamic> { ["state"] = "present" });

        var message = SingleExternalError(result);

        message.Message.Should().Be("The external service returned HTTP 500.");
        message.Exception.Should().Contain("Bad gateway");
    }

    [Fact]
    public async Task CallService_WithExternalError_ShouldLogStatusAndResponseBody()
    {
        var (service, _, logger) = Create(HttpStatusCode.Unauthorized, UnauthorizedBody);

        await service.CallService<object>(ExternalServiceId);

        logger.Entries.Should().ContainSingle(entry =>
            entry.Level == LogLevel.Error &&
            entry.Message.Contains("HTTP=401") &&
            entry.Message.Contains("ApiSuccess=False") &&
            entry.Message.Contains(HttpClientService.ExternalServiceErrorCode) &&
            entry.Message.Contains("ResponseBody={\"detail\":\"Authentication credentials were not provided.\"}"));
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Sandbox")]
    public async Task CallService_WithExternalErrorInProductionLike_ShouldHideDetailButLogBody(string environmentName)
    {
        var (service, _, logger) = Create(HttpStatusCode.Forbidden, UnauthorizedBody, environmentName);

        var result = await service.CallService<object>(ExternalServiceId);

        var message = SingleExternalError(result);

        message.Message.Should().Be("The external service returned HTTP 403.");
        message.Exception.Should().BeNull();
        logger.Entries.Should().ContainSingle(entry => entry.Level == LogLevel.Error && entry.Message.Contains("Authentication credentials were not provided."));
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("PreDevelopment")]
    public async Task CallService_WithExternalErrorInDevelopment_ShouldShowDetail(string environmentName)
    {
        var (service, _, _) = Create(HttpStatusCode.BadRequest, UnauthorizedBody, environmentName);

        var result = await service.CallService<object>(ExternalServiceId);

        SingleExternalError(result).Exception.Should().Contain("HTTP 400");
    }

    [Fact]
    public async Task CallService_WithExternalSuccess_ShouldReturnValue()
    {
        var (service, _, logger) = Create(HttpStatusCode.Created, """{"job":335,"status":"pending"}""");

        var result = await service.CallService<JsonElement>(ExternalServiceId);

        result.Success.Should().BeTrue();
        result.Messages.Should().BeEmpty();
        result.Value.GetProperty("job").GetInt32().Should().Be(335);
        logger.Entries.Should().NotContain(entry => entry.Level == LogLevel.Error);
    }

    [Fact]
    public async Task CallService_WithExternalNoContent_ShouldSucceed()
    {
        var (service, _, _) = Create(HttpStatusCode.NoContent, null);

        var result = await service.CallService<object>(ExternalServiceId);

        result.Success.Should().BeTrue();
        result.Value.Should().BeNull();
    }

    [Fact]
    public async Task CallService_WithExternalErrorWithoutBody_ShouldFailWithStatusOnly()
    {
        var (service, _, logger) = Create(HttpStatusCode.ServiceUnavailable, null);

        var result = await service.CallService<object>(ExternalServiceId);

        SingleExternalError(result).Exception.Should().Be("HTTP 503 Service Unavailable");
        logger.Entries.Should().ContainSingle(entry => entry.Level == LogLevel.Error && entry.Message.Contains("ResponseBody=-"));
    }

    [Fact]
    public async Task Get_WithExternalUnauthorized_ShouldFail()
    {
        var (service, _, _) = Create(HttpStatusCode.Unauthorized, UnauthorizedBody);

        var result = await service.Get<object>(ExternalPlainUrl, external: true);

        SingleExternalError(result);
    }

    [Fact]
    public async Task Get_WithExternalErrorAndReadableBody_ShouldKeepBodyAsValue()
    {
        var (service, _, _) = Create(HttpStatusCode.BadRequest, """{"messages":[{"code":"customer_not_found","message":"missing","severity":"error"}],"success":false}""");

        var result = await service.Get<ApiResponse<int>>(ExternalPlainUrl, external: true);

        SingleExternalError(result);
        result.Value!.Messages.Should().ContainSingle(m => m.Code == "customer_not_found");
    }

    [Fact]
    public async Task Get_WithExternalErrorAndUnreadableBody_ShouldLeaveValueEmpty()
    {
        var (service, _, _) = Create(HttpStatusCode.BadGateway, "<html>bad gateway</html>", mediaType: "text/html");

        var result = await service.Get<ApiResponse<int>>(ExternalPlainUrl, external: true);

        SingleExternalError(result);
        result.Value.Should().BeNull();
    }

    [Fact]
    public async Task GetPaginated_WithExternalUnauthorized_ShouldFail()
    {
        var (service, _, _) = Create(HttpStatusCode.Unauthorized, UnauthorizedBody);

        var result = await service.GetPaginated<int>(ExternalPlainUrl, external: true);

        SingleExternalError(result);
    }

    [Fact]
    public async Task GetPaginated_WithExternalNoContent_ShouldSucceed()
    {
        var (service, _, _) = Create(HttpStatusCode.NoContent, null);

        var result = await service.GetPaginated<int>(ExternalPlainUrl, external: true);

        result.Success.Should().BeTrue();
        result.Value.Should().BeEmpty();
    }

    [Fact]
    public async Task GetPaginated_WithExternalUnreadableBody_ShouldFailWithDeserializationError()
    {
        var (service, _, _) = Create(HttpStatusCode.OK, "null");

        var result = await service.GetPaginated<int>(ExternalPlainUrl, external: true);

        result.Success.Should().BeFalse();
        result.Messages.Should().ContainSingle(m => m.Code == "deserialization_failed");
    }

    [Fact]
    public async Task GetContent_WithExternalError_ShouldFailAndKeepBody()
    {
        var (service, _, _) = Create(HttpStatusCode.NotFound, "not here", mediaType: "text/plain");

        var result = await service.GetContent(ExternalPlainUrl, external: true);

        SingleExternalError(result);
        result.Value.Should().Be("not here");
    }

    [Fact]
    public async Task GetContent_WithExternalSuccess_ShouldReturnBody()
    {
        var (service, _, _) = Create(HttpStatusCode.OK, "plain text", mediaType: "text/plain");

        var result = await service.GetContent(ExternalPlainUrl, external: true);

        result.Success.Should().BeTrue();
        result.Value.Should().Be("plain text");
    }

    [Fact]
    public async Task Post_WithExternalUnauthorized_ShouldFail()
    {
        var (service, _, _) = Create(HttpStatusCode.Unauthorized, UnauthorizedBody);

        var result = await service.Post(ExternalPlainUrl, external: true);

        SingleExternalError(result);
    }

    [Fact]
    public async Task Post_WithExternalSuccess_ShouldSucceedWithoutReadingBody()
    {
        var (service, _, _) = Create(HttpStatusCode.OK, "<not json>", mediaType: "text/plain");

        var result = await service.Post(ExternalPlainUrl, external: true);

        result.Success.Should().BeTrue();
        result.Messages.Should().BeEmpty();
    }

    [Fact]
    public async Task PostGeneric_WithExternalUnauthorized_ShouldFail()
    {
        var (service, _, _) = Create(HttpStatusCode.Unauthorized, UnauthorizedBody);

        var result = await service.Post<JsonElement>(ExternalPlainUrl, external: true);

        SingleExternalError(result);
    }

    [Fact]
    public async Task Internal_Error_ShouldNotUseExternalErrorCode()
    {
        var (service, _, logger) = Create(HttpStatusCode.BadRequest, """{"messages":[{"code":"invalid_operation","message":"boom","severity":"error"}],"success":false}""");

        var result = await service.Get<int>("/api/configuration/Field/GetFields");

        result.Success.Should().BeFalse();
        result.Messages.Should().ContainSingle(m => m.Code == "invalid_operation");
        logger.Entries.Should().ContainSingle(entry => entry.Level == LogLevel.Error && entry.Message.Contains("ResponseBody=-"));
    }
}