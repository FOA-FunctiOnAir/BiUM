using BiUM.Contract.Enums;
using BiUM.Contract.Models.Api;
using BiUM.Specialized.Common.API;
using BiUM.Tests.Helpers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging;
using Xunit;

namespace BiUM.Tests.Observability;

public sealed class ApiResponseLoggingFilterTests
{
    [Fact]
    public async Task OnResultExecutionAsync_ShouldLogEachMessageWithMatchingLevelAndPath()
    {
        var response = new ApiResponse<int>(1);

        response.AddMessage(new ResponseMessage { Code = "info_code", Message = "info", Severity = MessageSeverity.Information });
        response.AddMessage(new ResponseMessage { Code = "warn_code", Message = "warn", Severity = MessageSeverity.Warning });
        response.AddMessage(new ResponseMessage { Code = "err_code", Message = "err", Exception = "stack", Severity = MessageSeverity.Error });

        var logger = new ListLogger<ApiResponseLoggingFilter>();
        var nextCalled = await ExecuteAsync(logger, new ObjectResult(response), "/api/orders/Save");

        var entries = logger.Entries.ToList();

        Assert.True(nextCalled);
        Assert.Equal([LogLevel.Information, LogLevel.Warning, LogLevel.Error], entries.Select(e => e.Level));
        Assert.All(entries, e => Assert.StartsWith("/api/orders/Save API response message", e.Message, StringComparison.Ordinal));
        Assert.Contains("[err_code] err, stack", entries[2].Message, StringComparison.Ordinal);
        Assert.Contains("[warn_code] warn", entries[1].Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OnResultExecutionAsync_ShouldNotLogSuccessfulResponseWithoutMessages()
    {
        var logger = new ListLogger<ApiResponseLoggingFilter>();

        await ExecuteAsync(logger, new ObjectResult(new ApiResponse()), "/api/x");

        Assert.Empty(logger.Entries);
    }

    [Fact]
    public async Task OnResultExecutionAsync_ShouldIgnoreNonApiResponseResults()
    {
        var logger = new ListLogger<ApiResponseLoggingFilter>();

        Assert.True(await ExecuteAsync(logger, new ObjectResult("plain"), "/api/x"));
        Assert.True(await ExecuteAsync(logger, new OkResult(), "/api/x"));
        Assert.True(await ExecuteAsync(logger, new ObjectResult(null), "/api/x"));

        Assert.Empty(logger.Entries);
    }

    [Fact]
    public async Task OnResultExecutionAsync_ShouldUseResultAfterNext()
    {
        var replaced = new ApiResponse();

        replaced.AddMessage(new ResponseMessage { Code = "late", Message = "late", Severity = MessageSeverity.Error });

        var logger = new ListLogger<ApiResponseLoggingFilter>();
        var filter = new ApiResponseLoggingFilter(logger);
        var actionContext = new ActionContext(new DefaultHttpContext(), new RouteData(), new ActionDescriptor());
        var controller = new object();
        var executing = new ResultExecutingContext(actionContext, [], new OkResult(), controller);

        await filter.OnResultExecutionAsync(executing, () => Task.FromResult(new ResultExecutedContext(actionContext, [], new ObjectResult(replaced), controller)));

        Assert.Equal(LogLevel.Error, Assert.Single(logger.Entries).Level);
    }

    private static async Task<bool> ExecuteAsync(ILogger<ApiResponseLoggingFilter> logger, IActionResult result, string path)
    {
        var filter = new ApiResponseLoggingFilter(logger);
        var httpContext = new DefaultHttpContext();

        httpContext.Request.Path = path;

        var actionContext = new ActionContext(httpContext, new RouteData(), new ActionDescriptor());
        var controller = new object();
        var executing = new ResultExecutingContext(actionContext, [], result, controller);
        var called = false;

        await filter.OnResultExecutionAsync(executing, () =>
        {
            called = true;

            return Task.FromResult(new ResultExecutedContext(actionContext, [], result, controller));
        });

        return called;
    }
}