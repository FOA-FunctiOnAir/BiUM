using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Specialized.Database;

public static class EfDatabaseInitialiser
{
    public static async Task InitialiseSchemaAsync(
        DbContext dbContext,
        IConfiguration configuration,
        string? migrationsAssemblySuffix,
        CancellationToken cancellationToken = default)
    {
        if (EfMigrationsAssemblyResolver.ShouldUseMigrations(configuration, migrationsAssemblySuffix))
        {
            var commandTimeout = dbContext.Database.GetCommandTimeout();

            dbContext.Database.SetCommandTimeout(0);

            try
            {
                await dbContext.Database.MigrateAsync(cancellationToken);
            }
            finally
            {
                dbContext.Database.SetCommandTimeout(commandTimeout);
            }
        }
        else
        {
            await dbContext.Database.EnsureCreatedAsync(cancellationToken);
        }
    }
}