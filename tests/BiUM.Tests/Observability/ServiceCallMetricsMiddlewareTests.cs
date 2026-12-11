using BiUM.Core.Authorization;
using BiUM.Core.Common.Configs;
using BiUM.Core.Constants;
using BiUM.Core.MessageBroker.Events;
using BiUM.Core.MessageBroker.RabbitMQ;
using BiUM.Core.Observability;
using BiUM.Infrastructure.Middlewares;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace BiUM.Tests.Observability;

public sealed class ServiceCallMetricsMiddlewareTests
{
    private readonly Mock<IRabbitMQClient> _rabbitMQClient = new();

    private ServiceCalledEvent? _published;

    public ServiceCallMetricsMiddlewareTests()
    {
        _rabbitMQClient
            .Setup(client => client.PublishAsync(It.IsAny<ServiceCalledEvent>(), It.IsAny<CancellationToken>()))
            .Callback<ServiceCalledEvent, CancellationToken>((message, _) => _published = message)
            .Returns(Task.CompletedTask);
    }

    private ServiceCallMetricsMiddleware CreateMiddleware(params object[] endpointMetadata)
    {
        return CreateMiddleware(context => context.Response.StatusCode = StatusCodes.Status200OK, endpointMetadata);
    }

    private ServiceCallMetricsMiddleware CreateMiddleware(Action<HttpContext> handle, params object[] endpointMetadata)
    {
        RequestDelegate next = context =>
        {
            context.SetEndpoint(new Endpoint(null, new EndpointMetadataCollection(endpointMetadata), "test"));

            handle(context);

            return Task.CompletedTask;
        };

        return new ServiceCallMetricsMiddleware(
            next,
            _rabbitMQClient.Object,
            Options.Create(new BiAppOptions { Environment = "Test", Domain = "Observability" }),
            NullLogger<ServiceCallMetricsMiddleware>.Instance);
    }

    private static DefaultHttpContext CreateContext(string path, string? queryString = null)
    {
        var context = new DefaultHttpContext();

        context.Request.Path = path;
        context.Request.Method = HttpMethods.Post;

        if (queryString is not null)
        {
            context.Request.QueryString = new QueryString(queryString);
        }

        return context;
    }

    private void VerifyNotPublished()
    {
        _rabbitMQClient.Verify(client => client.PublishAsync(It.IsAny<ServiceCalledEvent>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Publishes_service_called_event_for_regular_endpoints()
    {
        await CreateMiddleware().InvokeAsync(CreateContext("/api/observability/ServiceCallMetric/GetServiceCallMetrics"), Mock.Of<ICorrelationContextProvider>());

        _published.Should().NotBeNull();
        _published!.ServiceName.Should().Be("BiApp.Observability");
        _published.Success.Should().BeTrue();
        _published.StatusCode.Should().Be(StatusCodes.Status200OK);
        _published.HttpMethod.Should().Be(HttpMethods.Post);
    }

    [Fact]
    public async Task Stores_path_and_query_string_separately()
    {
        await CreateMiddleware().InvokeAsync(
            CreateContext("/api/parameters/Parameter/GetFwParameterValues", "?id=1&q=abc"),
            Mock.Of<ICorrelationContextProvider>());

        _published!.Endpoint.Should().Be("/api/parameters/Parameter/GetFwParameterValues");
        _published.QueryString.Should().Be("?id=1&q=abc");
    }

    [Fact]
    public async Task Query_string_is_null_when_request_has_none()
    {
        await CreateMiddleware().InvokeAsync(CreateContext("/api/a/B/C"), Mock.Of<ICorrelationContextProvider>());

        _published!.QueryString.Should().BeNull();
    }

    [Theory]
    [InlineData(StatusCodes.Status200OK, true)]
    [InlineData(StatusCodes.Status204NoContent, true)]
    [InlineData(StatusCodes.Status206PartialContent, true)]
    [InlineData(StatusCodes.Status302Found, true)]
    [InlineData(StatusCodes.Status304NotModified, true)]
    [InlineData(StatusCodes.Status400BadRequest, false)]
    [InlineData(StatusCodes.Status401Unauthorized, false)]
    [InlineData(StatusCodes.Status404NotFound, false)]
    [InlineData(StatusCodes.Status500InternalServerError, false)]
    public async Task Success_is_status_below_400(int statusCode, bool expected)
    {
        await CreateMiddleware(context => context.Response.StatusCode = statusCode)
            .InvokeAsync(CreateContext("/api/dms/Dms/GetFile"), Mock.Of<ICorrelationContextProvider>());

        _published!.StatusCode.Should().Be(statusCode);
        _published.Success.Should().Be(expected);
    }

    [Fact]
    public async Task Api_response_failure_marks_call_as_failed()
    {
        await CreateMiddleware(context => context.Items[HttpContextItemKeys.TransactionRollbackRequested] = true)
            .InvokeAsync(CreateContext("/api/a/B/Save"), Mock.Of<ICorrelationContextProvider>());

        _published!.StatusCode.Should().Be(StatusCodes.Status200OK);
        _published.Success.Should().BeFalse();
    }

    [Fact]
    public async Task Failed_grpc_api_response_marks_call_as_failed()
    {
        await CreateMiddleware(context => context.Items[HttpContextItemKeys.ApiResponseFailed] = true)
            .InvokeAsync(CreateContext("/ICustomersRpcService/GetFwMe"), Mock.Of<ICorrelationContextProvider>());

        _published!.Success.Should().BeFalse();
    }

    [Fact]
    public async Task Exception_is_published_as_500_and_rethrown()
    {
        var middleware = CreateMiddleware(_ => throw new InvalidOperationException("boom"));

        var act = () => middleware.InvokeAsync(CreateContext("/api/a/B/C"), Mock.Of<ICorrelationContextProvider>());

        await act.Should().ThrowAsync<InvalidOperationException>();

        _published!.StatusCode.Should().Be(StatusCodes.Status500InternalServerError);
        _published.Success.Should().BeFalse();
    }

    [Theory]
    [InlineData("0", true)]
    [InlineData("2", false)]
    [InlineData("13", false)]
    public async Task Grpc_status_trailer_decides_success(string grpcStatus, bool expected)
    {
        var context = CreateContext("/ICustomersRpcService/GetFwMe");

        context.Request.ContentType = "application/grpc";

        var trailers = new HeaderDictionary();

        context.Features.Set<IHttpResponseTrailersFeature>(new TestTrailersFeature(trailers));

        await CreateMiddleware(httpContext =>
            {
                httpContext.Response.StatusCode = StatusCodes.Status200OK;
                trailers["grpc-status"] = grpcStatus;
            })
            .InvokeAsync(context, Mock.Of<ICorrelationContextProvider>());

        _published!.Success.Should().Be(expected);
    }

    [Fact]
    public async Task Grpc_trailers_only_response_reads_status_from_headers()
    {
        var context = CreateContext("/ICustomersRpcService/GetFwMe");

        context.Request.ContentType = "application/grpc+proto";

        await CreateMiddleware(httpContext => httpContext.Response.Headers["grpc-status"] = "5")
            .InvokeAsync(context, Mock.Of<ICorrelationContextProvider>());

        _published!.Success.Should().BeFalse();
    }

    [Fact]
    public async Task Reads_service_and_microservice_ids_from_headers()
    {
        var serviceId = Guid.NewGuid();
        var microserviceId = Guid.NewGuid();
        var context = CreateContext("/api/a/B/C");

        context.Request.Headers[HeaderKeys.ServiceId] = serviceId.ToString();
        context.Request.Headers[HeaderKeys.MicroserviceId] = microserviceId.ToString();

        await CreateMiddleware().InvokeAsync(context, Mock.Of<ICorrelationContextProvider>());

        _published!.ServiceId.Should().Be(serviceId);
        _published.MicroserviceId.Should().Be(microserviceId);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-guid")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    public async Task Missing_or_invalid_service_id_is_published_as_empty(string? headerValue)
    {
        var context = CreateContext("/api/a/B/C");

        if (headerValue is not null)
        {
            context.Request.Headers[HeaderKeys.ServiceId] = headerValue;
        }

        await CreateMiddleware().InvokeAsync(context, Mock.Of<ICorrelationContextProvider>());

        _published.Should().NotBeNull();
        _published!.ServiceId.Should().BeNull();
    }

    [Theory]
    [InlineData("/messaging/hubs/chat")]
    [InlineData("/messaging/hubs/chat/negotiate")]
    [InlineData("/messaging/HUBS/chat")]
    [InlineData("/health")]
    [InlineData("/swagger/index.html")]
    public async Task Skips_hub_and_infrastructure_paths(string path)
    {
        await CreateMiddleware().InvokeAsync(CreateContext(path), Mock.Of<ICorrelationContextProvider>());

        VerifyNotPublished();
    }

    [Fact]
    public async Task Skips_endpoints_mapped_as_signalr_hubs()
    {
        await CreateMiddleware(new HubMetadata(typeof(Hub)))
            .InvokeAsync(CreateContext("/realtime/chat"), Mock.Of<ICorrelationContextProvider>());

        VerifyNotPublished();
    }

    [Fact]
    public async Task Skips_endpoints_marked_with_disabled_service_call_metric()
    {
        await CreateMiddleware(new ServiceCallMetricAttribute(false))
            .InvokeAsync(CreateContext("/api/observability/EventIntegrationMetric/RecordEventIntegrationMetric"), Mock.Of<ICorrelationContextProvider>());

        VerifyNotPublished();
    }

    [Fact]
    public async Task Most_specific_metadata_wins_when_action_re_enables_metric()
    {
        await CreateMiddleware(new ServiceCallMetricAttribute(false), new ServiceCallMetricAttribute(true))
            .InvokeAsync(CreateContext("/api/observability/EventIntegrationMetric/Other"), Mock.Of<ICorrelationContextProvider>());

        _rabbitMQClient.Verify(client => client.PublishAsync(It.IsAny<ServiceCalledEvent>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public void IsMetricDisabled_is_false_without_endpoint()
    {
        ServiceCallMetricsMiddleware.IsMetricDisabled(new DefaultHttpContext()).Should().BeFalse();
    }

    [Theory]
    [InlineData("/messaging/hubs/chat", true)]
    [InlineData("/messaging/hubs", true)]
    [InlineData("/api/messaging/Messages/GetMessages", false)]
    [InlineData("/api/hubspot/Contact/Get", false)]
    [InlineData(null, false)]
    public void IsHubPath_matches_hub_segments_only(string? path, bool expected)
    {
        ServiceCallMetricsMiddleware.IsHubPath(path).Should().Be(expected);
    }

    private sealed class TestTrailersFeature : IHttpResponseTrailersFeature
    {
        public TestTrailersFeature(IHeaderDictionary trailers)
        {
            Trailers = trailers;
        }

        public IHeaderDictionary Trailers { get; set; }
    }
}