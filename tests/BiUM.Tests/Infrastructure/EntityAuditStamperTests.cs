using BiUM.Contract.Models;
using BiUM.Infrastructure.Common.Models;
using BiUM.Infrastructure.Common.Services;
using BiUM.Specialized.Interceptors;
using FluentAssertions;
using Moq;
using Xunit;

namespace BiUM.Tests.Infrastructure;

public sealed class EntityAuditStamperTests
{
    private static readonly DateOnly Today = new(2026, 12, 11);
    private static readonly TimeOnly Now = new(10, 30);

    [Fact]
    public void Added_entity_takes_correlation_tenant_and_user_from_the_context()
    {
        var correlationId = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var entity = new TenantBaseEntity();

        EntityAuditStamper.StampAdded(entity, CreateContext(correlationId, tenantId, userId), CreateDateTimeService());

        entity.CorrelationId.Should().Be(correlationId);
        entity.TenantId.Should().Be(tenantId);
        entity.CreatedBy.Should().Be(userId);
        entity.Created.Should().Be(Today);
        entity.CreatedTime.Should().Be(Now);
    }

    [Fact]
    public void Context_correlation_overrides_the_entity_correlation()
    {
        var correlationId = Guid.NewGuid();
        var entity = new TenantBaseEntity { CorrelationId = Guid.NewGuid() };

        EntityAuditStamper.StampAdded(entity, CreateContext(correlationId, null, null), CreateDateTimeService());

        entity.CorrelationId.Should().Be(correlationId);
    }

    [Fact]
    public void Empty_context_keeps_values_set_on_the_entity()
    {
        var correlationId = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        var createdBy = Guid.NewGuid();
        var entity = new TenantBaseEntity { CorrelationId = correlationId, TenantId = tenantId, CreatedBy = createdBy };

        EntityAuditStamper.StampAdded(entity, CorrelationContext.Empty, CreateDateTimeService());

        entity.CorrelationId.Should().Be(correlationId);
        entity.TenantId.Should().Be(tenantId);
        entity.CreatedBy.Should().Be(createdBy);
        entity.Created.Should().Be(Today);
    }

    [Fact]
    public void Entity_tenant_is_not_replaced_by_the_context_tenant()
    {
        var tenantId = Guid.NewGuid();
        var entity = new TenantBaseEntity { TenantId = tenantId };

        EntityAuditStamper.StampAdded(entity, CreateContext(Guid.NewGuid(), Guid.NewGuid(), null), CreateDateTimeService());

        entity.TenantId.Should().Be(tenantId);
    }

    [Fact]
    public void Modified_entity_keeps_its_correlation_when_the_context_is_empty()
    {
        var correlationId = Guid.NewGuid();
        var entity = new TenantBaseEntity { CorrelationId = correlationId };

        EntityAuditStamper.StampModified(entity, CorrelationContext.Empty, CreateDateTimeService());

        entity.CorrelationId.Should().Be(correlationId);
        entity.Updated.Should().Be(Today);
        entity.UpdatedTime.Should().Be(Now);
    }

    private static CorrelationContext CreateContext(Guid correlationId, Guid? tenantId, Guid? userId)
    {
        return new CorrelationContext
        {
            CorrelationId = correlationId,
            TenantId = tenantId,
            User = userId.HasValue ? new UserContext { Id = userId.Value, Identity = "1", IdentityOffice = "1", FullName = "Test User", Name = "Test", Surname = "User" } : null
        };
    }

    private static IDateTimeService CreateDateTimeService()
    {
        var dateTimeService = new Mock<IDateTimeService>();

        dateTimeService.SetupGet(x => x.Today).Returns(Today);
        dateTimeService.SetupGet(x => x.TimeNow).Returns(Now);

        return dateTimeService.Object;
    }
}