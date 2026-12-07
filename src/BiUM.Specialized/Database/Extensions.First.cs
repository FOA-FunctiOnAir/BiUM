using BiUM.Core.Mapping;
using Microsoft.EntityFrameworkCore;
using System;
using System.Linq;
using System.Linq.Expressions;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Specialized.Database;

public static partial class Extensions
{
    public static async Task<TDestination> FirstAsync<TSource, TDestination>(
        this IQueryable<TSource> queryable,
        IObjectMapper mapper,
        CancellationToken cancellationToken = default)
        where TSource : class
        where TDestination : class
    {
        var projected = CorrelationContextLanguage.ProjectToMapped<TSource, TDestination>(
            queryable.AsNoTracking(),
            mapper);

        return CorrelationContextTimeZone.PopulateAuditFields(await projected.FirstAsync(cancellationToken))!;
    }

    public static async Task<TDestination> FirstAsync<TSource, TDestination>(
        this IQueryable<TSource> queryable,
        IObjectMapper mapper,
        Guid languageId,
        CancellationToken cancellationToken = default)
        where TSource : class
        where TDestination : class
    {
        var projected = CorrelationContextLanguage.ProjectToMapped<TSource, TDestination>(
            queryable.AsNoTracking(),
            mapper,
            languageId);

        return CorrelationContextTimeZone.PopulateAuditFields(await projected.FirstAsync(cancellationToken))!;
    }

    public static async Task<TDestination> FirstAsync<TSource, TDestination>(
        this IQueryable<TSource> queryable,
        Expression<Func<TSource, bool>> predicate,
        IObjectMapper mapper,
        CancellationToken cancellationToken = default)
        where TSource : class
        where TDestination : class
    {
        var projected = CorrelationContextLanguage.ProjectToMapped<TSource, TDestination>(
            queryable.AsNoTracking().Where(predicate),
            mapper);

        return CorrelationContextTimeZone.PopulateAuditFields(await projected.FirstAsync(cancellationToken))!;
    }

    public static async Task<TDestination> FirstAsync<TSource, TDestination>(
        this IQueryable<TSource> queryable,
        Expression<Func<TSource, bool>> predicate,
        IObjectMapper mapper,
        Guid languageId,
        CancellationToken cancellationToken = default)
        where TSource : class
        where TDestination : class
    {
        var projected = CorrelationContextLanguage.ProjectToMapped<TSource, TDestination>(
            queryable.AsNoTracking().Where(predicate),
            mapper,
            languageId);

        return CorrelationContextTimeZone.PopulateAuditFields(await projected.FirstAsync(cancellationToken))!;
    }

    public static async Task<TDestination?> FirstOrDefaultAsync<TSource, TDestination>(
        this IQueryable<TSource> queryable,
        IObjectMapper mapper,
        CancellationToken cancellationToken = default)
        where TSource : class
        where TDestination : class
    {
        var projected = CorrelationContextLanguage.ProjectToMapped<TSource, TDestination>(
            queryable.AsNoTracking(),
            mapper);

        return CorrelationContextTimeZone.PopulateAuditFields(await projected.FirstOrDefaultAsync(cancellationToken));
    }

    public static async Task<TDestination?> FirstOrDefaultAsync<TSource, TDestination>(
        this IQueryable<TSource> queryable,
        IObjectMapper mapper,
        Guid languageId,
        CancellationToken cancellationToken = default)
        where TSource : class
        where TDestination : class
    {
        var projected = CorrelationContextLanguage.ProjectToMapped<TSource, TDestination>(
            queryable.AsNoTracking(),
            mapper,
            languageId);

        return CorrelationContextTimeZone.PopulateAuditFields(await projected.FirstOrDefaultAsync(cancellationToken));
    }

    public static async Task<TDestination?> FirstOrDefaultAsync<TSource, TDestination>(
        this IQueryable<TSource> queryable,
        Expression<Func<TSource, bool>> predicate,
        IObjectMapper mapper,
        CancellationToken cancellationToken = default)
        where TSource : class
        where TDestination : class
    {
        var projected = CorrelationContextLanguage.ProjectToMapped<TSource, TDestination>(
            queryable.AsNoTracking().Where(predicate),
            mapper);

        return CorrelationContextTimeZone.PopulateAuditFields(await projected.FirstOrDefaultAsync(cancellationToken));
    }

    public static async Task<TDestination?> FirstOrDefaultAsync<TSource, TDestination>(
        this IQueryable<TSource> queryable,
        Expression<Func<TSource, bool>> predicate,
        IObjectMapper mapper,
        Guid languageId,
        CancellationToken cancellationToken = default)
        where TSource : class
        where TDestination : class
    {
        var projected = CorrelationContextLanguage.ProjectToMapped<TSource, TDestination>(
            queryable.AsNoTracking().Where(predicate),
            mapper,
            languageId);

        return CorrelationContextTimeZone.PopulateAuditFields(await projected.FirstOrDefaultAsync(cancellationToken));
    }
}