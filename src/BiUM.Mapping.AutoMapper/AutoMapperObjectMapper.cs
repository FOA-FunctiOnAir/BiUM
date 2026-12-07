using AutoMapper;
using AutoMapper.QueryableExtensions;
using BiUM.Core.Mapping;
using System;
using System.Collections.Generic;
using System.Linq;

namespace BiUM.Mapping.AutoMapper;

public sealed class AutoMapperObjectMapper : IObjectMapper, IObjectMapperWarmup
{
    public IReadOnlyList<string> Warmup()
    {
        try
        {
            _configuration.CompileMappings();

            return [];
        }
        catch (Exception ex)
        {
            return [ex.Message];
        }
    }

    private readonly IConfigurationProvider _configuration;

    public AutoMapperObjectMapper(IConfigurationProvider configuration, IMapper mapper)
    {
        _configuration = configuration;
        Mapper = mapper;
    }

    public IMapper Mapper { get; }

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
        return Mapper.Map(source, sourceType, destinationType);
    }

    public IQueryable<TDestination> ProjectTo<TDestination>(IQueryable source, object? parameters = null)
    {
        return parameters is null
            ? source.ProjectTo<TDestination>(_configuration)
            : source.ProjectTo<TDestination>(_configuration, parameters);
    }
}