using BiUM.Bolt.Database;
using BiUM.Bolt.Services;
using BiUM.Core.Common.Configs;
using BiUM.Core.Common.Exceptions;
using BiUM.Infrastructure.Common.Models;
using BiUM.Specialized.Database;
using BiUM.Specialized.Interceptors;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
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
        services.AddScoped<IBoltEntityService, BoltEntityService>();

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