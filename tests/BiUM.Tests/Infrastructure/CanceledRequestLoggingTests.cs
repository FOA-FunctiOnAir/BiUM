using BiUM.Contract.Models.Api;
using BiUM.Core.Common.Configs;
using BiUM.Core.Constants;
using BiUM.Infrastructure.MagicOnion.Filters.Server;
using BiUM.Infrastructure.Middlewares;
using FluentAssertions;
using Grpc.Core;
using MagicOnion;
using MagicOnion.Serialization;
using MagicOnion.Server;
using MagicOnion.Server.Binder;
using MagicOnion.Server.Internal;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using System.Diagnostics.Metrics;
using System.Reflection;
using Xunit;

namespace BiUM.Tests.Infrastructure;

public sealed class CanceledRequestLoggingTests
{
    [Fact]
    public void LevelFor_ShouldBeWarningForCanceledRequests()
    {
        UnhandledExceptionLogging.LevelFor(new OperationCanceledException()).Should().Be(LogLevel.Warning);
        UnhandledExceptionLogging.LevelFor(new TaskCanceledException()).Should().Be(LogLevel.Warning);
        UnhandledExceptionLogging.LevelFor(new InvalidOperationException()).Should().Be(LogLevel.Error);
    }

    [Fact]
    public async Task GrpcMiddleware_ShouldLogCanceledRequestAsWarning()
    {
        var logger = new CapturingLogger();

        await InvokeAsync(logger, new TaskCanceledException("client gone"));

        logger.Levels.Should().Equal(LogLevel.Warning);
    }

    [Fact]
    public async Task GrpcMiddleware_ShouldLogOtherFailuresAsError()
    {
        var logger = new CapturingLogger();

        await InvokeAsync(logger, new InvalidOperationException("boom"));

        logger.Levels.Should().Equal(LogLevel.Error);
    }

    [Fact]
    public async Task MagicOnionFilter_ShouldLogCanceledRequestAsWarningAndReturnFailedResponse()
    {
        var logger = new CapturingLogger<GlobalApiResponseFilter>();
        var httpContext = new DefaultHttpContext();
        var context = CreateServiceContext(nameof(FilterTestService.GetAsync), httpContext);

        await CreateFilter(logger).Invoke(context, _ => throw new TaskCanceledException("client gone"));

        logger.Levels.Should().Equal(LogLevel.Warning);
        context.GetRawResponse().Should().BeOfType<ApiResponse>().Which.Success.Should().BeFalse();
        httpContext.Items[HttpContextItemKeys.ApiResponseFailed].Should().Be(true);
    }

    [Fact]
    public async Task MagicOnionFilter_ShouldLogOtherFailuresAsError()
    {
        var logger = new CapturingLogger<GlobalApiResponseFilter>();
        var context = CreateServiceContext(nameof(FilterTestService.GetAsync), new DefaultHttpContext());

        await CreateFilter(logger).Invoke(context, _ => throw new InvalidOperationException("boom"));

        logger.Levels.Should().Equal(LogLevel.Error);
        context.GetRawResponse().Should().BeOfType<ApiResponse>().Which.Success.Should().BeFalse();
    }

    [Fact]
    public async Task MagicOnionFilter_ShouldLogCanceledNonApiResponseCallAsWarningAndRethrow()
    {
        var logger = new CapturingLogger<GlobalApiResponseFilter>();
        var context = CreateServiceContext(nameof(FilterTestService.CountAsync), new DefaultHttpContext());

        var act = async () => await CreateFilter(logger).Invoke(context, _ => throw new OperationCanceledException());

        _ = await act.Should().ThrowAsync<OperationCanceledException>();
        logger.Levels.Should().Equal(LogLevel.Warning);
    }

    private static GlobalApiResponseFilter CreateFilter(CapturingLogger<GlobalApiResponseFilter> logger)
    {
        var environment = new Mock<IHostEnvironment>();

        environment.SetupGet(x => x.EnvironmentName).Returns("Production");

        return new GlobalApiResponseFilter(
            environment.Object,
            Options.Create(new BiAppOptions { Environment = "Production", Domain = "Test" }),
            logger);
    }

    private static ServiceContext CreateServiceContext(string methodName, HttpContext httpContext)
    {
        var serviceMethod = typeof(FilterTestService).GetMethod(methodName)!;
        var metadata = new MethodHandlerMetadata(
            typeof(FilterTestService),
            serviceMethod,
            MethodType.Unary,
            serviceMethod.ReturnType.GetGenericArguments()[0],
            typeof(object),
            [],
            typeof(FilterTestService),
            []);
        var method = new Mock<IMagicOnionGrpcMethod>();

        method.SetupGet(x => x.MethodType).Returns(MethodType.Unary);
        method.SetupGet(x => x.ServiceImplementationType).Returns(typeof(FilterTestService));
        method.SetupGet(x => x.ServiceName).Returns(nameof(FilterTestService));
        method.SetupGet(x => x.MethodName).Returns(methodName);
        method.SetupGet(x => x.Metadata).Returns(metadata);

        var callContext = new TestServerCallContext();

        callContext.UserState["__HttpContext"] = httpContext;

        var metricsType = typeof(ServiceContext).Assembly.GetType("MagicOnion.Server.Diagnostics.MagicOnionMetrics")!;
        var metrics = Activator.CreateInstance(metricsType, new TestMeterFactory());
        var constructor = typeof(ServiceContext).GetConstructors(BindingFlags.NonPublic | BindingFlags.Instance).Single();

        return (ServiceContext)constructor.Invoke([
            new FilterTestService(),
            method.Object,
            callContext,
            Mock.Of<IMagicOnionSerializer>(),
            metrics,
            Mock.Of<ILogger>(),
            Mock.Of<IServiceProvider>()]);
    }

    private static async Task InvokeAsync(CapturingLogger logger, Exception exception)
    {
        var environment = new Mock<IHostEnvironment>();

        environment.SetupGet(x => x.EnvironmentName).Returns("Production");

        var middleware = new GrpcGlobalExceptionHandlerMiddleware(
            _ => throw exception,
            environment.Object,
            Options.Create(new BiAppOptions { Environment = "Production", Domain = "Test" }),
            logger);

        var context = new DefaultHttpContext();

        context.Features.Set<IHttpResponseTrailersFeature>(new TrailersFeature());

        await middleware.InvokeAsync(context);
    }

    private sealed class CapturingLogger : ILogger<GrpcGlobalExceptionHandlerMiddleware>
    {
        public List<LogLevel> Levels { get; } = [];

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
            Levels.Add(logLevel);
        }
    }

    private sealed class TrailersFeature : IHttpResponseTrailersFeature
    {
        public IHeaderDictionary Trailers { get; set; } = new HeaderDictionary();
    }

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public List<LogLevel> Levels { get; } = [];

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
            Levels.Add(logLevel);
        }
    }

    public sealed class FilterTestService
    {
        public static UnaryResult<ApiResponse> GetAsync()
        {
            return UnaryResult.FromResult(new ApiResponse());
        }

        public static UnaryResult<int> CountAsync()
        {
            return UnaryResult.FromResult(0);
        }
    }

    private sealed class TestMeterFactory : IMeterFactory
    {
        private readonly List<Meter> _meters = [];

        public Meter Create(MeterOptions options)
        {
            var meter = new Meter(options);

            _meters.Add(meter);

            return meter;
        }

        public void Dispose()
        {
            foreach (var meter in _meters)
            {
                meter.Dispose();
            }
        }
    }

    private sealed class TestServerCallContext : ServerCallContext
    {
        private readonly Dictionary<object, object> _userState = [];

        protected override string MethodCore => "/Test/Method";

        protected override string HostCore => "localhost";

        protected override string PeerCore => "test";

        protected override DateTime DeadlineCore => DateTime.MaxValue;

        protected override Metadata RequestHeadersCore { get; } = [];

        protected override CancellationToken CancellationTokenCore => CancellationToken.None;

        protected override Metadata ResponseTrailersCore { get; } = [];

        protected override Status StatusCore { get; set; }

        protected override WriteOptions? WriteOptionsCore { get; set; }

        protected override AuthContext AuthContextCore { get; } = new(null, []);

        protected override IDictionary<object, object> UserStateCore => _userState;

        protected override ContextPropagationToken CreatePropagationTokenCore(ContextPropagationOptions? options)
        {
            throw new NotSupportedException();
        }

        protected override Task WriteResponseHeadersAsyncCore(Metadata responseHeaders)
        {
            return Task.CompletedTask;
        }
    }
}