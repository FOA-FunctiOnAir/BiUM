using BiUM.Contract.Models.Api;
using BiUM.Core.Common.Configs;
using BiUM.Core.Constants;
using BiUM.Core.Serialization;
using BiUM.Specialized.Common.API;
using BiUM.Specialized.Common.Mapper;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Xunit;

namespace BiUM.Tests.Api;

public sealed class RequestBindingFilterTests
{
    private static readonly JsonSerializerOptions _jsonOptions = CreateJsonOptions();

    [Fact]
    public async Task Valid_body_reaches_the_action()
    {
        await using var host = await BindingHost.StartAsync(BiAppEnvironments.Production);

        var response = await host.Client.PostAsync("binding/Save", Json("{\"id\":\"01a2bc09-0bc0-78f6-be92-ceecf663a4c1\",\"name\":\"x\"}"));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        host.Calls.Should().ContainSingle().Which.Should().Be("Save:01a2bc09-0bc0-78f6-be92-ceecf663a4c1");
        host.Logs.Should().BeEmpty();
    }

    [Theory]
    [InlineData("{\"id\":")]
    [InlineData("{\"id\":\"abc\"}")]
    [InlineData("[1,2]")]
    [InlineData("null")]
    public async Task Unreadable_body_returns_400_without_running_the_action(string body)
    {
        await using var host = await BindingHost.StartAsync(BiAppEnvironments.Production);

        var response = await host.Client.PostAsync("binding/Save", Json(body));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        host.Calls.Should().BeEmpty();

        var apiResponse = await ReadAsync(response);

        apiResponse.Success.Should().BeFalse();
        apiResponse.Messages.Should().ContainSingle().Which.Code.Should().Be(RequestBindingFilter.MessageCode);
    }

    [Fact]
    public async Task Invalid_utf8_body_returns_400()
    {
        await using var host = await BindingHost.StartAsync(BiAppEnvironments.Production);

        var content = new ByteArrayContent([.. Encoding.UTF8.GetBytes("{\"name\":\""), 0xC4, 0x28, .. Encoding.UTF8.GetBytes("\"}")]);

        content.Headers.ContentType = new("application/json");

        var response = await host.Client.PostAsync("binding/Save", content);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        host.Calls.Should().BeEmpty();
    }

    [Fact]
    public async Task Production_response_hides_the_details_and_the_log_has_them()
    {
        await using var host = await BindingHost.StartAsync(BiAppEnvironments.Production);

        var response = await host.Client.PostAsync("binding/Save", Json("{\"id\":\"secret-value\"}"));

        var message = (await ReadAsync(response)).Messages.Single();

        message.Exception.Should().BeNullOrEmpty();
        message.Message.Should().NotContain("$.id");

        var log = host.Logs.Should().ContainSingle().Subject;

        log.Level.Should().Be(LogLevel.Error);
        log.Message.Should().Contain("$.id").And.Contain("binding/Save").And.NotContain("secret-value");
    }

    [Theory]
    [InlineData(BiAppEnvironments.Development, true)]
    [InlineData(BiAppEnvironments.PreDevelopment, true)]
    [InlineData(BiAppEnvironments.Sandbox, false)]
    [InlineData(BiAppEnvironments.Production, false)]
    public async Task Details_are_returned_only_in_development_and_pre_development(string environment, bool visible)
    {
        await using var host = await BindingHost.StartAsync(environment);

        var response = await host.Client.PostAsync("binding/Save", Json("{\"id\":\"abc\"}"));

        var message = (await ReadAsync(response)).Messages.Single();

        if (visible)
        {
            message.Exception.Should().Contain("$.id");
        }
        else
        {
            message.Exception.Should().BeNullOrEmpty();
        }
    }

    [Fact]
    public async Task Empty_body_for_a_required_command_returns_400()
    {
        await using var host = await BindingHost.StartAsync(BiAppEnvironments.Production);

        var response = await host.Client.PostAsync("binding/Save", Json(string.Empty));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        host.Calls.Should().BeEmpty();
    }

    [Theory]
    [InlineData("binding/SaveOptional", "SaveOptional:null")]
    [InlineData("binding/Raw", "Raw:Undefined")]
    public async Task Empty_body_for_an_optional_parameter_reaches_the_action(string path, string expectedCall)
    {
        await using var host = await BindingHost.StartAsync(BiAppEnvironments.Production);

        var response = await host.Client.PostAsync(path, Json(string.Empty));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        host.Calls.Should().ContainSingle().Which.Should().Be(expectedCall);
    }

    [Theory]
    [InlineData("binding/SaveOptional")]
    [InlineData("binding/Raw")]
    public async Task Malformed_body_for_an_optional_parameter_returns_400(string path)
    {
        await using var host = await BindingHost.StartAsync(BiAppEnvironments.Production);

        var response = await host.Client.PostAsync(path, Json("{\"id\":"));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        host.Calls.Should().BeEmpty();
    }

    [Theory]
    [InlineData("binding/Get?id=abc")]
    [InlineData("binding/Get?id=01a2bc09-0bc0-78f6-be92-ceecf663a4c1&count=x")]
    [InlineData("binding/Get?id=01a2bc09-0bc0-78f6-be92-ceecf663a4c1&active=1")]
    [InlineData("binding/GetById/abc")]
    public async Task Query_and_route_conversion_errors_return_400(string path)
    {
        await using var host = await BindingHost.StartAsync(BiAppEnvironments.Production);

        var response = await host.Client.GetAsync(path);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        host.Calls.Should().BeEmpty();
        (await ReadAsync(response)).Messages.Single().Code.Should().Be(RequestBindingFilter.MessageCode);
        host.Logs.Should().ContainSingle().Which.Message.Should().NotContain("=abc").And.NotContain("'abc'").And.NotContain("'x'");
    }

    [Theory]
    [InlineData("binding/Get?id=null&parentId=undefined&count=", "Get:00000000-0000-0000-0000-000000000000:null:0")]
    [InlineData("binding/Get?id=&parentId=NULL&count=5", "Get:00000000-0000-0000-0000-000000000000:null:5")]
    [InlineData("binding/Get?id=01a2bc09-0bc0-78f6-be92-ceecf663a4c1&parentId=01a2bc09-0bc0-7f5a-9a2b-fa5eb79ab3ee&count=3", "Get:01a2bc09-0bc0-78f6-be92-ceecf663a4c1:01a2bc09-0bc0-7f5a-9a2b-fa5eb79ab3ee:3")]
    public async Task Empty_null_and_undefined_query_values_are_tolerated(string path, string expectedCall)
    {
        await using var host = await BindingHost.StartAsync(BiAppEnvironments.Production);

        var response = await host.Client.GetAsync(path);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        host.Calls.Should().ContainSingle().Which.Should().Be(expectedCall);
        host.Logs.Should().BeEmpty();
    }

    [Fact]
    public async Task Missing_non_nullable_string_does_not_fail_as_implicit_required()
    {
        await using var host = await BindingHost.StartAsync(BiAppEnvironments.Production);

        var response = await host.Client.PostAsync("binding/Save", Json("{\"id\":\"01a2bc09-0bc0-78f6-be92-ceecf663a4c1\"}"));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        host.Calls.Should().ContainSingle();
    }

    [Fact]
    public async Task Rejected_request_does_not_reach_later_action_filters()
    {
        await using var host = await BindingHost.StartAsync(BiAppEnvironments.Production);

        await host.Client.PostAsync("binding/Save", Json("{\"id\":"));

        host.ReachedLaterFilter.Should().BeFalse();
    }

    [Fact]
    public async Task Accepted_request_still_reaches_later_action_filters()
    {
        await using var host = await BindingHost.StartAsync(BiAppEnvironments.Production);

        await host.Client.PostAsync("binding/SaveOptional", Json(string.Empty));

        host.ReachedLaterFilter.Should().BeTrue();
    }

    private static StringContent Json(string body)
    {
        return new StringContent(body, Encoding.UTF8, "application/json");
    }

    private static async Task<ApiResponse> ReadAsync(HttpResponseMessage response)
    {
        var apiResponse = await response.Content.ReadFromJsonAsync<ApiResponse>(_jsonOptions);

        return apiResponse!;
    }

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);

        BiJsonOptions.Configure(options);

        return options;
    }

    public sealed record SaveCommand
    {
        public Guid Id { get; init; }
        public string Name { get; init; } = null!;
    }

    public sealed record GetQuery
    {
        public Guid Id { get; init; }
        public Guid? ParentId { get; init; }
        public int Count { get; init; }
        public bool Active { get; init; }
    }

    [ApiController]
    [Route("binding/[action]")]
    public sealed class BindingTestController(CallRecorder recorder) : ControllerBase
    {
        [HttpPost]
        public ApiResponse Save([FromBody] SaveCommand command)
        {
            recorder.Add($"Save:{command.Id}");

            return new ApiResponse();
        }

        [HttpPost]
        public ApiResponse SaveOptional([FromBody] SaveCommand? command)
        {
            recorder.Add($"SaveOptional:{command?.Id.ToString() ?? "null"}");

            return new ApiResponse();
        }

        [HttpPost]
        public ApiResponse Raw([FromBody] JsonElement body)
        {
            recorder.Add($"Raw:{body.ValueKind}");

            return new ApiResponse();
        }

        [HttpGet]
        public ApiResponse Get([FromQuery] GetQuery query)
        {
            recorder.Add($"Get:{query.Id}:{query.ParentId?.ToString() ?? "null"}:{query.Count}");

            return new ApiResponse();
        }

        [HttpGet("{id}")]
        public ApiResponse GetById(Guid id)
        {
            recorder.Add($"GetById:{id}");

            return new ApiResponse();
        }
    }

    public sealed class CallRecorder
    {
        private readonly ConcurrentQueue<string> _calls = new();

        public IReadOnlyList<string> Calls => [.. _calls];

        public void Add(string call)
        {
            _calls.Enqueue(call);
        }
    }

    private sealed class LaterActionFilter(CallRecorder recorder) : IAsyncActionFilter
    {
        public Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
        {
            recorder.Add(BindingHost.LaterFilterCall);

            return next();
        }
    }

    private sealed record LogEntry(LogLevel Level, string Message);

    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        private readonly ConcurrentQueue<LogEntry> _entries = new();

        public IReadOnlyList<LogEntry> Entries => [.. _entries];

        public ILogger CreateLogger(string categoryName)
        {
            return categoryName == typeof(RequestBindingFilter).FullName || categoryName == typeof(ApiResponseLoggingFilter).FullName
                ? new CapturingLogger(_entries)
                : NullLoggerInstance.Instance;
        }

        public void Dispose()
        {
        }
    }

    private sealed class CapturingLogger(ConcurrentQueue<LogEntry> entries) : ILogger
    {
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
            entries.Enqueue(new LogEntry(logLevel, formatter(state, exception)));
        }
    }

    private sealed class NullLoggerInstance : ILogger
    {
        public static readonly NullLoggerInstance Instance = new();

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
        {
            return null;
        }

        public bool IsEnabled(LogLevel logLevel)
        {
            return false;
        }

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
        }
    }

    private sealed class SingleControllerFeatureProvider : ControllerFeatureProvider
    {
        protected override bool IsController(TypeInfo typeInfo)
        {
            return typeInfo.AsType() == typeof(BindingTestController);
        }
    }

    private sealed class BindingHost : IAsyncDisposable
    {
        public const string LaterFilterCall = "LaterFilter";

        private readonly WebApplication _app;
        private readonly CallRecorder _recorder;
        private readonly CapturingLoggerProvider _logs;

        private BindingHost(WebApplication app, CallRecorder recorder, CapturingLoggerProvider logs)
        {
            _app = app;
            _recorder = recorder;
            _logs = logs;
            Client = app.GetTestClient();
        }

        public HttpClient Client { get; }

        public IReadOnlyList<string> Calls => [.. _recorder.Calls.Where(call => call != LaterFilterCall)];

        public bool ReachedLaterFilter => _recorder.Calls.Contains(LaterFilterCall);

        public IReadOnlyList<LogEntry> Logs => _logs.Entries;

        public static async Task<BindingHost> StartAsync(string environment)
        {
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
            var recorder = new CallRecorder();
            var logs = new CapturingLoggerProvider();

            builder.WebHost.UseTestServer();
            builder.Logging.ClearProviders();
            builder.Logging.AddProvider(logs);
            builder.Services.AddSingleton(recorder);
            builder.Services.Configure<BiAppOptions>(options =>
            {
                options.Domain = "Test";
                options.Environment = environment;
            });
            builder.Services.AddControllers()
                .ConfigureApplicationPartManager(manager =>
                {
                    manager.ApplicationParts.Clear();
                    manager.ApplicationParts.Add(new AssemblyPart(typeof(BindingTestController).Assembly));
                    manager.FeatureProviders.Clear();
                    manager.FeatureProviders.Add(new SingleControllerFeatureProvider());
                })
                .AddMvcOptions(options =>
                {
                    RequestBindingFilter.Register(options);

                    options.Filters.Add<ApiResponseLoggingFilter>();

                    options.Filters.Add(new LaterActionFilter(recorder));
                })
                .AddJsonOptions(options =>
                {
                    BiJsonOptions.Configure(options.JsonSerializerOptions);
                    options.JsonSerializerOptions.Converters.Add(new JsonNullableGuidConverter());
                });
            builder.Services.Configure<Microsoft.AspNetCore.Mvc.ApiBehaviorOptions>(options => options.SuppressModelStateInvalidFilter = true);

            var app = builder.Build();

            app.MapControllers();

            await app.StartAsync();

            return new BindingHost(app, recorder, logs);
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();

            await _app.StopAsync();
            await _app.DisposeAsync();
        }
    }
}