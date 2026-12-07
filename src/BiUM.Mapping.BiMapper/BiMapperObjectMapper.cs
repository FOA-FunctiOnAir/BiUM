using BiUM.Core.Mapping;
using System;
using System.Collections.Generic;
using System.Linq;

namespace BiUM.Mapping.BiMapper;

public sealed class BiMapperObjectMapper : IObjectMapper, IObjectMapperWarmup
{
    public IReadOnlyList<string> Warmup()
    {
        return [.. Mapper.Warmup().Select(f => $"{f.SourceType.FullName} -> {f.DestinationType.FullName}{(f.Projection ? " (projection)" : string.Empty)}: {f.Exception.Message}")];
    }

    public BiMapperObjectMapper(global::BiUM.BiMapper.IMapper mapper)
    {
        Mapper = mapper;
    }

    public global::BiUM.BiMapper.IMapper Mapper { get; }

    public TDestination Map<TDestination>(object? source)
    {
        return Mapper.Map<TDestination>(source);
    }

    public TDestination Map<TSource, TDestination>(TSource source)
    {
        return Mapper.Map<TSource, TDestination>(source);
    }

    public TDestination Map<TSource, TDestination>(TSource source, TDestination destination)
    {
        return Mapper.Map(source, destination);
    }

    public object Map(object source, Type sourceType, Type destinationType)
    {
        return Mapper.Map(source, sourceType, destinationType)!;
    }

    public IQueryable<TDestination> ProjectTo<TDestination>(IQueryable source, object? parameters = null)
    {
        return Mapper.ProjectTo<TDestination>(source, parameters);
    }
}