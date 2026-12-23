using BiUM.Specialized.Common.DynamicApi;
using BiUM.Specialized.Database;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace BiUM.Specialized.Services.DynamicApi;

public static class DynamicApiEditorMetadataCatalog
{
    private const string Property = "property";
    private const string Method = "method";
    private const string PlatformModelNamespace = "BiUM.Infrastructure.Common.Models";

    private static readonly IReadOnlyList<DynamicApiEditorMemberDto> _cacheMembers =
    [
        Member(Method, "GetAsync", "Task<T?> GetAsync<T>(string key, CancellationToken cancellationToken = default)", "Reads a value cached by this API for the current tenant.", "GetAsync<${1:T}>(\"${2:key}\", cancellationToken)"),
        Member(Method, "SetAsync", "Task SetAsync<T>(string key, T value, TimeSpan? ttl = null, CancellationToken cancellationToken = default)", "Caches a value for the current tenant; TTL is at most one day.", "SetAsync(\"${1:key}\", ${2:value}, TimeSpan.FromMinutes(${3:5}), cancellationToken)"),
        Member(Method, "RemoveAsync", "Task RemoveAsync(string key, CancellationToken cancellationToken = default)", "Removes a cached value.", "RemoveAsync(\"${1:key}\", cancellationToken)"),
        Member(Method, "ExistsAsync", "Task<bool> ExistsAsync(string key, CancellationToken cancellationToken = default)", "Checks whether a cached value exists.", "ExistsAsync(\"${1:key}\", cancellationToken)")
    ];

    public static IReadOnlyList<DynamicApiEditorMemberDto> Context { get; } =
    [
        Member(Property, "Db", "IDbContext Db", "The microservice database context. Outside the System tenant queries only see the tenant's own, System and shared rows, and writes are not allowed (use ctx.Entity).", "Db"),
        Member(Property, "Parameters", "IReadOnlyDictionary<string, object?> Parameters", "Request parameters (query string for GET, body for other methods).", "Parameters[\"${1:name}\"]"),
        Member(Property, "PageStart", "int? PageStart", "Paging start for GET requests.", "PageStart"),
        Member(Property, "PageSize", "int? PageSize", "Page size for GET requests.", "PageSize"),
        Member(Property, "Correlation", "CorrelationContext? Correlation", "Caller context: tenant, user, language, application.", "Correlation"),
        new DynamicApiEditorMemberDto
        {
            Name = "Http",
            Kind = Property,
            Signature = "IDynamicApiHttp Http",
            Documentation = "Calls other services by SERVICE id or URL.",
            InsertText = "Http",
            Members =
            [
                Member(Method, "CallService", "Task<ApiResponse> CallService(Guid serviceId, Dictionary<string, dynamic>? parameters = null, ...)", "Calls a service by its SERVICE id.", "CallService(Guid.Parse(\"${1:serviceId}\"), new Dictionary<string, dynamic> { [\"${2:name}\"] = ${3:value} }, cancellationToken: cancellationToken)"),
                Member(Method, "CallService<T>", "Task<ApiResponse<T>> CallService<T>(Guid serviceId, Dictionary<string, dynamic>? parameters = null, ...)", "Calls a service by its SERVICE id and reads a typed value.", "CallService<${1:T}>(Guid.Parse(\"${2:serviceId}\"), cancellationToken: cancellationToken)"),
                Member(Method, "CallPaginatedService<T>", "Task<PaginatedApiResponse<T>> CallPaginatedService<T>(Guid serviceId, ...)", "Calls a paginated service by its SERVICE id.", "CallPaginatedService<${1:T}>(Guid.Parse(\"${2:serviceId}\"), pageStart: ${3:0}, pageSize: ${4:20}, cancellationToken: cancellationToken)"),
                Member(Method, "Get<T>", "Task<ApiResponse<T>> Get<T>(string url, Dictionary<string, dynamic>? parameters = null, bool external = false, ...)", "GET request by URL.", "Get<${1:T}>(\"${2:url}\", cancellationToken: cancellationToken)"),
                Member(Method, "GetPaginated<T>", "Task<PaginatedApiResponse<T>> GetPaginated<T>(string url, ...)", "Paginated GET request by URL.", "GetPaginated<${1:T}>(\"${2:url}\", cancellationToken: cancellationToken)"),
                Member(Method, "GetContent", "Task<ApiResponse<string>> GetContent(string url, ...)", "GET request returning raw content.", "GetContent(\"${1:url}\", cancellationToken: cancellationToken)"),
                Member(Method, "Post", "Task<ApiResponse> Post(string url, Dictionary<string, dynamic>? parameters = null, bool external = false, ...)", "POST request by URL.", "Post(\"${1:url}\", new Dictionary<string, dynamic> { [\"${2:name}\"] = ${3:value} }, cancellationToken: cancellationToken)"),
                Member(Method, "Post<T>", "Task<ApiResponse<T>> Post<T>(string url, Dictionary<string, dynamic>? parameters = null, bool external = false, ...)", "POST request by URL with a typed value.", "Post<${1:T}>(\"${2:url}\", cancellationToken: cancellationToken)")
            ]
        },
        new DynamicApiEditorMemberDto
        {
            Name = "Cache",
            Kind = Property,
            Signature = "IDynamicApiCache Cache",
            Documentation = "Distributed (Redis) cache scoped to this API and the current tenant.",
            InsertText = "Cache",
            Members = _cacheMembers
        },
        new DynamicApiEditorMemberDto
        {
            Name = "MemoryCache",
            Kind = Property,
            Signature = "IDynamicApiMemoryCache MemoryCache",
            Documentation = "In-process cache scoped to this API and the current tenant.",
            InsertText = "MemoryCache",
            Members = _cacheMembers
        },
        new DynamicApiEditorMemberDto
        {
            Name = "Events",
            Kind = Property,
            Signature = "IDynamicApiEvents Events",
            Documentation = "Publishes platform events after the transaction commits.",
            InsertText = "Events",
            Members =
            [
                Member(Method, "PublishAsync", "Task<ApiResponse> PublishAsync(string eventCode, CancellationToken cancellationToken = default)", "Publishes a platform event by code after commit.", "PublishAsync(\"${1:eventCode}\", cancellationToken)")
            ]
        },
        Member(Method, "Entity", "IQueryable<T> Entity(string schema, string tableName)", "Reads or writes a CRUD/catalog table; the table is checked when the API is saved.", "Entity(\"${1:schema}\", \"${2:table}\")")
    ];

    public static IReadOnlyList<DynamicApiEditorDbSetDto> GetDbSets(IDbContext dbContext)
    {
        var model = (dbContext as DbContext)?.Model;
        var result = new List<DynamicApiEditorDbSetDto>();

        foreach (var property in dbContext.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!property.PropertyType.IsGenericType || property.PropertyType.GetGenericTypeDefinition() != typeof(DbSet<>))
            {
                continue;
            }

            var entityType = property.PropertyType.GetGenericArguments()[0];

            if (entityType.Namespace == PlatformModelNamespace && entityType.Name.StartsWith("Domain", StringComparison.Ordinal))
            {
                continue;
            }

            var efEntity = model?.FindEntityType(entityType);
            var properties = efEntity is null
                ? entityType.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                    .Select(p => new DynamicApiEditorPropertyDto { Name = p.Name, Type = FriendlyName(p.PropertyType) })
                : efEntity.GetProperties()
                    .Where(p => p.PropertyInfo is not null)
                    .Select(p => new DynamicApiEditorPropertyDto { Name = p.Name, Type = FriendlyName(p.ClrType) })
                    .Concat(efEntity.GetNavigations()
                        .Select(n => new DynamicApiEditorPropertyDto { Name = n.Name, Type = FriendlyName(n.ClrType) }));

            result.Add(new DynamicApiEditorDbSetDto
            {
                Name = property.Name,
                EntityType = entityType.Name,
                Properties = properties.OrderBy(p => p.Name, StringComparer.Ordinal).ToList()
            });
        }

        return result.OrderBy(r => r.Name, StringComparer.Ordinal).ToList();
    }

    private static DynamicApiEditorMemberDto Member(string kind, string name, string signature, string documentation, string insertText) =>
        new()
        {
            Name = name,
            Kind = kind,
            Signature = signature,
            Documentation = documentation,
            InsertText = insertText
        };

    private static string FriendlyName(Type type)
    {
        if (Nullable.GetUnderlyingType(type) is { } underlying)
        {
            return $"{FriendlyName(underlying)}?";
        }

        if (!type.IsGenericType)
        {
            return type.Name;
        }

        var name = type.Name[..type.Name.IndexOf('`')];

        return $"{name}<{string.Join(", ", type.GetGenericArguments().Select(FriendlyName))}>";
    }
}