using BiUM.Bolt.Database;
using BiUM.Bolt.Services;
using BiUM.Core.Common.Configs;
using BiUM.Core.Common.Exceptions;
using BiUM.Specialized.Database;
using BiUM.Specialized.Interceptors;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace Microsoft.Extensions.DependencyInjection;

public static partial class ConfigureApp
{
    public static IServiceCollection AddBolt<TDbContext, TDbContextInitialiser>(
        this IServiceCollection services,
        IConfiguration configuration
    )
        where TDbContext : DbContext
        where TDbContextInitialiser : class, IBoltDbContextInitialiser
    {
        var section = configuration.GetSection(BoltOptions.Name);

        var boltOptions = section.Get<BoltOptions>() ?? throw new ApplicationStartupException(nameof(BoltOptions));

        var environment = configuration.GetSection(BiAppOptions.Name)[nameof(BiAppOptions.Environment)];
        var mainDatabaseName = BoltDatabaseExtensions.TryGetMainDatabaseName(configuration);

        boltOptions.Environment = environment;
        boltOptions.MainDatabaseName = mainDatabaseName;

        services.Configure<BoltOptions>(section);
        services.PostConfigure<BoltOptions>(options =>
        {
            options.Environment = environment;
            options.MainDatabaseName = mainDatabaseName;
        });

        services.AddSingleton<BoltBulkPushJobStore>();
        services.AddSingleton<BoltBulkPushJobRunner>();
        services.AddScoped<IBoltBulkPushService, BoltBulkPushService>();

        if (!boltOptions.Enable)
        {
            return services;
        }

        var boltDatabaseName = boltOptions.BoltDatabaseName;

        if (string.IsNullOrWhiteSpace(boltDatabaseName))
        {
            return services;
        }

        var connectionString = string.Format(boltOptions.ConnectionString, boltDatabaseName);

        services.AddBoltDbContext<TDbContext>(configuration, connectionString);

        services.AddScoped<IBoltDbContextInitialiser, TDbContextInitialiser>();
        services.AddScoped<BoltEntitySaveChangesInterceptor>();
        services.AddScoped<IBaseBoltDbContext>(provider => (IBaseBoltDbContext)provider.GetRequiredService<TDbContext>());

        services.AddScoped<IBoltBaseTablesService, BoltBaseTablesService>();
        services.AddScoped<IBoltPushSource, DomainTranslationBoltPushSource>();
        services.AddScoped<IBoltPushSource, DomainCrudBoltPushSource>();
        services.AddScoped<IBoltPushSource, DomainDynamicApiBoltPushSource>();

        services.AddHostedService<BoltEqualizeHostedService>();

        if (boltOptions.CanWrite)
        {
            services.AddHealthChecks().AddDbContextCheck<TDbContext>();
        }

        return services;
    }

    public static IServiceCollection AddBoltPushSource<TSource>(this IServiceCollection services)
        where TSource : class, IBoltPushSource
    {
        services.AddScoped<IBoltPushSource, TSource>();

        return services;
    }
}