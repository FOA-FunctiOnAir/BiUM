using BiUM.Contract.Models;
using BiUM.Infrastructure.Common.Models;
using BiUM.Infrastructure.Common.Services;
using System;

namespace BiUM.Specialized.Interceptors;

public static class EntityAuditStamper
{
    public static void StampAdded(IBaseEntity entity, CorrelationContext correlationContext, IDateTimeService dateTimeService)
    {
        StampCorrelation(entity, correlationContext);

        entity.CreatedBy = correlationContext.User?.Id ?? correlationContext.ClientId ?? entity.CreatedBy;
        entity.Created = dateTimeService.Today;
        entity.CreatedTime = dateTimeService.TimeNow;
    }

    public static void StampModified(IBaseEntity entity, CorrelationContext correlationContext, IDateTimeService dateTimeService)
    {
        StampCorrelation(entity, correlationContext);

        entity.UpdatedBy = correlationContext.User?.Id ?? correlationContext.ClientId;
        entity.Updated = dateTimeService.Today;
        entity.UpdatedTime = dateTimeService.TimeNow;
    }

    private static void StampCorrelation(IBaseEntity entity, CorrelationContext correlationContext)
    {
        if (correlationContext.CorrelationId != Guid.Empty || entity.CorrelationId == Guid.Empty)
        {
            entity.CorrelationId = correlationContext.CorrelationId;
        }

        if (entity is ITenantBaseEntity tenantEntity && tenantEntity.TenantId == Guid.Empty && correlationContext.TenantId.HasValue)
        {
            tenantEntity.TenantId = correlationContext.TenantId.Value;
        }
    }
}