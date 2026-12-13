using BiUM.Bolt.Database;
using BiUM.Bolt.Interceptors;
using BiUM.Bolt.Services;
using BiUM.Core.Common.Configs;
using BiUM.Core.Common.Exceptions;
using BiUM.Infrastructure.Common.Models;
using BiUM.Specialized.Database;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection.Extensions;
using System;
using System.Linq.Expressions;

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

        var boltOptions = section.Get<BoltOptions>() ?? throw new ApplicationStartupException(
            $"Configuration section '{BoltOptions.Name}' is missing. Add it to appsettings (in cluster environments: charts/services/<env>/<service>/values.yaml) with " +
            $"{nameof(BoltOptions.Enable)}, {nameof(BoltOptions.Branch)}, {nameof(BoltOptions.Server)} and {nameof(BoltOptions.ConnectionString)}; set {nameof(BoltOptions.Enable)} to false when Bolt is not used");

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

        services.AddSingleton<BoltStatusStore>();
        services.AddSingleton<IBoltStatusReader>(provider => provider.GetRequiredService<BoltStatusStore>());
        services.AddSingleton<BoltBulkPushJobStore>();
        services.AddSingleton<BoltBulkPushJobRunner>();
        services.AddSingleton<BoltCompareJobRunner>();
        services.AddSingleton<BoltEqualizeRunner>();
        services.AddScoped<IBoltBulkPushService, BoltBulkPushService>();
        services.AddScoped<IBoltCompareService, BoltCompareService>();
        services.AddScoped<IBoltEqualizeService, BoltEqualizeService>();
        services.AddScoped<IBoltEntityService, BoltEntityService>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBiUMTranslationSeedSource, BoltTranslationSeedData>());

        if (!boltOptions.Enable)
        {
            return services;
        }

        var boltDatabaseName = boltOptions.BoltDatabaseName;

        if (string.IsNullOrWhiteSpace(boltDatabaseName))
        {
            return services;
        }

        if (string.IsNullOrWhiteSpace(boltOptions.ConnectionString))
        {
            throw new ApplicationStartupException($"'{BoltOptions.Name}:{nameof(BoltOptions.ConnectionString)}' is empty while '{BoltOptions.Name}:{nameof(BoltOptions.Enable)}' is true");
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

        services.AddSingleton<BoltCacheCleaner>();
        services.AddHostedService<BoltEqualizeHostedService>();

        if (boltOptions.CanWrite)
        {
            services.AddHealthChecks().AddDbContextCheck<TDbContext>();
        }

        return services;
    }

    public static IServiceCollection AddBoltCacheKeep(this IServiceCollection services, params string[] patterns)
    {
        services.Configure<BoltCacheOptions>(options =>
        {
            foreach (var pattern in patterns)
            {
                if (!string.IsNullOrWhiteSpace(pattern) && !options.KeepPatterns.Contains(pattern))
                {
                    options.KeepPatterns.Add(pattern);
                }
            }
        });

        return services;
    }

    public static IServiceCollection AddBoltPushSource<TSource>(this IServiceCollection services)
        where TSource : class, IBoltPushSource
    {
        services.AddScoped<IBoltPushSource, TSource>();

        return services;
    }

    public static IServiceCollection AddBoltEntityPushSource<TEntity>(this IServiceCollection services, int order, string? name = null)
        where TEntity : class, IEntity
    {
        services.AddSingleton(new BoltEntityPushSourceDefinition<TEntity>(name ?? typeof(TEntity).Name, order));
        services.AddScoped<IBoltPushSource, BoltEntityPushSource<TEntity>>();

        return services;
    }

    public static IServiceCollection AddBoltTreePushSource<TEntity>(this IServiceCollection services, int order, string? name = null)
        where TEntity : class, IEntity
    {
        services.AddSingleton(new BoltEntityPushSourceDefinition<TEntity>(name ?? typeof(TEntity).Name, order));
        services.AddScoped<IBoltPushSource, BoltTreePushSource<TEntity>>();

        return services;
    }

    public static IServiceCollection AddBoltChildPushSource<TEntity, TChild>(this IServiceCollection services, int order, Expression<Func<TChild, Guid>> parentKey, string? name = null)
        where TEntity : class, IEntity
        where TChild : class, IEntity
    {
        services.AddSingleton(new BoltChildPushSourceDefinition<TEntity, TChild>(name ?? typeof(TEntity).Name, order, parentKey));
        services.AddScoped<IBoltPushSource, BoltChildPushSource<TEntity, TChild>>();

        return services;
    }

    public static IServiceCollection AddBoltEntityPushSource<TEntity, TTranslation>(this IServiceCollection services, int order, string? name = null)
        where TEntity : class, IEntity
        where TTranslation : TranslationBaseEntity
    {
        services.AddSingleton(new BoltEntityPushSourceDefinition<TEntity>(name ?? typeof(TEntity).Name, order));
        services.AddScoped<IBoltPushSource, BoltEntityPushSource<TEntity, TTranslation>>();

        return services;
    }
}