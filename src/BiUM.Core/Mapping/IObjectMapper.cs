using System;
using System.Linq;

namespace BiUM.Core.Mapping;

public interface IObjectMapper
{
    TDestination Map<TDestination>(object? source);

    TDestination Map<TSource, TDestination>(TSource source);

    TDestination Map<TSource, TDestination>(TSource source, TDestination destination);

    object Map(object source, Type sourceType, Type destinationType);

    IQueryable<TDestination> ProjectTo<TDestination>(IQueryable source, object? parameters = null);
}