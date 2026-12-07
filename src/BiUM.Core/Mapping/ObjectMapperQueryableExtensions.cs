using System;
using System.Linq;

namespace BiUM.Core.Mapping;

public static class ObjectMapperQueryableExtensions
{
    public static IQueryable<TDestination> ProjectTo<TDestination>(this IQueryable source, IObjectMapper mapper, object? parameters = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(mapper);

        return mapper.ProjectTo<TDestination>(source, parameters);
    }
}