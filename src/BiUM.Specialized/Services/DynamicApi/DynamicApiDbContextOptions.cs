using Microsoft.EntityFrameworkCore;
using System;
using System.Data.Common;

namespace BiUM.Specialized.Services.DynamicApi;

public static class DynamicApiDbContextOptions
{
    public static void ConfigureForHandler(DbContextOptionsBuilder builder, IDynamicApiExecutionContext ctx)
    {
        if (ctx is not IDynamicApiRuntimeInternals runtime)
        {
            throw new InvalidOperationException("dynamic_api_invalid_context");
        }

        var database = ctx.Db.Database;

        if (!database.IsRelational())
        {
            throw new InvalidOperationException("dynamic_api_relational_database_required");
        }

        database.OpenConnection();

        Configure(builder, runtime.DatabaseType, database.GetDbConnection(), runtime.CommandTimeoutSeconds);

        _ = builder.AddInterceptors(
            new DynamicTableSaveChangesInterceptor(ctx, runtime),
            new DynamicTableCommandInterceptor(ctx));
    }

    public static void Configure(DbContextOptionsBuilder builder, string databaseType, DbConnection connection, int commandTimeoutSeconds)
    {
        var timeout = commandTimeoutSeconds > 0 ? commandTimeoutSeconds : (int?)null;

        if (string.Equals(databaseType, DynamicApiSchemaRules.DbTypePostgresql, StringComparison.OrdinalIgnoreCase))
        {
            _ = builder.UseNpgsql(connection, o => o.CommandTimeout(timeout));

            return;
        }

        if (string.Equals(databaseType, DynamicApiSchemaRules.DbTypeSqlite, StringComparison.OrdinalIgnoreCase))
        {
            _ = builder.UseSqlite(connection, o => o.CommandTimeout(timeout));

            return;
        }

        _ = builder.UseSqlServer(connection, o => o.CommandTimeout(timeout));
    }
}