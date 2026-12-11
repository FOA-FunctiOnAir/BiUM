using BiUM.Contract.Models.Api;
using BiUM.Core.Licensing;
using BiUM.Core.MessageBroker;
using BiUM.Infrastructure.Common.Licensing;
using BiUM.Infrastructure.Services.MessageBroker.RabbitMQ;
using BiUM.Specialized.Common.API;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using System.Reflection;
using Xunit;

namespace BiUM.Tests.Licensing;

public sealed class LicenseApiTests
{
    private const string Code = "BIBILEN_MESSAGE";

    public sealed class QuotaController : ControllerBase
    {
        [LicenseQuota(Code, LicenseScope.UserApplication)]
        public static ApiResponse Send()
        {
            return new ApiResponse();
        }
    }

    private static (ActionExecutingContext Executing, ActionContext Action) CreateContext(ILicenseService licenseService)
    {
        var services = new ServiceCollection();

        services.AddSingleton(licenseService);

        var httpContext = new DefaultHttpContext { RequestServices = services.BuildServiceProvider() };

        var descriptor = new ControllerActionDescriptor
        {
            ControllerTypeInfo = typeof(QuotaController).GetTypeInfo(),
            MethodInfo = typeof(QuotaController).GetMethod(nameof(QuotaController.Send))!,
            ActionName = nameof(QuotaController.Send),
            ControllerName = "Quota"
        };

        var actionContext = new ActionContext(httpContext, new RouteData(), descriptor);

        var executing = new ActionExecutingContext(actionContext, [], new Dictionary<string, object?>(), new QuotaController());

        return (executing, actionContext);
    }

    private static ApiResponse Failed()
    {
        var response = new ApiResponse();

        response.AddMessage(new ResponseMessage { Code = "x", Message = "x", Severity = BiUM.Contract.Enums.MessageSeverity.Error });

        return response;
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public async Task Quota_filter_consumes_only_after_a_successful_response(bool success, int expectedConsumes)
    {
        var licenseService = new Mock<ILicenseService>();

        licenseService.Setup(s => s.CheckQuotaAsync(Code, 1, LicenseScope.UserApplication, It.IsAny<CancellationToken>())).ReturnsAsync(LicenseCheckResult.Allow(Code, 10, 0));
        licenseService.Setup(s => s.ConsumeQuotaAsync(Code, 1, LicenseScope.UserApplication, It.IsAny<CancellationToken>())).ReturnsAsync(LicenseCheckResult.Allow(Code, 10, 1));

        var (executing, actionContext) = CreateContext(licenseService.Object);

        var filter = new LicenseQuotaActionFilter();

        await filter.OnActionExecutionAsync(executing, () => Task.FromResult(new ActionExecutedContext(actionContext, [], executing.Controller)
        {
            Result = new ObjectResult(success ? new ApiResponse() : Failed())
        }));

        licenseService.Verify(s => s.ConsumeQuotaAsync(Code, 1, LicenseScope.UserApplication, It.IsAny<CancellationToken>()), Times.Exactly(expectedConsumes));
    }

    [Fact]
    public async Task Quota_filter_returns_402_without_running_the_action_when_the_check_fails()
    {
        var licenseService = new Mock<ILicenseService>();

        licenseService.Setup(s => s.CheckQuotaAsync(Code, 1, LicenseScope.UserApplication, It.IsAny<CancellationToken>()))
            .ReturnsAsync(LicenseCheckResult.Deny(Code, LicenseMessageCodes.LimitExceeded, 10, 10));

        var (executing, _) = CreateContext(licenseService.Object);

        var executed = false;

        await new LicenseQuotaActionFilter().OnActionExecutionAsync(executing, () =>
        {
            executed = true;

            throw new InvalidOperationException();
        });

        executed.Should().BeFalse();

        var result = executing.Result.Should().BeOfType<ObjectResult>().Subject;

        result.StatusCode.Should().Be(StatusCodes.Status402PaymentRequired);
        result.Value.Should().BeOfType<ApiResponse<LicenseCheckResult>>().Which.Value!.Limit.Should().Be(10);
        licenseService.Verify(s => s.ConsumeQuotaAsync(It.IsAny<string>(), It.IsAny<long>(), It.IsAny<LicenseScope>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public void License_exception_maps_to_402_with_the_result_fields()
    {
        var exception = new LicenseException(LicenseCheckResult.Deny("USER_COUNT", LicenseMessageCodes.LimitExceeded, 3, 3));

        exception.ToStatusCode().Should().Be(StatusCodes.Status402PaymentRequired);

        var response = LicenseApiResponse.Create(exception.Result);

        response.Success.Should().BeFalse();
        response.Messages.Should().ContainSingle(m => m.Code == LicenseMessageCodes.LimitExceeded);
        response.Value!.FeatureCode.Should().Be("USER_COUNT");
        response.Value.Limit.Should().Be(3);
        response.Value.Used.Should().Be(3);
    }

    [Fact]
    public async Task License_exception_filter_returns_402_and_requests_rollback()
    {
        var httpContext = new DefaultHttpContext { RequestServices = new ServiceCollection().BuildServiceProvider() };
        var actionContext = new ActionContext(httpContext, new RouteData(), new ActionDescriptor());

        var context = new ExceptionContext(actionContext, [])
        {
            Exception = new LicenseException(LicenseCheckResult.Deny("ENERGY_METER", LicenseMessageCodes.FeatureRequired))
        };

        await new LicenseExceptionFilter().OnExceptionAsync(context);

        context.ExceptionHandled.Should().BeTrue();
        context.Result.Should().BeOfType<ObjectResult>().Which.StatusCode.Should().Be(StatusCodes.Status402PaymentRequired);
        httpContext.Items[ApiResponseTransactionRollbackFilter.RollbackRequestedKey].Should().Be(true);
    }

    public sealed class CountingEvent : BaseEvent
    {
    }

    public sealed class FirstHandler(List<string> calls) : IEventHandler<CountingEvent>
    {
        public Task HandleAsync(CountingEvent @event, CancellationToken cancellationToken = default)
        {
            calls.Add("first");

            return Task.CompletedTask;
        }
    }

    public sealed class SecondHandler(List<string> calls) : IEventHandler<CountingEvent>
    {
        public Task HandleAsync(CountingEvent @event, CancellationToken cancellationToken = default)
        {
            calls.Add("second");

            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task Rabbit_dispatch_invokes_every_handler_registered_for_the_event()
    {
        var calls = new List<string>();
        var services = new ServiceCollection();

        services.AddSingleton(calls);
        services.AddScoped<IEventHandler<CountingEvent>, FirstHandler>();
        services.AddScoped<IEventHandler<CountingEvent>, SecondHandler>();

        await using var provider = services.BuildServiceProvider();

        await RabbitMQClient.DispatchToHandlersAsync(provider, typeof(IEventHandler<CountingEvent>), new CountingEvent(), CancellationToken.None);

        calls.Should().Equal("first", "second");
    }
}