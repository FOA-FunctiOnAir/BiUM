using BiUM.Contract.Enums;
using BiUM.Contract.Models.Api;
using BiUM.Specialized.Common.DynamicApi;
using Microsoft.Extensions.Caching.Memory;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Specialized.Services.DynamicApi;

internal sealed class DynamicApiTestHttp : IDynamicApiHttp
{
    internal const string NotMockedCode = "dynamic_api_test_http_not_mocked";

    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);

    private readonly IReadOnlyList<DynamicApiTestHttpMock> _mocks;
    private readonly ConcurrentQueue<DynamicApiTestHttpCallDto> _calls = new();

    public DynamicApiTestHttp(IReadOnlyList<DynamicApiTestHttpMock>? mocks)
    {
        _mocks = mocks ?? [];
    }

    public IReadOnlyList<DynamicApiTestHttpCallDto> Calls => _calls.ToList();

    public Task<ApiResponse> CallService(Guid serviceId, Dictionary<string, dynamic>? parameters = null, IReadOnlyList<Guid>? selectedIds = null, IReadOnlyList<Guid>? excludedIds = null, string? q = null, int? pageStart = null, int? pageSize = null, CancellationToken cancellationToken = default) =>
        Task.FromResult(Respond<object>("SERVICE", serviceId.ToString(), FindByService(serviceId)) as ApiResponse);

    public Task<ApiResponse<TResponse>> CallService<TResponse>(Guid serviceId, Dictionary<string, dynamic>? parameters = null, IReadOnlyList<Guid>? selectedIds = null, IReadOnlyList<Guid>? excludedIds = null, string? q = null, int? pageStart = null, int? pageSize = null, CancellationToken cancellationToken = default) =>
        Task.FromResult(Respond<TResponse>("SERVICE", serviceId.ToString(), FindByService(serviceId)));

    public Task<PaginatedApiResponse<TResponse>> CallPaginatedService<TResponse>(Guid serviceId, Dictionary<string, dynamic>? parameters = null, IReadOnlyList<Guid>? selectedIds = null, IReadOnlyList<Guid>? excludedIds = null, string? q = null, int? pageStart = null, int? pageSize = null, CancellationToken cancellationToken = default) =>
        Task.FromResult(RespondPaginated<TResponse>("SERVICE", serviceId.ToString(), FindByService(serviceId)));

    public Task<ApiResponse<TResponse>> Get<TResponse>(string url, Dictionary<string, dynamic>? parameters = null, bool external = false, string? q = null, int? pageStart = null, int? pageSize = null, CancellationToken cancellationToken = default) =>
        Task.FromResult(Respond<TResponse>("GET", url, FindByUrl(url)));

    public Task<PaginatedApiResponse<TResponse>> GetPaginated<TResponse>(string url, Dictionary<string, dynamic>? parameters = null, bool external = false, string? q = null, int? pageStart = null, int? pageSize = null, CancellationToken cancellationToken = default) =>
        Task.FromResult(RespondPaginated<TResponse>("GET", url, FindByUrl(url)));

    public Task<ApiResponse<string>> GetContent(string url, Dictionary<string, dynamic>? parameters = null, bool external = false, string? q = null, int? pageStart = null, int? pageSize = null, CancellationToken cancellationToken = default)
    {
        var mock = FindByUrl(url);
        Record("GET", url, mock is not null);

        if (mock is null)
        {
            return Task.FromResult(NotMocked<string>(url));
        }

        var content = mock.Response is { ValueKind: JsonValueKind.String } text
            ? text.GetString()
            : mock.Response?.GetRawText();

        return Task.FromResult(new ApiResponse<string> { Value = content });
    }

    public Task<ApiResponse> Post(string url, Dictionary<string, dynamic>? parameters = null, bool external = false, CancellationToken cancellationToken = default) =>
        Task.FromResult(Respond<object>("POST", url, FindByUrl(url)) as ApiResponse);

    public Task<ApiResponse<TResponse>> Post<TResponse>(string url, Dictionary<string, dynamic>? parameters = null, bool external = false, CancellationToken cancellationToken = default) =>
        Task.FromResult(Respond<TResponse>("POST", url, FindByUrl(url)));

    private DynamicApiTestHttpMock? FindByService(Guid serviceId) =>
        _mocks.FirstOrDefault(m => m.ServiceId == serviceId);

    private DynamicApiTestHttpMock? FindByUrl(string url)
    {
        var path = StripQuery(url);

        return _mocks.FirstOrDefault(m => !string.IsNullOrWhiteSpace(m.Url) && string.Equals(StripQuery(m.Url), path, StringComparison.OrdinalIgnoreCase));
    }

    private ApiResponse<TResponse> Respond<TResponse>(string method, string target, DynamicApiTestHttpMock? mock)
    {
        Record(method, target, mock is not null);

        if (mock is null)
        {
            return NotMocked<TResponse>(target);
        }

        return new ApiResponse<TResponse> { Value = Deserialize<TResponse>(mock.Response) };
    }

    private PaginatedApiResponse<TResponse> RespondPaginated<TResponse>(string method, string target, DynamicApiTestHttpMock? mock)
    {
        Record(method, target, mock is not null);

        if (mock is null)
        {
            var empty = PaginatedApiResponse<TResponse>.Empty();
            empty.AddMessage(NotMockedMessage(target));

            return empty;
        }

        var items = Deserialize<List<TResponse>>(mock.Response) ?? [];

        return new PaginatedApiResponse<TResponse>(items, items.Count, 1, Math.Max(1, items.Count));
    }

    private void Record(string method, string target, bool mocked) =>
        _calls.Enqueue(new DynamicApiTestHttpCallDto { Method = method, Target = target, Mocked = mocked });

    private static ApiResponse<TResponse> NotMocked<TResponse>(string target)
    {
        var response = new ApiResponse<TResponse>();
        response.AddMessage(NotMockedMessage(target));

        return response;
    }

    private static ResponseMessage NotMockedMessage(string target) =>
        new()
        {
            Code = NotMockedCode,
            Message = $"No mock response is defined for {target}.",
            Severity = MessageSeverity.Error
        };

    private static TValue? Deserialize<TValue>(JsonElement? element)
    {
        if (element is not { } value || value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return default;
        }

        if (typeof(TValue) == typeof(object))
        {
            return (TValue)(object)value.Clone();
        }

        return value.Deserialize<TValue>(_jsonOptions);
    }

    private static string StripQuery(string url)
    {
        var index = url.IndexOf('?');

        return (index < 0 ? url : url[..index]).TrimEnd('/');
    }
}

internal sealed class DynamicApiTestEvents : IDynamicApiEvents
{
    private readonly ConcurrentQueue<DynamicApiTestEventDto> _events = new();

    public IReadOnlyList<DynamicApiTestEventDto> Events => _events.ToList();

    public Task<ApiResponse> PublishAsync(Guid eventId, CancellationToken cancellationToken = default)
    {
        _events.Enqueue(new DynamicApiTestEventDto { EventId = eventId });

        return Task.FromResult(new ApiResponse());
    }

    public Task<ApiResponse> PublishAsync(string eventCode, CancellationToken cancellationToken = default)
    {
        _events.Enqueue(new DynamicApiTestEventDto { EventCode = eventCode });

        return Task.FromResult(new ApiResponse());
    }
}

internal sealed class DynamicApiTestCache : IDynamicApiCache
{
    private readonly DynamicApiMemoryCache _inner;

    public DynamicApiTestCache(Guid dynamicApiId, IMemoryCache memoryCache)
    {
        _inner = new DynamicApiMemoryCache(dynamicApiId, null, memoryCache);
    }

    public Task<T?> GetAsync<T>(string key, CancellationToken cancellationToken = default) => _inner.GetAsync<T>(key, cancellationToken);

    public Task SetAsync<T>(string key, T value, TimeSpan? ttl = null, CancellationToken cancellationToken = default) => _inner.SetAsync(key, value, ttl, cancellationToken);

    public Task RemoveAsync(string key, CancellationToken cancellationToken = default) => _inner.RemoveAsync(key, cancellationToken);

    public Task<bool> ExistsAsync(string key, CancellationToken cancellationToken = default) => _inner.ExistsAsync(key, cancellationToken);
}