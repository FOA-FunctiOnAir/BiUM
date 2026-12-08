using BiUM.Contract.Models.MessageBroker;
using BiUM.Core.Common.Configs;
using BiUM.Core.Extensions;
using BiUM.Infrastructure.Common.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using System;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;

namespace BiUM.Specialized.Database;

public static partial class Extensions
{
    public static IServiceCollection AddDatabase<TDbContext, TDbContextInitialiser>(
        this IServiceCollection services, IConfiguration configuration
    )
        where TDbContext : DbContext, IDbContext
        where TDbContextInitialiser : class
    {
        Action<DbContextOptionsBuilder>? configureOptions = null;

        var databaseOptions = configuration.GetDatabaseOptions();

        if (databaseOptions.Type == DatabaseTypes.InMemory)
        {
            configureOptions = options =>
                options.UseInMemoryDatabase("InMemoryDb");
        }
        else if (databaseOptions.Type == DatabaseTypes.MSSQL)
        {
            configureOptions = options =>
                options.UseSqlServer(
                    configuration.GetRequiredDatabaseConnectionString(),
                    sql =>
                    {
                        var mainMigrationsAssembly = EfMigrationsAssemblyResolver.GetActiveMigrationsAssemblyName(configuration);
                        if (mainMigrationsAssembly is not null)
                        {
                            _ = sql.MigrationsAssembly(mainMigrationsAssembly);
                        }
                        _ = sql.EnableRetryOnFailure(
                            maxRetryCount: 5,
                            maxRetryDelay: TimeSpan.FromSeconds(10),
                            errorNumbersToAdd: null);
                        _ = sql.UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery);
                    });
        }
        else if (databaseOptions.Type == DatabaseTypes.PostgreSQL)
        {
            var connectionStringBuilder = new NpgsqlConnectionStringBuilder(configuration.GetRequiredDatabaseConnectionString())
            {
                Pooling = true,
                MinPoolSize = 0,
                MaxPoolSize = 100,
                KeepAlive = 30
            };

            configureOptions = options =>
                options.UseNpgsql(
                    connectionStringBuilder.ConnectionString,
                    npgsqlOptions =>
                    {
                        var mainMigrationsAssembly = EfMigrationsAssemblyResolver.GetActiveMigrationsAssemblyName(configuration);
                        if (mainMigrationsAssembly is not null)
                        {
                            _ = npgsqlOptions.MigrationsAssembly(mainMigrationsAssembly);
                        }
                        npgsqlOptions.EnableRetryOnFailure(
                            maxRetryCount: 5,
                            maxRetryDelay: TimeSpan.FromSeconds(10),
                            errorCodesToAdd: null);
                        npgsqlOptions.UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery);
                    });
        }

        if (configureOptions is not null)
        {
            services.AddDbContext<TDbContext>(configureOptions);

            // Compensatable entity'lerin erken/bağımsız commit'i için (CompensationEntityProcessor.Apply):
            // ambient request transaction'ından tamamen bağımsız, kendi connection'ını açan kısa ömürlü context'ler.
            services.AddDbContextFactory<TDbContext>(configureOptions, ServiceLifetime.Scoped);
        }

        services.AddScoped<IDbContext>(provider => provider.GetRequiredService<TDbContext>());
        services.AddScoped(typeof(IDbContextInitialiser), typeof(TDbContextInitialiser));

        services.AddDatabaseDeveloperPageExceptionFilter();

        services.AddHealthChecks().AddDbContextCheck<TDbContext>();

        return services;
    }

    public static IQueryable<T> OrderQuery<T>(
        this IQueryable<T> source,
        IBaseQuery baseQuery)
    {
        if (!baseQuery.HasExplicitSortBy() && source.IsAlreadyOrdered())
        {
            return source;
        }

        var (_sortBy, _sortDirection, _, _) = baseQuery.GetQueryParameters();

        return source.OrderByWithTieBreakers(_sortBy, _sortDirection, baseQuery.HasExplicitSortBy());
    }

    public static IQueryable<T> OrderPaginatedQuery<T>(
        this IQueryable<T> source,
        IBaseQuery baseQuery)
    {
        var (_sortBy, _sortDirection, _pageStart, _pageSize) = baseQuery.GetQueryParameters();

        var orderedSource = !baseQuery.HasExplicitSortBy() && source.IsAlreadyOrdered()
            ? source
            : source.OrderByWithTieBreakers(_sortBy, _sortDirection, baseQuery.HasExplicitSortBy());

        var query = orderedSource.Skip(_pageStart).Take(_pageSize);

        return query;
    }

    private static IQueryable<T> OrderByWithTieBreakers<T>(
        this IQueryable<T> source,
        string sortBy,
        SortDirection sortDirection,
        bool explicitSortBy)
    {
        var ordered = source.OrderByProperty(sortBy, sortDirection);

        if (!explicitSortBy)
        {
            ordered = ordered.ThenByProperty(sortBy, nameof(IBaseEntity.CreatedTime), sortDirection);
        }

        return ordered.ThenByProperty(sortBy, nameof(IBaseEntity.Id), sortDirection);
    }

    private static IQueryable<T> ThenByProperty<T>(
        this IQueryable<T> source,
        string sortBy,
        string propertyName,
        SortDirection sortDirection)
    {
        if (string.Equals(sortBy, propertyName, StringComparison.OrdinalIgnoreCase) ||
            !typeof(IOrderedQueryable<T>).IsAssignableFrom(source.Expression.Type) ||
            typeof(T).GetProperty(propertyName, BindingFlags.Public | BindingFlags.Instance) is not { } propertyInfo)
        {
            return source;
        }

        var parameter = Expression.Parameter(typeof(T), "x");
        var property = Expression.Property(parameter, propertyInfo);
        var lambda = Expression.Lambda(property, parameter);
        var method = sortDirection == SortDirection.Desc ? nameof(Queryable.ThenByDescending) : nameof(Queryable.ThenBy);

        var result = Expression.Call(
            typeof(Queryable),
            method,
            [typeof(T), property.Type],
            source.Expression,
            Expression.Quote(lambda));

        return source.Provider.CreateQuery<T>(result);
    }

    private static bool HasExplicitSortBy(this IBaseQuery baseQuery) =>
        !string.IsNullOrEmpty(baseQuery?.SortBy);

    private static bool IsAlreadyOrdered<T>(this IQueryable<T> source)
    {
        var expression = source.Expression;

        while (expression is MethodCallExpression methodCall)
        {
            if (methodCall.Method.DeclaringType == typeof(Queryable) &&
                (methodCall.Method.Name == nameof(Queryable.OrderBy) ||
                 methodCall.Method.Name == nameof(Queryable.OrderByDescending)))
            {
                return true;
            }

            if (methodCall.Arguments.Count == 0)
            {
                break;
            }

            expression = methodCall.Arguments[0];
        }

        return false;
    }

    public static IQueryable<T> OrderByProperty<T>(
        this IQueryable<T> source,
        string propertyName,
        SortDirection sortDirection)
    {
        var parameter = Expression.Parameter(typeof(T), "x");
        var property = Expression.PropertyOrField(parameter, propertyName);

        if (property is null)
        {
            return source;
        }

        var lambda = Expression.Lambda(property, parameter);

        var method = sortDirection == SortDirection.Desc ? "OrderByDescending" : "OrderBy";

        var result = Expression.Call(
            typeof(Queryable),
            method,
            [typeof(T), property.Type],
            source.Expression,
            Expression.Quote(lambda));

        return source.Provider.CreateQuery<T>(result);
    }

    private static (string sortBy, SortDirection sortDirection, int PageStart, int PageSize) GetQueryParameters(this IBaseQuery baseQuery)
    {
        if (baseQuery is null)
        {
            return (nameof(IBaseEntity.Created), SortDirection.Desc, 0, 10);
        }

        var sortBy = !string.IsNullOrEmpty(baseQuery.SortBy) ? baseQuery.SortBy : nameof(IBaseEntity.Created);
        var sortDirection = baseQuery.SortDirection ?? SortDirection.Desc;
        var pageStart = !baseQuery.PageStart.HasValue || baseQuery.PageStart.Value < 0 ? 0 : baseQuery.PageStart.Value;
        var pageSize = !baseQuery.PageSize.HasValue || baseQuery.PageSize.Value < 0 ? 10 : baseQuery.PageSize.Value;

        return (sortBy, sortDirection, pageStart, pageSize);
    }
}