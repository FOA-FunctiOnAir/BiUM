using BiUM.Contract.Models.MessageBroker;
using BiUM.Core.Common.Configs;
using BiUM.Core.Common.Exceptions;
using BiUM.Core.Extensions;
using BiUM.Infrastructure.Common.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;

namespace BiUM.Specialized.Database;

public static partial class Extensions
{
    private static readonly HashSet<string> ProjectionMethods = new(StringComparer.Ordinal)
    {
        nameof(Queryable.Select),
        nameof(Queryable.SelectMany),
        nameof(Queryable.Join),
        nameof(Queryable.GroupJoin),
        nameof(Queryable.GroupBy),
        nameof(Queryable.Zip),
        "LeftJoin",
        "RightJoin"
    };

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
                    DatabaseConnectionStrings.ForSqlServer(
                        configuration.GetRequiredDatabaseConnectionString(),
                        DatabaseConnectionStrings.GetApplicationName(configuration)),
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
            var connectionString = DatabaseConnectionStrings.ForNpgsql(
                configuration.GetRequiredDatabaseConnectionString(),
                DatabaseConnectionStrings.GetApplicationName(configuration));

            configureOptions = options =>
                options.UseNpgsql(
                    connectionString,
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

        services.AddHealthChecks().AddDbContextCheck<TDbContext>(tags: ["ready"]);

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
        var projectedMembers = GetProjectedMembers<T>(source.Expression);

        if (explicitSortBy && FindSortableMember<T>(sortBy, projectedMembers) is null)
        {
            throw CreateInvalidSortByException<T>(sortBy, projectedMembers);
        }

        string[] keys = explicitSortBy
            ? [sortBy, nameof(IBaseEntity.Id)]
            : [sortBy, nameof(IBaseEntity.CreatedTime), nameof(IBaseEntity.Id)];

        var usedMembers = new HashSet<string>(StringComparer.Ordinal);
        IQueryable<T>? ordered = null;

        foreach (var key in keys)
        {
            if (FindSortableMember<T>(key, projectedMembers) is not { } member || !usedMembers.Add(member.Name))
            {
                continue;
            }

            ordered = (ordered ?? source).ApplyOrder(member, sortDirection, ordered is null);
        }

        return ordered ?? source;
    }

    private static IQueryable<T> ApplyOrder<T>(
        this IQueryable<T> source,
        MemberInfo member,
        SortDirection sortDirection,
        bool first)
    {
        var parameter = Expression.Parameter(typeof(T), "x");
        var property = Expression.MakeMemberAccess(parameter, member);
        var lambda = Expression.Lambda(property, parameter);

        var method = (first, sortDirection) switch
        {
            (true, SortDirection.Desc) => nameof(Queryable.OrderByDescending),
            (true, _) => nameof(Queryable.OrderBy),
            (false, SortDirection.Desc) => nameof(Queryable.ThenByDescending),
            _ => nameof(Queryable.ThenBy)
        };

        var result = Expression.Call(
            typeof(Queryable),
            method,
            [typeof(T), property.Type],
            source.Expression,
            Expression.Quote(lambda));

        return source.Provider.CreateQuery<T>(result);
    }

    private static MemberInfo? FindSortableMember<T>(string name, HashSet<string>? projectedMembers)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        var members = GetSortCandidates<T>();

        var member = members.FirstOrDefault(m => string.Equals(m.Name, name, StringComparison.Ordinal)) ??
            members.FirstOrDefault(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase));

        if (member is null || (projectedMembers is not null && !projectedMembers.Contains(member.Name)))
        {
            return null;
        }

        return member;
    }

    private static MemberInfo[] GetSortCandidates<T>() =>
    [
        .. typeof(T).GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.GetIndexParameters().Length == 0 && p.CanRead),
        .. typeof(T).GetFields(BindingFlags.Public | BindingFlags.Instance)
    ];

    private static InvalidSortByException CreateInvalidSortByException<T>(string sortBy, HashSet<string>? projectedMembers)
    {
        var sortableFields = GetSortCandidates<T>()
            .Select(m => m.Name)
            .Where(n => projectedMembers is null || projectedMembers.Contains(n))
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        return new InvalidSortByException(sortBy, typeof(T).Name, sortableFields);
    }

    private static HashSet<string>? GetProjectedMembers<T>(Expression expression)
    {
        while (expression is MethodCallExpression methodCall)
        {
            if (methodCall.Method.DeclaringType == typeof(Queryable) && ProjectionMethods.Contains(methodCall.Method.Name))
            {
                if (methodCall.Arguments.Count < 2 ||
                    StripQuotes(methodCall.Arguments[^1]) is not LambdaExpression selector ||
                    selector.ReturnType != typeof(T))
                {
                    return null;
                }

                return selector.Body switch
                {
                    MemberInitExpression memberInit => CollectBoundMembers(memberInit.NewExpression, memberInit.Bindings),
                    NewExpression newExpression => CollectBoundMembers(newExpression, []),
                    _ => null
                };
            }

            if (methodCall.Arguments.Count == 0)
            {
                break;
            }

            expression = methodCall.Arguments[0];
        }

        return null;
    }

    private static HashSet<string> CollectBoundMembers(NewExpression newExpression, IEnumerable<MemberBinding> bindings)
    {
        var members = new HashSet<string>(StringComparer.Ordinal);

        if (newExpression.Members is not null)
        {
            foreach (var member in newExpression.Members)
            {
                members.Add(member.Name);
            }
        }

        foreach (var binding in bindings.OfType<MemberAssignment>())
        {
            members.Add(binding.Member.Name);
        }

        return members;
    }

    private static Expression StripQuotes(Expression expression)
    {
        while (expression is UnaryExpression { NodeType: ExpressionType.Quote } unary)
        {
            expression = unary.Operand;
        }

        return expression;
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
        var projectedMembers = GetProjectedMembers<T>(source.Expression);

        if (FindSortableMember<T>(propertyName, projectedMembers) is not { } member)
        {
            throw CreateInvalidSortByException<T>(propertyName, projectedMembers);
        }

        return source.ApplyOrder(member, sortDirection, true);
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