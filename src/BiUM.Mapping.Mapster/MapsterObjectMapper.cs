using BiUM.Core.Mapping;
using Mapster;
using Mapster.Models;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace BiUM.Mapping.Mapster;

public sealed class MapsterObjectMapper : IObjectMapper, IObjectMapperWarmup
{
    public IReadOnlyList<string> Warmup()
    {
        try
        {
            Config.Compile();

            return [];
        }
        catch (Exception ex)
        {
            return [ex.Message];
        }
    }

    private static readonly MethodInfo QueryableSelect = typeof(Queryable).GetMethods()
        .First(m => m.Name == nameof(Queryable.Select) && m.GetParameters()[1].ParameterType.GetGenericArguments()[0].GetGenericArguments().Length == 2);

    private static readonly ConcurrentDictionary<(Type Source, Type Destination), MethodInfo> SelectMethods = new();

    private readonly ConcurrentDictionary<(Type Source, Type Destination), LambdaExpression> _projectionCache = new();

    public MapsterObjectMapper(TypeAdapterConfig config)
    {
        Config = config;
        Mapper = new MapsterMapper.Mapper(config);
    }

    public TypeAdapterConfig Config { get; }

    public MapsterMapper.IMapper Mapper { get; }

    public TDestination Map<TDestination>(object? source)
    {
        if (source is null)
        {
            return default!;
        }

        return Mapper.Map<TDestination>(source);
    }

    public TDestination Map<TSource, TDestination>(TSource source)
    {
        if (source is null)
        {
            return default!;
        }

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
        var projection = _projectionCache.GetOrAdd(
            (source.ElementType, typeof(TDestination)),
            key => Config.CreateMapExpression(new TypeTuple(key.Source, key.Destination), MapType.Projection));

        if (parameters is not null)
        {
            projection = (LambdaExpression)new ProjectionParameterVisitor(ToDictionary(parameters)).Visit(projection);
        }

        var selectMethod = SelectMethods.GetOrAdd(
            (source.ElementType, typeof(TDestination)),
            static key => QueryableSelect.MakeGenericMethod(key.Source, key.Destination));

        var select = Expression.Call(selectMethod, source.Expression, Expression.Quote(projection));

        return source.Provider.CreateQuery<TDestination>(select);
    }

    private static Dictionary<string, object?> ToDictionary(object parameters)
    {
        if (parameters is IDictionary<string, object?> dictionary)
        {
            return new Dictionary<string, object?>(dictionary, StringComparer.Ordinal);
        }

        return parameters.GetType()
            .GetProperties()
            .ToDictionary(p => p.Name, p => p.GetValue(parameters), StringComparer.Ordinal);
    }

    private sealed class ProjectionParameterVisitor : ExpressionVisitor
    {
        private readonly IReadOnlyDictionary<string, object?> _values;

        public ProjectionParameterVisitor(IReadOnlyDictionary<string, object?> values)
        {
            _values = values;
        }

        protected override Expression VisitMember(MemberExpression node)
        {
            if (node.Expression is ConstantExpression && _values.TryGetValue(node.Member.Name, out var value))
            {
                var boxType = typeof(StrongBox<>).MakeGenericType(node.Type);
                var box = Activator.CreateInstance(boxType, value);

                return Expression.Field(Expression.Constant(box, boxType), nameof(StrongBox<object>.Value));
            }

            return base.VisitMember(node);
        }
    }
}