using BiUM.Contract.Models.Api;
using BiUM.Core.Common.Utils;
using BiUM.Core.Compensation;
using BiUM.Core.Constants;
using BiUM.Core.Extensions;
using BiUM.Infrastructure.Common.Models;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Specialized.Services.Crud;

public partial class CrudService
{
    private const string DbTypePostgresql = "PostgreSQL";

    private static string GenerateCreateTablePgSql(DomainCrud crud, IEnumerable<DomainCrudVersionColumn> cols)
    {
        var schema = ResolveSchema(crud.ApplicationId, crud.TenantId);

        var sb = new StringBuilder();
        var table = $"{Q(schema)}.{Q(crud.TableName)}";
        var tblName = crud.TableName;

        sb.AppendLine($"CREATE TABLE IF NOT EXISTS {table} (");

        var fixedCols = new List<string>
        {
            $"    {Q("ID")} uuid NOT NULL DEFAULT gen_random_uuid()",
            $"    {Q("CORRELATION_ID")} uuid NOT NULL",
            $"    {Q("TENANT_ID")} uuid NOT NULL",
            $"    {Q("ACTIVE")} boolean NOT NULL DEFAULT true",
            $"    {Q("DELETED")} boolean NOT NULL DEFAULT false",
            $"    {Q("CREATED")} date NOT NULL DEFAULT (now()::date)",
            $"    {Q("CREATED_TIME")} time without time zone NOT NULL DEFAULT (now()::time)",
            $"    {Q("CREATED_BY")} uuid NULL",
            $"    {Q("UPDATED")} date NULL",
            $"    {Q("UPDATED_TIME")} time without time zone NULL",
            $"    {Q("UPDATED_BY")} uuid NULL",
            $"    {Q("TEST")} boolean NOT NULL DEFAULT false"
        };

        if (crud.Compensatible)
        {
            fixedCols.Add($"    {Q("C_STATUS")} varchar(2) NOT NULL DEFAULT 'N'");
        }

        foreach (var line in fixedCols)
        {
            sb.AppendLine(line + ",");
        }

        var list = cols.ToList();
        for (var i = 0; i < list.Count; i++)
        {
            var c = list[i];
            var tail = i < list.Count - 1 ? "," : "";
            sb.AppendLine($"    {Q(c.ColumnName)} {ToPgSqlType(c)}{tail}");
        }

        sb.AppendLine($",   CONSTRAINT {Q($"PK_{tblName}")} PRIMARY KEY ({Q("ID")})");
        sb.AppendLine(");");

        return sb.ToString();
    }

    private static string GenerateDiffPgSql(DomainCrud crud, IEnumerable<DomainCrudVersionColumn> prevCols, DomainCrudVersionColumn[] newCols)
    {
        var schema = ResolveSchema(crud.ApplicationId, crud.TenantId);

        var sb = new StringBuilder();
        var table = $"{Q(schema)}.{Q(crud.TableName)}";

        sb.AppendLine(GenerateCreateTablePgSql(crud, newCols));

        var prevDict = prevCols.ToDictionary(c => c.ColumnName, StringComparer.OrdinalIgnoreCase);
        var newDict = newCols.ToDictionary(c => c.ColumnName, StringComparer.OrdinalIgnoreCase);

        foreach (var add in newDict.Keys.Except(prevDict.Keys, StringComparer.OrdinalIgnoreCase))
        {
            var c = newDict[add];

            sb.AppendLine($"ALTER TABLE {table} ADD COLUMN IF NOT EXISTS {Q(c.ColumnName)} {ToPgSqlType(c)};");
        }

        foreach (var drop in prevDict.Keys.Except(newDict.Keys, StringComparer.OrdinalIgnoreCase))
        {
            var c = prevDict[drop];

            sb.AppendLine($"ALTER TABLE {table} DROP COLUMN IF EXISTS {Q(c.ColumnName)};");
        }

        foreach (var common in newDict.Keys.Intersect(prevDict.Keys, StringComparer.OrdinalIgnoreCase))
        {
            var oldC = prevDict[common];
            var newC = newDict[common];

            if (!ColumnSignatureEquals(oldC, newC))
            {
                sb.AppendLine($"ALTER TABLE {table} ALTER COLUMN {Q(newC.ColumnName)} TYPE {ToPgSqlType(newC)};");
            }
            else if (newC.DataTypeId == Ids.DataType.DateTime)
            {
                sb.AppendLine(GenerateTimestampToUtcPgSql(schema, crud.TableName, newC.ColumnName));
            }
        }

        if (crud.Compensatible)
        {
            sb.AppendLine($"ALTER TABLE {table} ADD COLUMN IF NOT EXISTS {Q("C_STATUS")} varchar(2) NOT NULL DEFAULT 'N';");
        }

        return sb.ToString();
    }

    private static string GenerateTimestampToUtcPgSql(string schema, string tableName, string columnName)
    {
        var table = $"{Q(schema)}.{Q(tableName)}";
        var column = Q(columnName);

        return $"DO $$ BEGIN IF EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = '{Literal(schema)}' AND table_name = '{Literal(tableName)}' AND column_name = '{Literal(columnName)}' AND data_type = 'timestamp without time zone') THEN ALTER TABLE {table} ALTER COLUMN {column} TYPE timestamp with time zone USING {column} AT TIME ZONE 'UTC'; END IF; END $$;";
    }

    private static string Literal(string value) => value.Replace("'", "''");

    private static string ToPgSqlType(DomainCrudVersionColumn c)
    {
        if (c.DataTypeId == Ids.DataType.String)
        {
            if (c.MaxLength is > 0)
            {
                return $"varchar({c.MaxLength.Value})";
            }

            return "text";
        }

        if (c.DataTypeId == Ids.DataType.Guid)
        {
            return "uuid";
        }

        if (c.DataTypeId == Ids.DataType.Integer)
        {
            return "integer";
        }

        if (c.DataTypeId == Ids.DataType.Decimal)
        {
            return "numeric(18,2)";
        }

        if (c.DataTypeId == Ids.DataType.Boolean)
        {
            return "boolean";
        }

        if (c.DataTypeId == Ids.DataType.DateTime)
        {
            return "timestamp with time zone";
        }

        if (c.DataTypeId == Ids.DataType.DateOnly)
        {
            return "date";
        }

        if (c.DataTypeId == Ids.DataType.TimeOnly)
        {
            return "time without time zone";
        }

        if (c.DataTypeId == Ids.DataType.Object)
        {
            return "jsonb";
        }

        return "text";
    }

    private static string Q(string ident) => $"\"{ident.Replace("\"", "\"\"")}\"";

    private static string GenerateCreateTableMsSql(DomainCrud crud, IEnumerable<DomainCrudVersionColumn> cols)
    {
        var schema = ResolveSchema(crud.ApplicationId, crud.TenantId);

        var sb = new StringBuilder();
        var table = $"[{schema}].[{Safe(crud.TableName)}]";

        sb.AppendLine($"IF OBJECT_ID(N'{table}', N'U') IS NULL");
        sb.AppendLine("BEGIN");
        sb.AppendLine($"    CREATE TABLE {table} (");

        var fixedCols = new List<string>
        {
            "        [ID] uniqueidentifier NOT NULL CONSTRAINT [DF_" + Safe(crud.TableName) + "_ID] DEFAULT NEWID()",
            "        [CORRELATION_ID] uniqueidentifier NOT NULL",
            "        [TENANT_ID] uniqueidentifier NOT NULL",
            "        [ACTIVE] bit NOT NULL CONSTRAINT [DF_" + Safe(crud.TableName) + "_ACTIVE] DEFAULT (1)",
            "        [DELETED] bit NOT NULL CONSTRAINT [DF_" + Safe(crud.TableName) + "_DELETED] DEFAULT (0)",
            "        [CREATED] date NOT NULL CONSTRAINT [DF_" + Safe(crud.TableName) + "_CREATED] DEFAULT (CAST(GETDATE() AS date))",
            "        [CREATED_TIME] time(7) NOT NULL CONSTRAINT [DF_" + Safe(crud.TableName) + "_CREATED_TIME] DEFAULT (CAST(GETDATE() AS time))",
            "        [CREATED_BY] uniqueidentifier NULL",
            "        [UPDATED] date NULL",
            "        [UPDATED_TIME] time(7) NULL",
            "        [UPDATED_BY] uniqueidentifier NULL",
            "        [TEST] bit NOT NULL CONSTRAINT [DF_" + Safe(crud.TableName) + "_TEST] DEFAULT (0)"
        };

        if (crud.Compensatible)
        {
            fixedCols.Add("        [C_STATUS] varchar(2) NOT NULL CONSTRAINT [DF_" + Safe(crud.TableName) + "_CSTATUS] DEFAULT ('N')");
        }

        foreach (var line in fixedCols)
        {
            sb.AppendLine(line + ",");
        }

        var list = cols.ToList();
        for (var i = 0; i < list.Count; i++)
        {
            var c = list[i];
            var tail = i < list.Count - 1 ? "," : "";
            sb.AppendLine($"        [{Safe(c.ColumnName)}] {ToMsSqlType(c)} NULL{tail}");
        }

        sb.AppendLine($"        ,CONSTRAINT [PK_{Safe(crud.TableName)}] PRIMARY KEY CLUSTERED ([ID] ASC)");
        sb.AppendLine("    );");
        sb.AppendLine("END;");

        return sb.ToString();
    }

    private static string GenerateDiffMsSql(DomainCrud crud, IEnumerable<DomainCrudVersionColumn> prevCols, DomainCrudVersionColumn[] newCols)
    {
        var schema = ResolveSchema(crud.ApplicationId, crud.TenantId);

        var sb = new StringBuilder();
        var table = $"[{schema}].[{Safe(crud.TableName)}]";

        sb.AppendLine($"IF OBJECT_ID(N'{table}', N'U') IS NULL");
        sb.AppendLine("BEGIN");
        sb.Append(GenerateCreateTableMsSql(crud, newCols));
        sb.AppendLine("    RETURN;");
        sb.AppendLine("END;");

        var prevDict = prevCols.ToDictionary(c => c.ColumnName, StringComparer.OrdinalIgnoreCase);
        var newDict = newCols.ToDictionary(c => c.ColumnName, StringComparer.OrdinalIgnoreCase);

        foreach (var add in newDict.Keys.Except(prevDict.Keys, StringComparer.OrdinalIgnoreCase))
        {
            var c = newDict[add];

            sb.AppendLine($"IF COL_LENGTH(N'{table}', N'{Safe(c.ColumnName)}') IS NULL");
            sb.AppendLine($"    ALTER TABLE {table} ADD [{Safe(c.ColumnName)}] {ToMsSqlType(c)} NULL;");
        }

        foreach (var drop in prevDict.Keys.Except(newDict.Keys, StringComparer.OrdinalIgnoreCase))
        {
            var c = prevDict[drop];

            sb.AppendLine($"IF COL_LENGTH(N'{table}', N'{Safe(c.ColumnName)}') IS NOT NULL");
            sb.AppendLine($"    ALTER TABLE {table} DROP COLUMN [{Safe(c.ColumnName)}];");
        }

        foreach (var common in newDict.Keys.Intersect(prevDict.Keys, StringComparer.OrdinalIgnoreCase))
        {
            var oldC = prevDict[common];
            var newC = newDict[common];

            if (!ColumnSignatureEquals(oldC, newC))
            {
                sb.AppendLine($"IF COL_LENGTH(N'{table}', N'{Safe(newC.ColumnName)}') IS NOT NULL");
                sb.AppendLine($"    ALTER TABLE {table} ALTER COLUMN [{Safe(newC.ColumnName)}] {ToMsSqlType(newC)} NULL;");
            }
        }

        if (crud.Compensatible)
        {
            sb.AppendLine($"IF COL_LENGTH(N'{table}', N'C_STATUS') IS NULL");
            sb.AppendLine($"    ALTER TABLE {table} ADD [C_STATUS] varchar(2) NOT NULL CONSTRAINT [DF_{Safe(crud.TableName)}_CSTATUS2] DEFAULT ('N');");
        }

        return sb.ToString();
    }

    private static string ToMsSqlType(DomainCrudVersionColumn c)
    {
        if (c.DataTypeId == Ids.DataType.String)
        {
            var len = c.MaxLength is > 0 ? c.MaxLength.Value.ToString() : "MAX";

            return $"nvarchar({len})";
        }

        if (c.DataTypeId == Ids.DataType.Guid)
        {
            return "uniqueidentifier";
        }

        if (c.DataTypeId == Ids.DataType.Integer)
        {
            return "int";
        }

        if (c.DataTypeId == Ids.DataType.Decimal)
        {
            return "decimal(18,2)";
        }

        if (c.DataTypeId == Ids.DataType.Boolean)
        {
            return "bit";
        }

        if (c.DataTypeId == Ids.DataType.DateTime)
        {
            return "datetime2(7)";
        }

        if (c.DataTypeId == Ids.DataType.DateOnly)
        {
            return "date";
        }

        if (c.DataTypeId == Ids.DataType.TimeOnly)
        {
            return "time(7)";
        }

        if (c.DataTypeId == Ids.DataType.Object)
        {
            return "nvarchar(MAX)";
        }

        return "nvarchar(MAX)";
    }

    private static readonly HashSet<string> BaseApiProperties = new(StringComparer.OrdinalIgnoreCase)
    {
        "id","correlationId","tenantId","active","deleted",
        "created","createdTime","createdBy","updated","updatedTime","updatedBy","test",
        "cStatus"
    };

    private static (Dictionary<string, string> api2db, Dictionary<string, string> db2api) BuildMaps(DomainCrudVersion version, bool compensatible)
    {
        var api2db = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["id"] = "ID",
            ["correlationId"] = "CORRELATION_ID",
            ["tenantId"] = "TENANT_ID",
            ["active"] = "ACTIVE",
            ["deleted"] = "DELETED",
            ["created"] = "CREATED",
            ["createdTime"] = "CREATED_TIME",
            ["createdBy"] = "CREATED_BY",
            ["updated"] = "UPDATED",
            ["updatedTime"] = "UPDATED_TIME",
            ["updatedBy"] = "UPDATED_BY",
            ["test"] = "TEST"
        };

        if (compensatible)
        {
            api2db["cStatus"] = "C_STATUS";
            api2db["compensationSessionId"] = "COMPENSATION_SESSION_ID";
        }

        foreach (var c in version.DomainCrudVersionColumns)
        {
            api2db[c.PropertyName] = c.ColumnName;
        }

        var db2Api = api2db.ToDictionary(kv => kv.Value, kv => kv.Key, StringComparer.OrdinalIgnoreCase);

        return (api2db, db2Api);
    }

    private static string QuotePg(string ident) => $"\"{ident.Replace("\"", "\"\"")}\"";

    private static string QuoteMs(string ident) => $"[{ident.Replace("]", "]]")}]";

    private static string NowDateSql(string db) => db == DbTypePostgresql ? "now()::date" : "CAST(GETDATE() AS date)";

    private static string NowTimeSql(string db) => db == DbTypePostgresql ? "now()::time" : "CAST(GETDATE() AS time)";

    private static string ResolveSchema(Guid applicationId, Guid tenantId) =>
        CrudSchemaHelper.ResolveSchema(applicationId, tenantId);

    private static string GenerateEnsureSchemaPgSql(string schema) => $"CREATE SCHEMA IF NOT EXISTS {Q(schema)};";

    private static string GenerateEnsurePgcryptoPgSql() => "CREATE EXTENSION IF NOT EXISTS \"pgcrypto\";";

    private static string GenerateEnsureSchemaMsSql(string schema)
    {
        var s = Safe(schema);

        return
$@"IF SCHEMA_ID(N'{s}') IS NULL
BEGIN
    EXEC('CREATE SCHEMA [{s}] AUTHORIZATION [dbo]');
END;
";
    }

    private static bool ColumnSignatureEquals(DomainCrudVersionColumn a, DomainCrudVersionColumn b) => a.DataTypeId == b.DataTypeId && (a.MaxLength ?? -1) == (b.MaxLength ?? -1);
    private static string Safe(string identifier) => identifier.Replace("]", "]]");

    private static bool TryGetGuid(IDictionary<string, object?> dict, string key, out Guid guid)
    {
        guid = Guid.Empty;

        if (!dict.TryGetValue(key, out var v) || v is null)
        {
            return false;
        }

        if (v is Guid g)
        {
            guid = g;

            return true;
        }

        return Guid.TryParse(v.ToString(), out guid);
    }

    private static object? NormalizeValue(Guid dataTypeId, object? value)
    {
        if (value is null)
        {
            return null;
        }

        if (dataTypeId == Ids.DataType.Guid)
        {
            if (value is Guid g)
            {
                return g;
            }

            if (Guid.TryParse(value.ToString(), out var gg))
            {
                return gg;
            }

            throw new ArgumentException("Invalid Guid");
        }

        if (dataTypeId == Ids.DataType.Integer)
        {
            if (value is int i)
            {
                return i;
            }

            if (int.TryParse(value.ToString(), out var ii))
            {
                return ii;
            }

            throw new ArgumentException("Invalid Integer");
        }

        if (dataTypeId == Ids.DataType.Decimal)
        {
            if (value is decimal d)
            {
                return d;
            }

            if (decimal.TryParse(value.ToString(), out var dd))
            {
                return dd;
            }

            throw new ArgumentException("Invalid Decimal");
        }

        if (dataTypeId == Ids.DataType.Boolean)
        {
            if (value is bool b)
            {
                return b;
            }

            if (bool.TryParse(value.ToString(), out var bb))
            {
                return bb;
            }

            throw new ArgumentException("Invalid Boolean");
        }

        if (dataTypeId == Ids.DataType.DateOnly)
        {
            if (value is DateOnly d)
            {
                return d;
            }

            if (value is DateTime dateTime)
            {
                return DateOnly.FromDateTime(dateTime);
            }

            if (DateOnly.TryParse(value.ToString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var dd))
            {
                return dd;
            }

            if (TryParseUtc(value.ToString(), out var instant))
            {
                return DateOnly.FromDateTime(UserTimeZone.ToUserTime(instant, UserTimeZone.Current ?? UserTimeZone.Resolve(UserTimeZone.DefaultTimeZoneId)));
            }

            throw new ArgumentException("Invalid DateOnly");
        }

        if (dataTypeId == Ids.DataType.TimeOnly)
        {
            if (value is TimeOnly t)
            {
                return t;
            }

            if (TimeOnly.TryParse(value.ToString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var tt))
            {
                return tt;
            }

            if (DateTime.TryParse(value.ToString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt))
            {
                return TimeOnly.FromDateTime(dt);
            }

            throw new ArgumentException("Invalid TimeOnly");
        }

        if (dataTypeId == Ids.DataType.DateTime)
        {
            if (value is DateTime dt)
            {
                return UserTimeZone.AsUtc(dt);
            }

            if (value is DateTimeOffset dto)
            {
                return dto.UtcDateTime;
            }

            if (TryParseUtc(value.ToString(), out var utc))
            {
                return utc;
            }

            throw new ArgumentException("Invalid DateTime");
        }

        return value;
    }

    private static bool TryParseUtc(string? raw, out DateTime utc)
    {
        if (DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed))
        {
            utc = parsed.UtcDateTime;

            return true;
        }

        utc = default;

        return false;
    }

    private async Task<DomainCrudVersion?> FindPublishedVersionAsync(string code, CancellationToken ct)
    {
        return await DbContext.DomainCrudVersions
            .Include(s => s.DomainCrudVersionColumns)
            .Include(s => s.DomainCrud)
            .Include(s => s.DomainCrudVersionPartialUpdates)
                .ThenInclude(p => p.Columns)
                .ThenInclude(c => c.CrudVersionColumn)
            .Where(x => DbContext.DomainCruds.Any(dc => dc.Id == x.CrudId && dc.Code == code))
            .OrderByDescending(x => x.Version)
            .FirstOrDefaultAsync(ct);
    }

    private async Task<DomainCrudVersion> GetVersionByCodeAsync(string code, CancellationToken ct)
    {
        var version = await FindPublishedVersionAsync(code, ct);

        return version ?? throw new InvalidOperationException("No version published for code");
    }

    private async Task<(DomainCrudVersion? Version, ApiResponse? Error)> TryGetPublishedVersionAsync(string code, CancellationToken ct)
    {
        var version = await FindPublishedVersionAsync(code, ct);

        if (version is not null)
        {
            return (version, null);
        }

        var response = new ApiResponse();
        await AddMessage(response, "crud_not_published", ct);

        return (null, response);
    }

    private async Task<Guid> CreateInternalAsync(DomainCrudVersion version, Guid? id, IDictionary<string, object?> data, CancellationToken ct)
    {
        var compensatible = version.DomainCrud?.Compensatible == true;
        var (api2db, _) = BuildMaps(version, compensatible);

        var dbType = _configuration.GetDatabaseType();
        var schema = ResolveSchema(version.ApplicationId, version.TenantId);
        var table = dbType == DbTypePostgresql ? $"{QuotePg(schema)}.{QuotePg(version.TableName)}" : $"[{schema}].[{version.TableName}]";

        var dynDict = version.DomainCrudVersionColumns.ToDictionary(c => c.PropertyName, StringComparer.OrdinalIgnoreCase);
        var includeProps = data.Keys.Where(k => dynDict.ContainsKey(k)).ToList();

        var newId = id ?? GuidGenerator.New();

        var colSql = new StringBuilder();
        var valSql = new StringBuilder();
        var paramNames = new List<string>();
        var paramValues = new List<object?>();
        var p = 0;

        colSql.Append($"{Quote(api2db["id"])},{Quote(api2db["correlationId"])},{Quote(api2db["tenantId"])},{Quote(api2db["active"])},{Quote(api2db["deleted"])},{Quote(api2db["createdBy"])},{Quote(api2db["created"])},{Quote(api2db["createdTime"])},{Quote(api2db["test"])}");

        AddParam(newId);
        AddParam(CorrelationContext.CorrelationId);
        AddParam(CorrelationContext.TenantId);
        AddParam(true);
        AddParam(false);
        AddParam(CorrelationContext.User?.Id);
        AddParam(false);

        valSql.Append($"{paramNames[0]},{paramNames[1]},{paramNames[2]},{paramNames[3]},{paramNames[4]},{paramNames[5]},{NowDateSql(dbType)},{NowTimeSql(dbType)},{paramNames[6]}");

        if (compensatible)
        {
            colSql.Append($",{Quote(api2db["cStatus"])}");
            var session = CorrelationContext.CompensationSessionId;

            if (session.HasValue)
            {
                AddParam(CompensationStatusCodes.Insert);
            }
            else
            {
                AddParam(CompensationStatusCodes.Committed);
            }

            valSql.Append($",{paramNames[^1]}");
        }

        foreach (var prop in includeProps)
        {
            var meta = dynDict[prop];
            var norm = NormalizeValue(meta.DataTypeId, data[prop]);

            colSql.Append($",{Quote(api2db[prop])}");

            AddParam(norm);

            valSql.Append($",{paramNames[^1]}");
        }

        var sql = $"INSERT INTO {table} ({colSql}) VALUES ({valSql});";

        await ExecuteSqlAsync(sql, paramValues, ct);

        if (compensatible && CorrelationContext.CompensationSessionId is { } sess && sess != Guid.Empty)
        {
            var newJson = await GetCrudRowJsonUnfilteredAsync(version, newId, ct);
            await AppendCrudCompensationSnapshotIfNeededAsync(version, CompensationSnapshotOperationType.Insert, newId, null, newJson, ct);
        }

        return newId;

        void AddParam(object? v) { paramNames.Add($"@p{p}"); paramValues.Add(v); p++; }

        string Quote(string s) => dbType == DbTypePostgresql ? QuotePg(s) : QuoteMs(s);
    }

    private async Task<int> UpdateInternalAsync(DomainCrudVersion version, Guid id, IDictionary<string, object?> data, CancellationToken ct)
    {
        var compensatible = version.DomainCrud?.Compensatible == true;
        string? oldJson = null;

        if (compensatible && CorrelationContext.CompensationSessionId is { } sx && sx != Guid.Empty)
        {
            oldJson = await GetCrudRowJsonUnfilteredAsync(version, id, ct);
        }

        var (api2db, _) = BuildMaps(version, compensatible);

        var dbType = _configuration.GetDatabaseType();
        var schema = ResolveSchema(version.ApplicationId, version.TenantId);
        var table = dbType == DbTypePostgresql ? $"{QuotePg(schema)}.{QuotePg(version.TableName)}" : $"[{schema}].[{version.TableName}]";

        var dynDict = version.DomainCrudVersionColumns.ToDictionary(c => c.PropertyName, StringComparer.OrdinalIgnoreCase);

        var set = new StringBuilder();
        var parms = new List<object?>
        {
            id,
            CorrelationContext.User?.Id
        };
        var p = 2;

        set.Append($"{Quote(api2db["updatedBy"])} = @p1, {Quote(api2db["updated"])} = {NowDateSql(dbType)}, {Quote(api2db["updatedTime"])} = {NowTimeSql(dbType)}");

        foreach (var (key, value) in data)
        {
            if (!dynDict.TryGetValue(key, out var meta))
            {
                if (BaseApiProperties.Contains(key))
                {
                }

                continue;
            }

            var norm = NormalizeValue(meta.DataTypeId, value);

            set.Append($", {Quote(api2db[key])} = @p{p}");
            parms.Add(norm);
            p++;
        }

        if (compensatible && CorrelationContext.CompensationSessionId is { } sessU && sessU != Guid.Empty)
        {
            set.Append($", {Quote(api2db["cStatus"])} = @p{p}");
            parms.Add(CompensationStatusCodes.Update);
            p++;
        }

        if (p == 2 && set.Length == 2)
        {
            return 0;
        }

        var sql = $"UPDATE {table} SET {set} WHERE {Quote(api2db["id"])} = @p0 AND {Quote(api2db["deleted"])} = {(dbType == DbTypePostgresql ? "false" : "0")}";

        var affected = await ExecuteSqlAsync(sql, parms, ct);

        if (oldJson is not null && affected > 0 && CorrelationContext.CompensationSessionId is { } sessSnap && sessSnap != Guid.Empty)
        {
            var newJson = await GetCrudRowJsonUnfilteredAsync(version, id, ct);
            await AppendCrudCompensationSnapshotIfNeededAsync(version, CompensationSnapshotOperationType.Update, id, oldJson, newJson, ct);
        }

        return affected;

        string Quote(string s) => dbType == DbTypePostgresql ? QuotePg(s) : QuoteMs(s);
    }
}