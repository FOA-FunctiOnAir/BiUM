using BiUM.Specialized.Common.API;
using BiUM.Specialized.Services.Compensation;
using BiUM.Specialized.Services.Crud;
using BiUM.Specialized.Services.DynamicApi;
using BiUM.Tests.Helpers;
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

namespace BiUM.Tests.Transaction;

public sealed class CompensatableApiActionFilterTests
{
    private static DefaultHttpContext CreateHttpContext(ICrudService crud, IDynamicApiService dynamicApi, ICompensationService compensation)
    {
        var services = new ServiceCollection();

        services.AddSingleton(crud);
        services.AddSingleton(dynamicApi);
        services.AddSingleton(compensation);

        return new DefaultHttpContext { RequestServices = services.BuildServiceProvider() };
    }

    [Fact]
    public async Task Action_without_compensatable_attribute_does_not_resolve_services()
    {
        var accessor = new TestCorrelationContextAccessor();
        var filter = new CompensatableApiActionFilter(accessor);

        var t = typeof(UnmarkedController);
        var cad = new ControllerActionDescriptor
        {
            ControllerTypeInfo = t.GetTypeInfo(),
            MethodInfo = t.GetMethod(nameof(UnmarkedController.Run))!,
            ActionName = nameof(UnmarkedController.Run),
            ControllerName = "Unmarked"
        };

        var httpContext = new DefaultHttpContext { RequestServices = new ServiceCollection().BuildServiceProvider() };
        var actionContext = new ActionContext(httpContext, new RouteData(), cad);
        var controllerStub = new object();
        var executing = new ActionExecutingContext(actionContext, [], new Dictionary<string, object?>(), controllerStub);

        var called = false;
        await filter.OnActionExecutionAsync(executing, () =>
        {
            called = true;

            return Task.FromResult(new ActionExecutedContext(actionContext, [], controllerStub));
        });

        called.Should().BeTrue();
        httpContext.Items.Should().NotContainKey(CompensatableApiActionFilter.CompensationSessionIdItemsKey);
    }

    [Fact]
    public async Task Non_controller_action_descriptor_calls_next_without_touching_compensation()
    {
        var accessor = new TestCorrelationContextAccessor();
        var crud = new Mock<ICrudService>(MockBehavior.Strict);
        var dynamicApi = new Mock<IDynamicApiService>(MockBehavior.Strict);
        var compensation = new Mock<ICompensationService>(MockBehavior.Strict);

        var filter = new CompensatableApiActionFilter(accessor);

        var httpContext = CreateHttpContext(crud.Object, dynamicApi.Object, compensation.Object);
        var actionContext = new ActionContext(httpContext, new RouteData(), new ActionDescriptor());
        var controllerStub = new object();
        var executing = new ActionExecutingContext(
            actionContext,
            [],
            new Dictionary<string, object?>(),
            controllerStub);

        var called = false;
        await filter.OnActionExecutionAsync(executing, () =>
        {
            called = true;

            return Task.FromResult(new ActionExecutedContext(actionContext, [], controllerStub));
        });

        called.Should().BeTrue();
    }

    [Fact]
    public async Task Compensatable_on_non_CrudController_with_incoming_session_does_not_finalize()
    {
        // BPMN orchestrator sends a session → this API is a participant, not the finalizer.
        var incomingSession = Guid.NewGuid();
        var accessor = new TestCorrelationContextAccessor
        {
            CorrelationContext = CorrelationTestHelper.CreateBpmnLike(
                Guid.NewGuid(), Guid.NewGuid(), compensationSessionId: incomingSession)
        };

        var crud = new Mock<ICrudService>(MockBehavior.Strict);
        var dynamicApi = new Mock<IDynamicApiService>(MockBehavior.Strict);
        var compensation = new Mock<ICompensationService>(MockBehavior.Strict);

        var filter = new CompensatableApiActionFilter(accessor);

        var t = typeof(MarkedCompensatableController);
        var cad = new ControllerActionDescriptor
        {
            ControllerTypeInfo = t.GetTypeInfo(),
            MethodInfo = t.GetMethod(nameof(MarkedCompensatableController.Post))!,
            ActionName = nameof(MarkedCompensatableController.Post),
            ControllerName = nameof(MarkedCompensatableController)
        };

        var httpContext = CreateHttpContext(crud.Object, dynamicApi.Object, compensation.Object);
        var actionContext = new ActionContext(httpContext, new RouteData(), cad);
        var controllerStub = new object();
        var executing = new ActionExecutingContext(
            actionContext,
            [],
            new Dictionary<string, object?>(),
            controllerStub);

        var called = false;

        await filter.OnActionExecutionAsync(executing, () =>
        {
            called = true;

            return Task.FromResult(new ActionExecutedContext(actionContext, [], controllerStub));
        });

        Assert.True(called);
        compensation.Verify(c => c.CommitSessionAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
        compensation.Verify(c => c.RollbackSessionAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
        Assert.False(httpContext.Items.ContainsKey(CompensatableApiActionFilter.PendingFinalizeEventKey));
        Assert.False(httpContext.Items.ContainsKey(CompensatableApiActionFilter.CompensationSessionIdItemsKey));
        Assert.Equal(incomingSession, accessor.CorrelationContext!.CompensationSessionId);
    }

    [Fact]
    public async Task Compensatable_on_non_CrudController_without_incoming_session_self_orchestrates()
    {
        // No incoming session → API self-orchestrates: creates session, commits on success.
        var accessor = new TestCorrelationContextAccessor
        {
            CorrelationContext = CorrelationTestHelper.CreateBpmnLike(Guid.NewGuid(), Guid.NewGuid())
        };

        var crud = new Mock<ICrudService>(MockBehavior.Strict);
        var dynamicApi = new Mock<IDynamicApiService>(MockBehavior.Strict);
        var compensation = new Mock<ICompensationService>(MockBehavior.Strict);

        compensation
            .Setup(c => c.CommitSessionAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var filter = new CompensatableApiActionFilter(accessor);

        var t = typeof(MarkedCompensatableController);
        var cad = new ControllerActionDescriptor
        {
            ControllerTypeInfo = t.GetTypeInfo(),
            MethodInfo = t.GetMethod(nameof(MarkedCompensatableController.Post))!,
            ActionName = nameof(MarkedCompensatableController.Post),
            ControllerName = nameof(MarkedCompensatableController)
        };

        var httpContext = CreateHttpContext(crud.Object, dynamicApi.Object, compensation.Object);
        var actionContext = new ActionContext(httpContext, new RouteData(), cad);
        var controllerStub = new object();
        var executing = new ActionExecutingContext(
            actionContext,
            [],
            new Dictionary<string, object?>(),
            controllerStub);

        await filter.OnActionExecutionAsync(executing, () =>
            Task.FromResult(new ActionExecutedContext(actionContext, [], controllerStub)));

        compensation.Verify(c => c.CommitSessionAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Once);

        // Publish artık burada değil — filtre sadece işareti bırakır, asıl publish DB commit'inden
        // sonra RequestTransactionMiddleware tarafından yapılır (bkz. RequestTransactionMiddlewareCompensationEventTests).
        httpContext.Items.Should().ContainKey(CompensatableApiActionFilter.PendingFinalizeEventKey);
        httpContext.Items[CompensatableApiActionFilter.PendingFinalizeEventKey].Should().Be((accessor.CorrelationContext!.CompensationSessionId!.Value, true));
    }

    [CompensatableApi]
    public sealed class MarkedCompensatableController : ControllerBase
    {
        public IActionResult Post() => Ok();
    }

    public sealed class UnmarkedController : ControllerBase
    {
        public IActionResult Run() => Ok();
    }
}