using BiUM.Contract.Models;
using BiUM.Core.Authorization;
using BiUM.Core.MessageBroker;
using BiUM.Core.MessageBroker.Events;
using BiUM.Core.MessageBroker.RabbitMQ;
using BiUM.Infrastructure.Services.Authorization;
using BiUM.Specialized.Database;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace BiUM.Tests.MessageBroker;

public sealed class AfterCommitCorrelationContextTests
{
    private static readonly Guid SystemTenantId = Guid.Parse("00000000-0000-0000-0000-000000000001");
    private static readonly Guid FirstTenantId = Guid.Parse("00000000-0000-0000-0000-00000000000a");
    private static readonly Guid SecondTenantId = Guid.Parse("00000000-0000-0000-0000-00000000000b");
    private static readonly Guid SystemApplicationId = Guid.Parse("00000000-0000-0000-0000-0000000000a1");
    private static readonly Guid TenantApplicationId = Guid.Parse("00000000-0000-0000-0000-0000000000a2");

    private static CorrelationContext CreateSystemContext()
    {
        return new CorrelationContext
        {
            CorrelationId = Guid.NewGuid(),
            ApplicationId = SystemApplicationId,
            TenantId = SystemTenantId,
            TenantName = "System",
            LanguageId = CorrelationContext.DefaultLanguageId,
            TraceId = "trace",
            ConnectionId = "scheduler:test"
        };
    }

    [Fact]
    public void WithTenant_ShouldChangeTenantAndApplication_AndKeepTheRest()
    {
        var context = CreateSystemContext();

        var tenantContext = context.WithTenant(FirstTenantId, TenantApplicationId);

        tenantContext.TenantId.Should().Be(FirstTenantId);
        tenantContext.ApplicationId.Should().Be(TenantApplicationId);
        tenantContext.TenantName.Should().BeNull();
        tenantContext.CorrelationId.Should().Be(context.CorrelationId);
        tenantContext.TraceId.Should().Be(context.TraceId);
        tenantContext.ConnectionId.Should().Be(context.ConnectionId);
        tenantContext.LanguageId.Should().Be(context.LanguageId);
        context.TenantId.Should().Be(SystemTenantId);
    }

    [Fact]
    public void WithTenant_ShouldKeepApplicationAndTenantName_WhenNotChanged()
    {
        var context = CreateSystemContext();

        var sameTenant = context.WithTenant(SystemTenantId);

        sameTenant.ApplicationId.Should().Be(SystemApplicationId);
        sameTenant.TenantName.Should().Be("System");
    }

    [Fact]
    public void WithTenant_ShouldKeepApplication_WhenEmptyApplicationIsGiven()
    {
        var context = CreateSystemContext();

        var tenantContext = context.WithTenant(FirstTenantId, Guid.Empty);

        tenantContext.TenantId.Should().Be(FirstTenantId);
        tenantContext.ApplicationId.Should().Be(SystemApplicationId);
    }

    [Fact]
    public void BeginScope_ShouldRestorePreviousContext_IncludingNestedScopes()
    {
        var accessor = new CorrelationContextAccessor();
        var outer = CreateSystemContext();

        accessor.CorrelationContext = outer;

        using (accessor.BeginTenantScope(FirstTenantId, TenantApplicationId))
        {
            accessor.CorrelationContext!.TenantId.Should().Be(FirstTenantId);

            using (accessor.BeginTenantScope(SecondTenantId))
            {
                accessor.CorrelationContext!.TenantId.Should().Be(SecondTenantId);
                accessor.CorrelationContext.ApplicationId.Should().Be(TenantApplicationId);
            }

            accessor.CorrelationContext!.TenantId.Should().Be(FirstTenantId);
        }

        accessor.CorrelationContext.Should().BeSameAs(outer);
    }

    [Fact]
    public void BeginTenantScope_ShouldCreateContext_WhenNoneIsActive()
    {
        var accessor = new CorrelationContextAccessor { CorrelationContext = null };

        using (accessor.BeginTenantScope(FirstTenantId, TenantApplicationId))
        {
            accessor.CorrelationContext.Should().NotBeNull();
            accessor.CorrelationContext!.TenantId.Should().Be(FirstTenantId);
            accessor.CorrelationContext.ApplicationId.Should().Be(TenantApplicationId);
            accessor.CorrelationContext.CorrelationId.Should().NotBe(Guid.Empty);
        }

        accessor.CorrelationContext.Should().BeNull();
    }

    [Fact]
    public void DrainWithContext_ShouldReturnEventsWithTheirEnqueueContext()
    {
        var scope = AfterCommitEventScope.BeginOwned()!;

        try
        {
            var context = CreateSystemContext();
            var first = new SendInformationEvent { Code = "first" };
            var second = new SendInformationEvent { Code = "second" };

            scope.Enqueue(first, context);
            scope.Enqueue(second);

            var drained = scope.DrainWithContext();

            drained.Should().HaveCount(2);
            drained[0].Message.Should().BeSameAs(first);
            drained[0].CorrelationContext.Should().BeSameAs(context);
            drained[1].Message.Should().BeSameAs(second);
            drained[1].CorrelationContext.Should().BeNull();
            scope.DrainWithContext().Should().BeEmpty();
        }
        finally
        {
            scope.End();
        }
    }

    [Fact]
    public async Task FlushAsync_ShouldPublishEachEventWithTheContextItWasEnqueuedWith()
    {
        var accessor = new CorrelationContextAccessor();
        var outer = CreateSystemContext();
        var published = new List<(string Code, Guid? TenantId, Guid? ApplicationId)>();
        var rabbitMQClient = new Mock<IRabbitMQClient>();

        rabbitMQClient
            .Setup(x => x.PublishAsync(It.IsAny<IBaseEvent>(), It.IsAny<CancellationToken>()))
            .Callback<IBaseEvent, CancellationToken>((message, _) =>
                published.Add((((SendInformationEvent)message).Code, accessor.CorrelationContext?.TenantId, accessor.CorrelationContext?.ApplicationId)))
            .Returns(Task.CompletedTask);

        accessor.CorrelationContext = outer;

        var scope = AfterCommitEventScope.BeginOwned()!;

        try
        {
            using (accessor.BeginTenantScope(FirstTenantId, TenantApplicationId))
            {
                scope.Enqueue(new SendInformationEvent { Code = "first" }, accessor.CorrelationContext);
            }

            using (accessor.BeginTenantScope(SecondTenantId, TenantApplicationId))
            {
                scope.Enqueue(new SendInformationEvent { Code = "second" }, accessor.CorrelationContext);
            }

            scope.Enqueue(new SendInformationEvent { Code = "ambient" });

            await AfterCommitEventDispatcher.FlushAsync(scope, rabbitMQClient.Object, NullLogger.Instance, accessor);
        }
        finally
        {
            scope.End();
        }

        published.Should().Equal(
            ("first", FirstTenantId, TenantApplicationId),
            ("second", SecondTenantId, TenantApplicationId),
            ("ambient", SystemTenantId, SystemApplicationId));
        accessor.CorrelationContext.Should().BeSameAs(outer);
    }

    [Fact]
    public async Task FlushAsync_ShouldRestoreContext_WhenPublishFails()
    {
        var accessor = new CorrelationContextAccessor();
        var outer = CreateSystemContext();
        var rabbitMQClient = new Mock<IRabbitMQClient>();

        rabbitMQClient
            .Setup(x => x.PublishAsync(It.IsAny<IBaseEvent>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("broker down"));

        accessor.CorrelationContext = outer;

        var scope = AfterCommitEventScope.BeginOwned()!;

        try
        {
            scope.Enqueue(new SendInformationEvent { Code = "first" }, outer.WithTenant(FirstTenantId));

            await AfterCommitEventDispatcher.FlushAsync(scope, rabbitMQClient.Object, NullLogger.Instance, accessor);
        }
        finally
        {
            scope.End();
        }

        accessor.CorrelationContext.Should().BeSameAs(outer);
    }
}