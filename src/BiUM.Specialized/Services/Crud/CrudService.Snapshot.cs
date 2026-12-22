using BiUM.Core.Compensation;
using BiUM.Infrastructure.Common.Models;
using Microsoft.EntityFrameworkCore;
using System;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Specialized.Services.Crud;

public partial class CrudService
{
    private async Task AppendCrudCompensationSnapshotIfNeededAsync(
        DomainCrudVersion version,
        CompensationSnapshotOperationType operation,
        Guid entityId,
        string? oldJson,
        string? newJson,
        CancellationToken ct)
    {
        if (version.DomainCrud?.Compensatible != true)
        {
            return;
        }

        await CrudCompensationSnapshotWriter.AddAsync(
            DbContext,
            CorrelationContext,
            version.TenantId,
            version.ApplicationId,
            version.TableName,
            operation,
            entityId,
            oldJson,
            newJson,
            ct);
    }

    private async Task<string?> GetCrudRowJsonUnfilteredAsync(DomainCrudVersion version, Guid id, CancellationToken ct)
    {
        // M-7: skip re-fetch when the caller already loaded navigation properties.
        DomainCrudVersion? versionForMaps;

        if (version.DomainCrudVersionColumns is not null && version.DomainCrud is not null)
        {
            versionForMaps = version;
        }
        else
        {
            versionForMaps = await DbContext.DomainCrudVersions
                .Include(s => s.DomainCrudVersionColumns)
                .Include(s => s.DomainCrud)
                .FirstOrDefaultAsync(s => s.Id == version.Id, ct);
        }

        if (versionForMaps is null)
        {
            return null;
        }

        var compensatible = versionForMaps.DomainCrud?.Compensatible == true;
        var (api2db, db2api) = BuildMaps(versionForMaps, compensatible);
        var dbType = _dbType;
        var schema = ResolveSchema(versionForMaps.ApplicationId, versionForMaps.TenantId);
        var table = dbType == DbTypePostgresql ? $"{QuotePg(schema)}.{QuotePg(versionForMaps.TableName)}" : $"[{schema}].[{versionForMaps.TableName}]";

        var selectCols = db2api.Select(kv => $"{Quote(kv.Key)} AS {Quote(kv.Value)}").ToList();
        var select = string.Join(",", selectCols);
        var whereId = $"{Quote(api2db["id"])} = @p0 AND {Quote(api2db["deleted"])} = {(dbType == DbTypePostgresql ? "false" : "0")}";
        var sql = dbType == DbTypePostgresql ? $"SELECT {select} FROM {table} WHERE {whereId} LIMIT 1" : $"SELECT TOP 1 {select} FROM {table} WHERE {whereId}";

        var row = await QuerySingleRowAsync(sql, [id], ct);

        return row is null ? null : JsonSerializer.Serialize(row);

        string Quote(string s) => dbType == DbTypePostgresql ? QuotePg(s) : QuoteMs(s);
    }
}