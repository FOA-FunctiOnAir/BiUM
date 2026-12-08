using BiUM.Core.Authorization;
using BiUM.Core.Database;
using BiUM.Core.Locking;
using BiUM.Core.MessageBroker.EntityEvents;
using BiUM.Specialized.Database;
using BiUM.Specialized.Middlewares;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Hosting;
using System;
using System.Threading.Tasks;

namespace Microsoft.Extensions.DependencyInjection;

public static partial class ApplicationExtensions
{
    public static WebApplication UseSpecialized(this WebApplication app)
    {
        CorrelationContextLanguage.Configure(app.Services.GetRequiredService<ICorrelationContextAccessor>());
        CorrelationContextTimeZone.Configure(app.Services.GetRequiredService<ICorrelationContextAccessor>());

        _ = app.UseMiddleware<RequestTransactionMiddleware>();

        if (app.Environment.IsDevelopment())
        {
            app.UseMigrationsEndPoint();
        }

        app.UseStaticFiles();

        return app;
    }

    public static Task InitialiseDatabase(this IServiceProvider serviceProvider)
    {
        var initialiser = serviceProvider.GetRequiredService<IDbContextInitialiser>();

        return serviceProvider.GetService<IDistributedLock>()
            .RunExclusiveAsync(StartupLocks.Database, StartupLocks.Timeout, () => initialiser.InitialiseAsync());
    }

    public static Task SyncDatabase(this IServiceProvider serviceProvider)
    {
        var initialiser = serviceProvider.GetRequiredService<IDbContextInitialiser>();
        var runner = serviceProvider.GetRequiredService<ITransactionalUnitOfWorkRunner>();

        var dbContext = serviceProvider.GetService<IDbContext>();

        return serviceProvider.GetService<IDistributedLock>()
            .RunExclusiveAsync(StartupLocks.Seed, StartupLocks.Timeout, () => runner.RunAsync(async () =>
            {
                using var entityEventSuppression = EntityEventSuppressionScope.Begin();

                await initialiser.SeedAsync();

                if (dbContext is not null)
                {
                    _ = await BiUMTranslationSeeder.SeedAsync(dbContext, serviceProvider.GetServices<IBiUMTranslationSeedSource>());
                }
            }));
    }
}