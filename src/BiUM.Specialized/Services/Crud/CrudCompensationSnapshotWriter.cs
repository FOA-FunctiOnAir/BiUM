using BiUM.Contract.Models;
using BiUM.Core.Common.Utils;
using BiUM.Core.Compensation;
using BiUM.Infrastructure.Common.Models;
using BiUM.Specialized.Database;
using Microsoft.EntityFrameworkCore;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Specialized.Services.Crud;

internal static class CrudCompensationSnapshotWriter
{
    public static async Task AddAsync(
        IDbContext dbContext,
        CorrelationContext? correlationContext,
        Guid tenantId,
        Guid applicationId,
        string tableName,
        CompensationSnapshotOperationType operation,
        Guid entityId,
        string? oldJson,
        string? newJson,
        CancellationToken cancellationToken)
    {
        var session = correlationContext?.CompensationSessionId;

        if (session is null || session == Guid.Empty)
        {
            return;
        }

        var version = await NextVersionAsync(dbContext, entityId, session.Value, cancellationToken);
        var snapshot = new DomainCompensationSnapshot
        {
            Id = GuidGenerator.New(),
            CorrelationId = correlationContext!.CorrelationId,
            TenantId = tenantId,
            ApplicationId = applicationId,
            SnapshotTableName = tableName,
            EntityName = tableName,
            EntityClrTypeName = null,
            EntityId = entityId,
            OperationType = (int)operation,
            CompensationSessionId = session.Value,
            OldDataJson = oldJson,
            NewDataJson = newJson,
            Version = version,
            State = (int)CompensationSnapshotRowState.Pending,
            ExpireAt = null,
            ProcessedAt = null
        };

        _ = dbContext.DomainCompensationSnapshots.Add(snapshot);

        _ = await dbContext.SaveChangesAsync(cancellationToken);
    }

    private static async Task<int> NextVersionAsync(IDbContext dbContext, Guid entityId, Guid sessionId, CancellationToken cancellationToken)
    {
        var max = await dbContext.DomainCompensationSnapshots
            .AsNoTracking()
            .Where(s => s.EntityId == entityId && s.CompensationSessionId == sessionId)
            .Select(s => s.Version)
            .DefaultIfEmpty(0)
            .MaxAsync(cancellationToken);

        return max + 1;
    }
}