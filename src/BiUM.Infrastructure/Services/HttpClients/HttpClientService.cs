using BiUM.Contract.Enums;
using BiUM.Contract.Models.Api;
using BiUM.Core.Authorization;
using BiUM.Core.Caching;
using BiUM.Core.Caching.InMemory;
using BiUM.Core.Caching.Redis;
using BiUM.Core.Common.Configs;
using BiUM.Core.Constants;
using BiUM.Core.HttpClients;
using BiUM.Core.Serialization;
using BiUM.Infrastructure.Common.Models;
using BiUM.Infrastructure.Middlewares;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.ObjectPool;
using Microsoft.Extensions.Options;
using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Infrastructure.Services.HttpClients;

public class HttpClientService : IHttpClientsService
{
    private const int UrlMaxLength = 2048;

    private static readonly ObjectPool<StringBuilder> StringBuilderPool =
        new DefaultObjectPoolProvider().Create(
            new StringBuilderPooledObjectPolicy { InitialCapacity = UrlMaxLength, MaximumRetainedCapacity = UrlMaxLength * 4 });

    private const int SuccessLogUrlMaxChars = 512;

    private const int FailureLogRequestMaxChars = 2048;

    private const int FailureLogUrlMaxChars = 1024;

    private const int FailureLogJsonMaxChars = 1536;

    private const string JsonContentType = "application/json";

    private const string DeserializationFailedErrorCode = "deserialization_failed";
    private const string UnexpectedSuccessErrorCode = "unexpected_success_response";
    internal const string ExternalServiceErrorCode = "external_service_error";

    private static readonly TimeSpan Timeout = new(0, 5, 0);
    private static readonly TimeSpan ServiceInfoL1CacheTtl = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan ServiceInfoL2CacheTtl = TimeSpan.FromDays(1);
    // H-5: SemaphoreSlim sliding expiry — entries evicted after 30 min idle instead of accumulating forever.
    private static readonly TimeSpan ServiceInfoLockSlide = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan ServiceInfoLockWait = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ServiceInfoRequestTimeout = TimeSpan.FromSeconds(10);
    private static readonly ConcurrentDictionary<Guid, ServiceDto> _lastKnownServices = new();
    private static readonly MediaTypeHeaderValue JsonMediaTypeHeaderValue = new(JsonContentType);

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly ICorrelationContextAccessor _correlationContextAccessor;
    private readonly ICorrelationContextSerializer _correlationContextSerializer;
    private readonly JsonSerializerOptions _jsonSerializerOptions;
    private readonly BiAppOptions _appOptions;
    private readonly HttpClientsOptions _httpClientOptions;
    private readonly IRedisClient? _redisClient;
    private readonly IInMemoryClient? _inMemoryClient;
    private readonly IMemoryCache _semaphoreLocks;

    private readonly bool _isProductionLike;

    private readonly ILogger<HttpClientService> _logger;

    public HttpClientService(
        IHttpClientFactory httpClientFactory,
        IHttpContextAccessor httpContextAccessor,
        IHostEnvironment environment,
        ICorrelationContextAccessor correlationContextAccessor,
        ICorrelationContextSerializer correlationContextSerializer,
        JsonSerializerOptions jsonSerializerOptions,
        IOptions<BiAppOptions> appOptionsAccessor,
        IOptions<HttpClientsOptions> httpClientOptionsAccessor,
        IEnumerable<IRedisClient> redisClients,
        IEnumerable<IInMemoryClient> inMemoryClients,
        IMemoryCache semaphoreLocks,
        ILogger<HttpClientService> logger)
    {
        _httpClientFactory = httpClientFactory;
        _httpContextAccessor = httpContextAccessor;
        _correlationContextAccessor = correlationContextAccessor;
        _correlationContextSerializer = correlationContextSerializer;
        _jsonSerializerOptions = jsonSerializerOptions;
        _appOptions = appOptionsAccessor.Value;
        _httpClientOptions = httpClientOptionsAccessor.Value;
        _redisClient = redisClients.FirstOrDefault();
        _inMemoryClient = inMemoryClients.FirstOrDefault();
        _semaphoreLocks = semaphoreLocks;
        _logger = logger;

        _isProductionLike = environment.IsProductionLike(_appOptions);
    }

    public async Task<ApiResponse> CallService(
        Guid serviceId,
        Dictionary<string, dynamic>? parameters = null,
        IReadOnlyList<Guid>? selectedIds = null,
        IReadOnlyList<Guid>? excludedIds = null,
        string? q = null,
        int? pageStart = null,
        int? pageSize = null,
        CancellationToken cancellationToken = default)
    {
        return await CallServiceBase<Void>(
            serviceId: serviceId,
            parameters: parameters,
            selectedIds: selectedIds,
            excludedIds: excludedIds,
            q: q,
            pageStart: pageStart,
            pageSize: pageSize,
            returnValue: false,
            cancellationToken: cancellationToken);
    }

    public async Task<ApiResponse<TResponse>> CallService<TResponse>(
        Guid serviceId,
        Dictionary<string, dynamic>? parameters = null,
        IReadOnlyList<Guid>? selectedIds = null,
        IReadOnlyList<Guid>? excludedIds = null,
        string? q = null,
        int? pageStart = null,
        int? pageSize = null,
        CancellationToken cancellationToken = default)
    {
        return (ApiResponse<TResponse>)await CallServiceBase<TResponse>(
            serviceId: serviceId,
            parameters: parameters,
            selectedIds: selectedIds,
            excludedIds: excludedIds,
            q: q,
            pageStart: pageStart,
            pageSize: pageSize,
            returnValue: true,
            cancellationToken: cancellationToken);
    }

    public async Task<PaginatedApiResponse<TResponse>> CallPaginatedService<TResponse>(
        Guid serviceId,
        Dictionary<string, dynamic>? parameters = null,
        IReadOnlyList<Guid>? selectedIds = null,
        IReadOnlyList<Guid>? excludedIds = null,
        string? q = null,
        int? pageStart = null,
        int? pageSize = null,
        CancellationToken cancellationToken = default)
    {
        return (PaginatedApiResponse<TResponse>)await CallServiceBase<TResponse>(
            serviceId: serviceId,
            parameters: parameters,
            selectedIds: selectedIds,
            excludedIds: excludedIds,
            q: q,
            pageStart: pageStart,
            pageSize: pageSize,
            returnValue: true,
            paginatedResponse: true,
            cancellationToken: cancellationToken);
    }

    public async Task<ApiResponse> CallService(
        Guid serviceId,
        Guid targetMicroserviceId,
        Dictionary<string, dynamic>? parameters = null,
        IReadOnlyList<Guid>? selectedIds = null,
        IReadOnlyList<Guid>? excludedIds = null,
        string? q = null,
        int? pageStart = null,
        int? pageSize = null,
        CancellationToken cancellationToken = default)
    {
        return await CallServiceBase<Void>(
            serviceId: serviceId,
            parameters: parameters,
            selectedIds: selectedIds,
            excludedIds: excludedIds,
            q: q,
            pageStart: pageStart,
            pageSize: pageSize,
            returnValue: false,
            targetMicroserviceId: targetMicroserviceId,
            cancellationToken: cancellationToken);
    }

    public async Task<ApiResponse<TResponse>> CallService<TResponse>(
        Guid serviceId,
        Guid targetMicroserviceId,
        Dictionary<string, dynamic>? parameters = null,
        IReadOnlyList<Guid>? selectedIds = null,
        IReadOnlyList<Guid>? excludedIds = null,
        string? q = null,
        int? pageStart = null,
        int? pageSize = null,
        CancellationToken cancellationToken = default)
    {
        return (ApiResponse<TResponse>)await CallServiceBase<TResponse>(
            serviceId: serviceId,
            parameters: parameters,
            selectedIds: selectedIds,
            excludedIds: excludedIds,
            q: q,
            pageStart: pageStart,
            pageSize: pageSize,
            returnValue: true,
            targetMicroserviceId: targetMicroserviceId,
            cancellationToken: cancellationToken);
    }

    public async Task<PaginatedApiResponse<TResponse>> CallPaginatedService<TResponse>(
        Guid serviceId,
        Guid targetMicroserviceId,
        Dictionary<string, dynamic>? parameters = null,
        IReadOnlyList<Guid>? selectedIds = null,
        IReadOnlyList<Guid>? excludedIds = null,
        string? q = null,
        int? pageStart = null,
        int? pageSize = null,
        CancellationToken cancellationToken = default)
    {
        return (PaginatedApiResponse<TResponse>)await CallServiceBase<TResponse>(
            serviceId: serviceId,
            parameters: parameters,
            selectedIds: selectedIds,
            excludedIds: excludedIds,
            q: q,
            pageStart: pageStart,
            pageSize: pageSize,
            returnValue: true,
            paginatedResponse: true,
            targetMicroserviceId: targetMicroserviceId,
            cancellationToken: cancellationToken);
    }

    public Task<ApiResponse<TResponse>> Get<TResponse>(
        string url,
        Dictionary<string, dynamic>? parameters = null,
        bool external = false,
        string? q = null,
        int? pageStart = null,
        int? pageSize = null,
        CancellationToken cancellationToken = default)
    {
        return GetCore<TResponse>(url, null, parameters, external, q, pageStart, pageSize, cancellationToken);
    }

    public Task<ApiResponse<TResponse>> Get<TResponse>(
        string url,
        Guid targetMicroserviceId,
        Dictionary<string, dynamic>? parameters = null,
        string? q = null,
        int? pageStart = null,
        int? pageSize = null,
        CancellationToken cancellationToken = default)
    {
        return GetCore<TResponse>(url, targetMicroserviceId, parameters, false, q, pageStart, pageSize, cancellationToken);
    }

    public Task<PaginatedApiResponse<TResponse>> GetPaginated<TResponse>(
        string url,
        Dictionary<string, dynamic>? parameters = null,
        bool external = false,
        string? q = null,
        int? pageStart = null,
        int? pageSize = null,
        CancellationToken cancellationToken = default)
    {
        return GetPaginatedCore<TResponse>(url, null, parameters, external, q, pageStart, pageSize, cancellationToken);
    }

    public Task<PaginatedApiResponse<TResponse>> GetPaginated<TResponse>(
        string url,
        Guid targetMicroserviceId,
        Dictionary<string, dynamic>? parameters = null,
        string? q = null,
        int? pageStart = null,
        int? pageSize = null,
        CancellationToken cancellationToken = default)
    {
        return GetPaginatedCore<TResponse>(url, targetMicroserviceId, parameters, false, q, pageStart, pageSize, cancellationToken);
    }

    public Task<ApiResponse<string>> GetContent(
        string url,
        Dictionary<string, dynamic>? parameters = null,
        bool external = false,
        string? q = null,
        int? pageStart = null,
        int? pageSize = null,
        CancellationToken cancellationToken = default)
    {
        return GetContentCore(url, null, parameters, external, q, pageStart, pageSize, cancellationToken);
    }

    public Task<ApiResponse<string>> GetContent(
        string url,
        Guid targetMicroserviceId,
        Dictionary<string, dynamic>? parameters = null,
        string? q = null,
        int? pageStart = null,
        int? pageSize = null,
        CancellationToken cancellationToken = default)
    {
        return GetContentCore(url, targetMicroserviceId, parameters, false, q, pageStart, pageSize, cancellationToken);
    }

    public Task<ApiResponse> Post(
        string url,
        Dictionary<string, dynamic>? parameters = null,
        bool external = false,
        CancellationToken cancellationToken = default)
    {
        return PostCore(url, null, parameters, external, cancellationToken);
    }

    public Task<ApiResponse> Post(
        string url,
        Guid targetMicroserviceId,
        Dictionary<string, dynamic>? parameters = null,
        CancellationToken cancellationToken = default)
    {
        return PostCore(url, targetMicroserviceId, parameters, false, cancellationToken);
    }

    public Task<ApiResponse<TResponse>> Post<TResponse>(
        string url,
        Dictionary<string, dynamic>? parameters = null,
        bool external = false,
        CancellationToken cancellationToken = default)
    {
        return PostCore<TResponse>(url, null, parameters, external, cancellationToken);
    }

    public Task<ApiResponse<TResponse>> Post<TResponse>(
        string url,
        Guid targetMicroserviceId,
        Dictionary<string, dynamic>? parameters = null,
        CancellationToken cancellationToken = default)
    {
        return PostCore<TResponse>(url, targetMicroserviceId, parameters, false, cancellationToken);
    }

    private async Task<ApiResponse<TResponse>> GetCore<TResponse>(
        string url,
        Guid? targetMicroserviceId,
        Dictionary<string, dynamic>? parameters,
        bool external,
        string? q,
        int? pageStart,
        int? pageSize,
        CancellationToken cancellationToken)
    {
        var originalUrl = url;
        string? finalUrl = null;
        var httpMethod = HttpMethod.Get;

        var startTimestamp = Stopwatch.GetTimestamp();
        TimeSpan? elapsed = null;

        try
        {
            url = await ResolveUrlAsync(url, targetMicroserviceId, cancellationToken);

            var httpClient = GetHttpClient(url);

            parameters = CloneParameters(parameters);

            parameters = AddSearchAndPagination(parameters, q, pageStart, pageSize);

            finalUrl = AppendParametersAsQueryString(url, parameters);

            using var request = CreateRequestMessage(httpMethod, finalUrl);

            TryAddCorrelationContext(request);

            using var response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

            elapsed = Stopwatch.GetElapsedTime(startTimestamp);

            var result =
                await TryDeserializeApiResponse<TResponse>(
                    response,
                    external: external,
                    isSuccessful: response.IsSuccessStatusCode,
                    cancellationToken: cancellationToken);

            LogHttpClientFailureIfNeeded(nameof(Get), httpMethod, finalUrl, response, result, null, FormatOutboundRequestForLog(httpMethod, finalUrl, parameters));

            LogHttpClientSuccessIfEnabled(nameof(Get), httpMethod, finalUrl, elapsed, response, result);

            return result;
        }
        catch (Exception ex)
        {
            elapsed ??= Stopwatch.GetElapsedTime(startTimestamp);

            LogHttpClientException(nameof(Get), ex, finalUrl ?? originalUrl, httpMethod, null, FormatOutboundRequestForLog(httpMethod, finalUrl ?? originalUrl, parameters));

            var result = new ApiResponse<TResponse>();

            result.AddMessage(new ResponseMessage()
            {
                Code = ex.ToErrorCode(),
                Message = ex.Message,
                Exception = _isProductionLike ? ex.Message : ex.ToString(),
                Severity = MessageSeverity.Error
            });

            return result;
        }
    }

    private async Task<PaginatedApiResponse<TResponse>> GetPaginatedCore<TResponse>(
        string url,
        Guid? targetMicroserviceId,
        Dictionary<string, dynamic>? parameters,
        bool external,
        string? q,
        int? pageStart,
        int? pageSize,
        CancellationToken cancellationToken)
    {
        var originalUrl = url;
        string? finalUrl = null;
        var httpMethod = HttpMethod.Get;

        var startTimestamp = Stopwatch.GetTimestamp();
        TimeSpan? elapsed = null;

        try
        {
            url = await ResolveUrlAsync(url, targetMicroserviceId, cancellationToken);

            var httpClient = GetHttpClient(url);

            parameters = CloneParameters(parameters);

            parameters = AddSearchAndPagination(parameters, q, pageStart, pageSize);

            finalUrl = AppendParametersAsQueryString(url, parameters);

            using var request = CreateRequestMessage(httpMethod, finalUrl);

            TryAddCorrelationContext(request);

            using var response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

            elapsed = Stopwatch.GetElapsedTime(startTimestamp);

            var result =
                await TryDeserializePaginatedApiResponse<TResponse>(
                    response,
                    external: external,
                    isSuccessful: response.IsSuccessStatusCode,
                    cancellationToken: cancellationToken);

            LogHttpClientFailureIfNeeded(nameof(GetPaginated), httpMethod, finalUrl, response, result, null, FormatOutboundRequestForLog(httpMethod, finalUrl, parameters));

            LogHttpClientSuccessIfEnabled(nameof(GetPaginated), httpMethod, finalUrl, elapsed, response, result);

            return result;
        }
        catch (Exception ex)
        {
            elapsed ??= Stopwatch.GetElapsedTime(startTimestamp);

            LogHttpClientException(nameof(GetPaginated), ex, finalUrl ?? originalUrl, httpMethod, null, FormatOutboundRequestForLog(httpMethod, finalUrl ?? originalUrl, parameters));

            var result = new PaginatedApiResponse<TResponse>();

            result.AddMessage(new ResponseMessage()
            {
                Code = ex.ToErrorCode(),
                Message = ex.Message,
                Exception = _isProductionLike ? ex.Message : ex.ToString(),
                Severity = MessageSeverity.Error
            });

            return result;
        }
    }

    private async Task<ApiResponse<string>> GetContentCore(
        string url,
        Guid? targetMicroserviceId,
        Dictionary<string, dynamic>? parameters,
        bool external,
        string? q,
        int? pageStart,
        int? pageSize,
        CancellationToken cancellationToken)
    {
        var originalUrl = url;
        string? finalUrl = null;
        var httpMethod = HttpMethod.Get;

        var startTimestamp = Stopwatch.GetTimestamp();
        TimeSpan? elapsed = null;

        try
        {
            url = await ResolveUrlAsync(url, targetMicroserviceId, cancellationToken);

            var httpClient = GetHttpClient(url);

            parameters = CloneParameters(parameters);

            parameters = AddSearchAndPagination(parameters, q, pageStart, pageSize);

            finalUrl = AppendParametersAsQueryString(url, parameters);

            using var request = CreateRequestMessage(httpMethod, finalUrl);

            TryAddCorrelationContext(request);

            using var response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

            elapsed = Stopwatch.GetElapsedTime(startTimestamp);

            var result = await TryReadApiResponseContent(
                response,
                external: external,
                isSuccessful: response.IsSuccessStatusCode,
                cancellationToken: cancellationToken);

            LogHttpClientFailureIfNeeded(nameof(GetContent), httpMethod, finalUrl, response, result, null, FormatOutboundRequestForLog(httpMethod, finalUrl, parameters));

            LogHttpClientSuccessIfEnabled(nameof(GetContent), httpMethod, finalUrl, elapsed, response, result);

            return result;
        }
        catch (Exception ex)
        {
            elapsed ??= Stopwatch.GetElapsedTime(startTimestamp);

            LogHttpClientException(nameof(GetContent), ex, finalUrl ?? originalUrl, httpMethod, null, FormatOutboundRequestForLog(httpMethod, finalUrl ?? originalUrl, parameters));

            var result = new ApiResponse<string>();

            result.AddMessage(new ResponseMessage()
            {
                Code = ex.ToErrorCode(),
                Message = ex.Message,
                Exception = _isProductionLike ? ex.Message : ex.ToString(),
                Severity = MessageSeverity.Error
            });

            return result;
        }
    }

    private async Task<ApiResponse> PostCore(
        string url,
        Guid? targetMicroserviceId,
        Dictionary<string, dynamic>? parameters,
        bool external,
        CancellationToken cancellationToken)
    {
        var originalUrl = url;
        string? finalUrl = null;
        var httpMethod = HttpMethod.Post;

        var startTimestamp = Stopwatch.GetTimestamp();
        TimeSpan? elapsed = null;

        try
        {
            url = await ResolveUrlAsync(url, targetMicroserviceId, cancellationToken);

            finalUrl = url;

            var httpClient = GetHttpClient(url);

            using var request = CreateRequestMessage(httpMethod, url);

            request.Content = JsonContent.Create(parameters, JsonMediaTypeHeaderValue, _jsonSerializerOptions);

            TryAddCorrelationContext(request);

            using var response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

            elapsed = Stopwatch.GetElapsedTime(startTimestamp);

            var result =
                await TryDeserializeApiResponse(
                    response,
                    external: external,
                    isSuccessful: response.IsSuccessStatusCode,
                    cancellationToken: cancellationToken);

            LogHttpClientFailureIfNeeded(nameof(Post), httpMethod, finalUrl, response, result, null, FormatOutboundRequestForLog(httpMethod, finalUrl, parameters));

            LogHttpClientSuccessIfEnabled(nameof(Post), httpMethod, finalUrl, elapsed, response, result);

            return result;
        }
        catch (Exception ex)
        {
            elapsed ??= Stopwatch.GetElapsedTime(startTimestamp);

            LogHttpClientException(nameof(Post), ex, finalUrl ?? originalUrl, httpMethod, null, FormatOutboundRequestForLog(httpMethod, finalUrl ?? originalUrl, parameters));

            var result = new ApiResponse();

            result.AddMessage(new ResponseMessage()
            {
                Code = ex.ToErrorCode(),
                Message = ex.Message,
                Exception = _isProductionLike ? ex.Message : ex.ToString(),
                Severity = MessageSeverity.Error
            });

            return result;
        }
    }

    private async Task<ApiResponse<TResponse>> PostCore<TResponse>(
        string url,
        Guid? targetMicroserviceId,
        Dictionary<string, dynamic>? parameters,
        bool external,
        CancellationToken cancellationToken)
    {
        var originalUrl = url;
        string? finalUrl = null;
        var httpMethod = HttpMethod.Post;

        var startTimestamp = Stopwatch.GetTimestamp();
        TimeSpan? elapsed = null;

        try
        {
            url = await ResolveUrlAsync(url, targetMicroserviceId, cancellationToken);

            finalUrl = url;

            var httpClient = GetHttpClient(url);

            using var request = CreateRequestMessage(httpMethod, url);

            request.Content = JsonContent.Create(parameters, JsonMediaTypeHeaderValue, _jsonSerializerOptions);

            TryAddCorrelationContext(request);

            using var response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

            elapsed = Stopwatch.GetElapsedTime(startTimestamp);

            var result =
                await TryDeserializeApiResponse<TResponse>(
                    response,
                    external: external,
                    isSuccessful: response.IsSuccessStatusCode,
                    cancellationToken: cancellationToken);

            LogHttpClientFailureIfNeeded(nameof(Post), httpMethod, finalUrl, response, result, null, FormatOutboundRequestForLog(httpMethod, finalUrl, parameters));

            LogHttpClientSuccessIfEnabled(nameof(Post), httpMethod, finalUrl, elapsed, response, result);

            return result;
        }
        catch (Exception ex)
        {
            elapsed ??= Stopwatch.GetElapsedTime(startTimestamp);

            LogHttpClientException(nameof(Post), ex, finalUrl ?? originalUrl, httpMethod, null, FormatOutboundRequestForLog(httpMethod, finalUrl ?? originalUrl, parameters));

            var result = new ApiResponse<TResponse>();

            result.AddMessage(new ResponseMessage()
            {
                Code = ex.ToErrorCode(),
                Message = ex.Message,
                Exception = _isProductionLike ? ex.Message : ex.ToString(),
                Severity = MessageSeverity.Error
            });

            return result;
        }
    }

    private async Task<ApiResponse> CallServiceBase<TResponse>(
        Guid serviceId,
        Dictionary<string, dynamic>? parameters = null,
        IReadOnlyList<Guid>? selectedIds = null,
        IReadOnlyList<Guid>? excludedIds = null,
        string? q = null,
        int? pageStart = null,
        int? pageSize = null,
        bool returnValue = true,
        bool paginatedResponse = false,
        Guid? targetMicroserviceId = null,
        CancellationToken cancellationToken = default)
    {
        string? serviceUrl = null;
        string? finalUrl = null;
        HttpMethod? httpMethod = null;

        var startTimestamp = Stopwatch.GetTimestamp();
        TimeSpan? elapsed = null;

        try
        {
            var serviceResult = await GetServiceInfoAsync(serviceId, cancellationToken);

            if (!serviceResult.Success)
            {
                var result = returnValue
                    ? paginatedResponse ? new PaginatedApiResponse<TResponse>() : new ApiResponse<TResponse>()
                    : new ApiResponse();

                result.AddMessage(serviceResult);

                LogHttpClientFailureIfNeeded(nameof(CallService), null, null, null, result, serviceId, FormatOutboundRequestForLog(null, null, parameters, serviceId));

                return result;
            }

            if (serviceResult.Value is null)
            {
                var result = returnValue
                    ? paginatedResponse ? new PaginatedApiResponse<TResponse>() : new ApiResponse<TResponse>()
                    : new ApiResponse();

                result.AddMessage(new ResponseMessage()
                {
                    Code = "value_error",
                    Message = "Unable to get service info",
                    Severity = MessageSeverity.Error
                });

                LogHttpClientFailureIfNeeded(nameof(CallService), null, null, null, result, serviceId, FormatOutboundRequestForLog(null, null, parameters, serviceId));

                return result;
            }

            var service = serviceResult.Value;

            serviceUrl = service.Url;

            var isExternal = service.Type == Ids.Parameter.ServiceType.Values.External;

            if (isExternal && targetMicroserviceId is not null)
            {
                throw new InvalidOperationException("A target microservice cannot be used with an external service.");
            }

            var targetRootPath = targetMicroserviceId is { } microserviceId
                ? await GetMicroserviceRootPathAsync(microserviceId, cancellationToken)
                : null;

            parameters = CloneParameters(parameters);

            parameters = AddSearchAndPagination(parameters, q, pageStart, pageSize, selectedIds, excludedIds);

            var (rFinalUrl, rHttpMethod, response) =
                isExternal
                    ? await ExecuteExternalCallAsync(service, parameters, cancellationToken)
                    : await ExecuteInternalCallAsync(service, parameters, targetRootPath, targetMicroserviceId, cancellationToken);

            elapsed = Stopwatch.GetElapsedTime(startTimestamp);

            using var disposableResponse = response;

            finalUrl = rFinalUrl;
            httpMethod = rHttpMethod;

            {
                var result =
                    returnValue
                        ? paginatedResponse
                            ? await TryDeserializePaginatedApiResponse<TResponse>(
                                response,
                                external: isExternal,
                                isSuccessful: response.IsSuccessStatusCode,
                                cancellationToken: cancellationToken)
                            : await TryDeserializeApiResponse<TResponse>(
                                response,
                                external: isExternal,
                                isSuccessful: response.IsSuccessStatusCode,
                                cancellationToken: cancellationToken)
                        : await TryDeserializeApiResponse(
                            response,
                            external: isExternal,
                            isSuccessful: response.IsSuccessStatusCode,
                            cancellationToken: cancellationToken);

                LogHttpClientFailureIfNeeded(nameof(CallService), httpMethod, finalUrl, response, result, serviceId, FormatOutboundRequestForLog(httpMethod, finalUrl, parameters, serviceId));

                LogHttpClientSuccessIfEnabled(nameof(CallService), httpMethod, finalUrl, elapsed, response, result, serviceId);

                return result;
            }
        }
        catch (Exception ex)
        {
            elapsed ??= Stopwatch.GetElapsedTime(startTimestamp);

            LogHttpClientException(nameof(CallService), ex, serviceUrl ?? finalUrl, httpMethod, serviceId, FormatOutboundRequestForLog(httpMethod, finalUrl ?? serviceUrl, parameters, serviceId));

            var result = returnValue
                ? paginatedResponse ? new PaginatedApiResponse<TResponse>() : new ApiResponse<TResponse>()
                : new ApiResponse();

            result.AddMessage(new ResponseMessage()
            {
                Code = ex.ToErrorCode(),
                Message = ex.Message,
                Exception = _isProductionLike ? ex.Message : ex.ToString(),
                Severity = MessageSeverity.Error
            });

            return result;
        }
    }

    private async Task<(string, HttpMethod, HttpResponseMessage)> ExecuteInternalCallAsync(
        ServiceDto service,
        Dictionary<string, dynamic>? parameters,
        string? targetRootPath,
        Guid? targetMicroserviceId,
        CancellationToken cancellationToken = default)
    {
        string? url;
        string? finalUrl;

        if (targetRootPath is not null)
        {
            url = GetTargetMicroserviceUrl(targetRootPath, service.Url);
        }
        else if (service.Type == Ids.Parameter.ServiceType.Values.Crud ||
            service.Type == Ids.Parameter.ServiceType.Values.DynamicApi)
        {
            if (string.IsNullOrEmpty(service.MicroserviceRootPath))
            {
                throw new InvalidOperationException("Microservice root path is not defined for the internal service call.");
            }

            url = _httpClientOptions.GetFullUrl(service.MicroserviceRootPath, service.Url);
        }
        else
        {
            url = _httpClientOptions.GetFullUrl(service.Url);
        }

        var httpMethod = ResolveHttpMethod(service.HttpType);

        HttpRequestMessage? request;

        if (httpMethod == HttpMethod.Get)
        {
            finalUrl = AppendParametersAsQueryString(url, parameters);

            request = CreateRequestMessage(HttpMethod.Get, finalUrl);
        }
        else if (httpMethod == HttpMethod.Post)
        {
            finalUrl = url;

            request = CreateRequestMessage(HttpMethod.Post, url);

            request.Content = JsonContent.Create(parameters, JsonMediaTypeHeaderValue, _jsonSerializerOptions);
        }
        else if (httpMethod == HttpMethod.Put)
        {
            finalUrl = url;

            request = CreateRequestMessage(HttpMethod.Put, url);

            request.Content = JsonContent.Create(parameters, JsonMediaTypeHeaderValue, _jsonSerializerOptions);
        }
        else if (httpMethod == HttpMethod.Delete)
        {
            finalUrl = AppendParametersAsQueryString(url, parameters);

            request = CreateRequestMessage(HttpMethod.Delete, finalUrl);
        }
        else
        {
            throw new NotSupportedException($"HTTP method '{httpMethod.Method}' is not supported for internal service calls.");
        }

        TryAddCorrelationContext(request);

        AddServiceIdentityHeaders(request, service.Id, targetMicroserviceId ?? service.MicroserviceId);

        var httpClient = GetHttpClient(service);

        var response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

        return (finalUrl, httpMethod, response);
    }

    private async Task<(string, HttpMethod, HttpResponseMessage)> ExecuteExternalCallAsync(
        ServiceDto service,
        Dictionary<string, dynamic>? parameters,
        CancellationToken cancellationToken)
    {
        var url = service.Url;

        string? finalUrl;

        var authentication = service.Authentication;

        if (authentication is not null && authentication.AuthType == Ids.Parameter.ServiceAuthType.Values.ApiKeyQuery)
        {
            if (!string.IsNullOrEmpty(authentication.ApiKey))
            {
                var queryKeyName =
                    string.IsNullOrEmpty(authentication.ApiKeyHeaderName)
                        ? "apiKey"
                        : authentication.ApiKeyHeaderName;

                parameters ??= [];

                parameters[queryKeyName] = authentication.ApiKey;
            }
        }

        var httpMethod = ResolveHttpMethod(service.HttpType);

        HttpRequestMessage request;

        if (httpMethod == HttpMethod.Post || httpMethod == HttpMethod.Put)
        {
            finalUrl = url;

            request = new HttpRequestMessage(httpMethod, finalUrl);

            if (parameters?.Count > 0)
            {
                request.Content = JsonContent.Create(parameters, JsonMediaTypeHeaderValue, _jsonSerializerOptions);
            }
        }
        else
        {
            finalUrl = AppendParametersAsQueryString(url, parameters);

            request = new HttpRequestMessage(httpMethod, finalUrl);
        }

        if (authentication is not null)
        {
            await ApplyAuthenticationAsync(request, authentication, cancellationToken);
        }

        var httpClient = GetHttpClient(finalUrl);

        var response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

        return (finalUrl, httpMethod, response);
    }

    private HttpClient GetHttpClient(ServiceDto service)
    {
        var httpClient = _httpClientFactory.CreateClient($"ms:{service.MicroserviceId}");

        var timeout = service.TimeoutMs.HasValue && service.TimeoutMs.Value > 0
            ? TimeSpan.FromMilliseconds(service.TimeoutMs.Value)
            : Timeout;

        httpClient.Timeout = timeout;

        return httpClient;
    }

    private HttpClient GetHttpClient(string url)
    {
        var uri = new Uri(url);
        var httpClient = _httpClientFactory.CreateClient($"{uri.Host}:{uri.Port}");

        httpClient.Timeout = Timeout;

        return httpClient;
    }

    private async Task<string> ResolveUrlAsync(string url, Guid? targetMicroserviceId, CancellationToken cancellationToken)
    {
        if (targetMicroserviceId is not { } microserviceId)
        {
            return _httpClientOptions.GetFullUrl(url);
        }

        var rootPath = await GetMicroserviceRootPathAsync(microserviceId, cancellationToken);

        return GetTargetMicroserviceUrl(rootPath, url);
    }

    private string GetTargetMicroserviceUrl(string rootPath, string url)
    {
        if (!HttpClientsOptions.IsBaseUrl(url))
        {
            throw new InvalidOperationException($"A target microservice can only be used with /api/base urls. Url={url}");
        }

        return _httpClientOptions.GetFullUrl(rootPath, url);
    }

    private async Task<string> GetMicroserviceRootPathAsync(Guid microserviceId, CancellationToken cancellationToken)
    {
        const string getMicroserviceUrl = "/api/configuration/Microservice/GetMicroservice";

        var cacheKey = CacheKeys.HttpClientService.Configuration.Microservice(microserviceId);

        if (_inMemoryClient is not null)
        {
            try
            {
                var l1 = await _inMemoryClient.GetAsync<MicroserviceDto>(cacheKey).ConfigureAwait(false);

                if (!string.IsNullOrWhiteSpace(l1.Value?.RootPath))
                {
                    return l1.Value.RootPath;
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "InMemory cache read failed for microservice info MicroserviceId={MicroserviceId}", microserviceId);
            }
        }

        if (_redisClient is not null)
        {
            try
            {
                var l2 = await _redisClient.GetAsync<MicroserviceDto>(cacheKey).ConfigureAwait(false);

                if (!string.IsNullOrWhiteSpace(l2.Value?.RootPath))
                {
                    await AddMicroserviceToMemoryAsync(cacheKey, l2.Value);

                    return l2.Value.RootPath;
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Redis cache read failed for microservice info MicroserviceId={MicroserviceId}", microserviceId);
            }
        }

        var parameters = AddSearchAndPagination(new([new("Id", microserviceId.ToString())]));
        var finalUrl = AppendParametersAsQueryString(_httpClientOptions.GetFullUrl(getMicroserviceUrl), parameters);
        using var request = CreateRequestMessage(HttpMethod.Get, finalUrl);

        TryAddCorrelationContext(request);

        using var response = await GetHttpClient(finalUrl).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);

        var result = await TryDeserializeApiResponse<MicroserviceDto>(
            response,
            external: false,
            isSuccessful: response.IsSuccessStatusCode,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        LogHttpClientFailureIfNeeded(nameof(GetMicroserviceRootPathAsync), HttpMethod.Get, finalUrl, response, result, null, FormatOutboundRequestForLog(HttpMethod.Get, finalUrl, parameters));

        if (!result.Success || string.IsNullOrWhiteSpace(result.Value?.RootPath))
        {
            throw new InvalidOperationException($"Root path of microservice {microserviceId} could not be resolved.");
        }

        if (_redisClient is not null)
        {
            try
            {
                await _redisClient.AddAsync(cacheKey, result.Value, ServiceInfoL2CacheTtl).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Redis cache write failed for microservice info MicroserviceId={MicroserviceId}", microserviceId);
            }
        }

        await AddMicroserviceToMemoryAsync(cacheKey, result.Value);

        return result.Value.RootPath;
    }

    private async Task AddMicroserviceToMemoryAsync(string cacheKey, MicroserviceDto microservice)
    {
        if (_inMemoryClient is null)
        {
            return;
        }

        try
        {
            await _inMemoryClient.AddAsync(cacheKey, microservice, ServiceInfoL1CacheTtl).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "InMemory cache write failed for microservice info {CacheKey}", cacheKey);
        }
    }

    private async Task<ApiResponse<ServiceDto>> GetServiceInfoAsync(Guid serviceId, CancellationToken cancellationToken)
    {
        const string getServiceUrl = "/api/configuration/Service/GetService";

        string? finalUrl = null;
        var httpMethod = HttpMethod.Get;
        Dictionary<string, dynamic>? parameters = null;

        var startTimestamp = Stopwatch.GetTimestamp();
        TimeSpan? elapsed = null;

        var cacheKey = CacheKeys.HttpClientService.Configuration.Service(serviceId);

        // L1: InMemory fast path (no lock — per-key locking happens inside GetOrCreateAsync)
        if (_inMemoryClient is not null)
        {
            try
            {
                var l1 = await _inMemoryClient.GetAsync<ServiceDto>(cacheKey).ConfigureAwait(false);

                if (l1.Value is not null)
                {
                    _lastKnownServices[serviceId] = l1.Value;

                    return new ApiResponse<ServiceDto>(l1.Value);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "InMemory cache read failed for service info ServiceId={ServiceId}", serviceId);
            }
        }

        // H-5: semaphores stored in IMemoryCache with sliding expiry — auto-evicted when idle.
        var semaphore = _semaphoreLocks.GetOrCreate(cacheKey, entry =>
        {
            entry.SlidingExpiration = ServiceInfoLockSlide;

            return new SemaphoreSlim(1, 1);
        })!;

        if (!await semaphore.WaitAsync(ServiceInfoLockWait, cancellationToken).ConfigureAwait(false))
        {
            if (_lastKnownServices.TryGetValue(serviceId, out var lastKnownOnWait))
            {
                _logger.LogWarning("Service info lookup is busy, using last known value ServiceId={ServiceId}", serviceId);

                return new ApiResponse<ServiceDto>(lastKnownOnWait);
            }

            var busyResult = new ApiResponse<ServiceDto>();

            busyResult.AddMessage(new ResponseMessage()
            {
                Code = "service_info_timeout",
                Message = $"Service info lookup timed out for {serviceId}",
                Severity = MessageSeverity.Error
            });

            return busyResult;
        }

        try
        {
            // Double-check after acquiring semaphore
            if (_inMemoryClient is not null)
            {
                try
                {
                    var l1 = await _inMemoryClient.GetAsync<ServiceDto>(cacheKey).ConfigureAwait(false);

                    if (l1.Value is not null) return new ApiResponse<ServiceDto>(l1.Value);
                }
                catch { /* non-critical */ }
            }

            if (_redisClient is not null)
            {
                try
                {
                    var l2 = await _redisClient.GetAsync<ServiceDto>(cacheKey).ConfigureAwait(false);

                    if (l2.Value is not null)
                    {
                        if (_inMemoryClient is not null)
                        {
                            try { await _inMemoryClient.AddAsync(cacheKey, l2.Value, ServiceInfoL1CacheTtl).ConfigureAwait(false); }
                            catch { /* non-critical */ }
                        }

                        _lastKnownServices[serviceId] = l2.Value;

                        return new ApiResponse<ServiceDto>(l2.Value);
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Redis cache read failed for service info ServiceId={ServiceId}", serviceId);
                }
            }

            try
            {
                parameters = AddSearchAndPagination(new([new("Id", serviceId.ToString())]));

                finalUrl = AppendParametersAsQueryString(_httpClientOptions.GetFullUrl(getServiceUrl), parameters);

                using var request = CreateRequestMessage(httpMethod, finalUrl);

                TryAddCorrelationContext(request);

                var httpClient = GetHttpClient(finalUrl);

                using var requestTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

                requestTimeout.CancelAfter(ServiceInfoRequestTimeout);

                using var response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, requestTimeout.Token).ConfigureAwait(false);

                elapsed = Stopwatch.GetElapsedTime(startTimestamp);

                var result =
                    await TryDeserializeApiResponse<ServiceDto>(
                        response,
                        external: false,
                        isSuccessful: response.IsSuccessStatusCode,
                        cancellationToken: requestTimeout.Token).ConfigureAwait(false);

                LogHttpClientFailureIfNeeded(nameof(GetServiceInfoAsync), httpMethod, finalUrl, response, result, serviceId, FormatOutboundRequestForLog(httpMethod, finalUrl, parameters, null, serviceId));

                LogHttpClientSuccessIfEnabled(nameof(GetServiceInfoAsync), httpMethod, finalUrl, elapsed, response, result, serviceId);

                if (result.Success && result.Value is not null)
                {
                    _lastKnownServices[serviceId] = result.Value;

                    if (_redisClient is not null)
                    {
                        try { await _redisClient.AddAsync(cacheKey, result.Value, ServiceInfoL2CacheTtl).ConfigureAwait(false); }
                        catch (Exception ex) { _logger.LogWarning(ex, "Redis cache write failed for service info ServiceId={ServiceId}", serviceId); }
                    }

                    if (_inMemoryClient is not null)
                    {
                        try { await _inMemoryClient.AddAsync(cacheKey, result.Value, ServiceInfoL1CacheTtl).ConfigureAwait(false); }
                        catch { /* non-critical */ }
                    }
                }
                else if (_lastKnownServices.TryGetValue(serviceId, out var lastKnownOnFailure))
                {
                    _logger.LogWarning("Service info lookup failed, using last known value ServiceId={ServiceId}", serviceId);

                    return new ApiResponse<ServiceDto>(lastKnownOnFailure);
                }

                return result;
            }
            catch (Exception ex)
            {
                elapsed ??= Stopwatch.GetElapsedTime(startTimestamp);

                parameters ??= new Dictionary<string, dynamic> { ["Id"] = serviceId.ToString() };

                LogHttpClientException(nameof(GetServiceInfoAsync), ex, finalUrl, httpMethod, serviceId, FormatOutboundRequestForLog(httpMethod, finalUrl, parameters, null, serviceId));

                if (_lastKnownServices.TryGetValue(serviceId, out var lastKnownOnException))
                {
                    _logger.LogWarning("Service info lookup failed, using last known value ServiceId={ServiceId}", serviceId);

                    return new ApiResponse<ServiceDto>(lastKnownOnException);
                }

                var result = new ApiResponse<ServiceDto>();

                result.AddMessage(new ResponseMessage()
                {
                    Code = ex.ToErrorCode(),
                    Message = ex.Message,
                    Exception = _isProductionLike ? ex.Message : ex.ToString(),
                    Severity = MessageSeverity.Error
                });

                return result;
            }
        }
        finally
        {
            semaphore.Release();
        }
    }

    private static string AppendParametersAsQueryString(string url, Dictionary<string, dynamic>? parameters = null)
    {
        var sb = StringBuilderPool.Get();
        try
        {
            sb.Append(url);

            if (parameters is not { Count: > 0 })
            {
                return sb.ToString();
            }

            var hasQuery = url.Contains('?');

            if (!hasQuery)
            {
                sb.Append('?');
            }
            else if (!url.EndsWith('?') && !url.EndsWith('&'))
            {
                sb.Append('&');
            }

            foreach (var parameter in parameters)
            {
                if (parameter.Value is null)
                {
                    continue;
                }

                if (parameter.Value is string stringValue && string.IsNullOrWhiteSpace(stringValue))
                {
                    continue;
                }

                if (parameter.Value is IEnumerable enumerable and not string)
                {
                    foreach (var item in enumerable)
                    {
                        if (item is null)
                        {
                            continue;
                        }

                        sb.Append(parameter.Key);
                        sb.Append('=');
                        sb.Append(Uri.EscapeDataString(item.ToString()!));
                        sb.Append('&');
                    }
                }
                else
                {
                    sb.Append(parameter.Key);
                    sb.Append('=');
                    sb.Append(Uri.EscapeDataString(parameter.Value.ToString()!));
                    sb.Append('&');
                }
            }

            if (sb.Length > 0 && sb[sb.Length - 1] == '&')
            {
                sb.Length--;
            }

            return sb.ToString();
        }
        finally
        {
            sb.Clear();
            StringBuilderPool.Return(sb);
        }
    }

    private static Dictionary<string, dynamic> CloneParameters(Dictionary<string, dynamic>? parameters) =>
        parameters is null or { Count: 0 }
            ? new Dictionary<string, dynamic>(StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, dynamic>(parameters, StringComparer.OrdinalIgnoreCase);

    private static Dictionary<string, dynamic> AddSearchAndPagination(
        Dictionary<string, dynamic>? parameters,
        string? q = null,
        int? pageStart = null,
        int? pageSize = null,
        IReadOnlyList<Guid>? selectedIds = null,
        IReadOnlyList<Guid>? excludedIds = null)
    {
        parameters ??= new Dictionary<string, dynamic>(StringComparer.OrdinalIgnoreCase);

        if (!string.IsNullOrEmpty(q))
        {
            parameters["Q"] = q;
        }

        if (pageStart.HasValue)
        {
            parameters["PageStart"] = pageStart.Value.ToString();
        }

        if (pageSize.HasValue)
        {
            parameters["PageSize"] = pageSize.Value.ToString();
        }

        if (selectedIds?.Count > 0)
        {
            parameters["SelectedIds"] = selectedIds;
        }

        if (excludedIds?.Count > 0)
        {
            parameters["ExcludedIds"] = excludedIds;
        }

        return parameters;
    }

    private static HttpRequestMessage CreateRequestMessage(HttpMethod method, string url) =>
        new(method, url);

    private void TryAddCorrelationContext(HttpRequestMessage request)
    {
        var correlationContext = _correlationContextAccessor.CorrelationContext;

        if (CorrelationContextPassthrough.TryGetHeader(_httpContextAccessor.HttpContext, correlationContext, out var passthroughHeader))
        {
            request.Headers.TryAddWithoutValidation(HeaderKeys.CorrelationContext, passthroughHeader);

            return;
        }

        if (correlationContext is not null)
        {
            var bytes = _correlationContextSerializer.Serialize(correlationContext);

            var base64 = Convert.ToBase64String(bytes);

            request.Headers.TryAddWithoutValidation(HeaderKeys.CorrelationContext, base64);
        }
    }

    internal static void AddServiceIdentityHeaders(HttpRequestMessage request, Guid serviceId, Guid microserviceId)
    {
        request.Headers.Remove(HeaderKeys.ServiceId);
        request.Headers.Remove(HeaderKeys.MicroserviceId);

        if (serviceId != Guid.Empty)
        {
            request.Headers.TryAddWithoutValidation(HeaderKeys.ServiceId, serviceId.ToString());
        }

        if (microserviceId != Guid.Empty)
        {
            request.Headers.TryAddWithoutValidation(HeaderKeys.MicroserviceId, microserviceId.ToString());
        }
    }

    private static HttpMethod ResolveHttpMethod(Guid httpType)
    {
        if (httpType == Ids.Parameter.HttpType.Values.Get)
        {
            return HttpMethod.Get;
        }

        if (httpType == Ids.Parameter.HttpType.Values.Post)
        {
            return HttpMethod.Post;
        }

        if (httpType == Ids.Parameter.HttpType.Values.Put)
        {
            return HttpMethod.Put;
        }

        if (httpType == Ids.Parameter.HttpType.Values.Delete)
        {
            return HttpMethod.Delete;
        }

        if (httpType == Ids.Parameter.HttpType.Values.Patch)
        {
            return HttpMethod.Patch;
        }

        return HttpMethod.Get;
    }

    private async Task ApplyAuthenticationAsync(
        HttpRequestMessage request,
        ServiceAuthenticationDto authentication,
        CancellationToken cancellationToken)
    {
        var authType = authentication.AuthType;

        if (authType == Ids.Parameter.ServiceAuthType.Values.NoAuth)
        {
            return;
        }

        if (authType == Ids.Parameter.ServiceAuthType.Values.Basic)
        {
            if (!string.IsNullOrEmpty(authentication.Username) &&
                !string.IsNullOrEmpty(authentication.Password))
            {
                var credentials =
                    Convert.ToBase64String(
                        Encoding.UTF8.GetBytes($"{authentication.Username}:{authentication.Password}"));

                request.Headers.Authorization = new AuthenticationHeaderValue("Basic", credentials);
            }
        }
        else if (authType == Ids.Parameter.ServiceAuthType.Values.BearerStatic)
        {
            if (!string.IsNullOrEmpty(authentication.ApiKey))
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", authentication.ApiKey);
            }
        }
        else if (authType == Ids.Parameter.ServiceAuthType.Values.ApiKeyHeader)
        {
            if (!string.IsNullOrEmpty(authentication.ApiKey))
            {
                var headerName = string.IsNullOrEmpty(authentication.ApiKeyHeaderName) ? "X-Api-Key" : authentication.ApiKeyHeaderName;

                request.Headers.Add(headerName, authentication.ApiKey);
            }
        }
        else if (authType == Ids.Parameter.ServiceAuthType.Values.CustomHeader)
        {
            if (!string.IsNullOrEmpty(authentication.CustomHeadersJson))
            {
                try
                {
                    var headers = JsonSerializer.Deserialize<Dictionary<string, string>>(authentication.CustomHeadersJson, _jsonSerializerOptions);

                    if (headers is not null)
                    {
                        foreach (var header in headers)
                        {
                            request.Headers.Add(header.Key, header.Value);
                        }
                    }
                }
                catch
                {
                    // ignored
                }
            }
        }
        else if (authType == Ids.Parameter.ServiceAuthType.Values.OAuth2ClientCredentials)
        {
            var token = await GetOAuth2ClientCredentialsTokenAsync(authentication, cancellationToken);

            if (!string.IsNullOrEmpty(token))
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            }
        }
        else if (authType == Ids.Parameter.ServiceAuthType.Values.OAuth2Password)
        {
            var token = await GetOAuth2PasswordTokenAsync(authentication, cancellationToken);

            if (!string.IsNullOrEmpty(token))
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            }
        }
    }

    private async Task<string?> GetOAuth2ClientCredentialsTokenAsync(
        ServiceAuthenticationDto authInfo,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(authInfo.TokenUrl))
        {
            return null;
        }

        try
        {
            var httpClient = GetHttpClient(authInfo.TokenUrl);

            var requestContent = new List<KeyValuePair<string, string>>
            {
                new("grant_type", "client_credentials")
            };

            if (!string.IsNullOrEmpty(authInfo.ClientId))
            {
                requestContent.Add(new KeyValuePair<string, string>("client_id", authInfo.ClientId));
            }

            if (!string.IsNullOrEmpty(authInfo.ClientSecret))
            {
                requestContent.Add(new KeyValuePair<string, string>("client_secret", authInfo.ClientSecret));
            }

            using var request = new HttpRequestMessage(HttpMethod.Post, authInfo.TokenUrl)
            {
                Content = new FormUrlEncodedContent(requestContent)
            };

            using var response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            var responseStream = await response.Content.ReadAsStreamAsync(cancellationToken);
            var tokenResponse = await JsonSerializer.DeserializeAsync<JsonElement>(responseStream, _jsonSerializerOptions, cancellationToken);

            if (tokenResponse.TryGetProperty("access_token", out var accessTokenElement))
            {
                return accessTokenElement.GetString();
            }

            return null;
        }
        catch
        {
            return null;
        }
    }

    private async Task<string?> GetOAuth2PasswordTokenAsync(
        ServiceAuthenticationDto authInfo,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(authInfo.TokenUrl))
        {
            return null;
        }

        try
        {
            var httpClient = GetHttpClient(authInfo.TokenUrl);

            var requestContent = new List<KeyValuePair<string, string>>
            {
                new("grant_type", "password")
            };

            if (!string.IsNullOrEmpty(authInfo.Username))
            {
                requestContent.Add(new KeyValuePair<string, string>("username", authInfo.Username));
            }

            if (!string.IsNullOrEmpty(authInfo.Password))
            {
                requestContent.Add(new KeyValuePair<string, string>("password", authInfo.Password));
            }

            if (!string.IsNullOrEmpty(authInfo.ClientId))
            {
                requestContent.Add(new KeyValuePair<string, string>("client_id", authInfo.ClientId));
            }

            if (!string.IsNullOrEmpty(authInfo.ClientSecret))
            {
                requestContent.Add(new KeyValuePair<string, string>("client_secret", authInfo.ClientSecret));
            }

            if (!string.IsNullOrEmpty(authInfo.Audience))
            {
                requestContent.Add(new KeyValuePair<string, string>("audience", authInfo.Audience));
            }

            if (!string.IsNullOrEmpty(authInfo.Scope))
            {
                requestContent.Add(new KeyValuePair<string, string>("scope", authInfo.Scope));
            }

            using var request = new HttpRequestMessage(HttpMethod.Post, authInfo.TokenUrl)
            {
                Content = new FormUrlEncodedContent(requestContent)
            };

            using var response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            var responseStream = await response.Content.ReadAsStreamAsync(cancellationToken);
            var tokenResponse = await JsonSerializer.DeserializeAsync<JsonElement>(responseStream, _jsonSerializerOptions, cancellationToken);

            if (tokenResponse.TryGetProperty("access_token", out var accessTokenElement))
            {
                return accessTokenElement.GetString();
            }

            return null;
        }
        catch
        {
            return null;
        }
    }

    private string ExtractServiceName(string url)
    {
        if (string.IsNullOrEmpty(url))
        {
            return _appOptions.Domain.ToLowerInvariant();
        }

        try
        {
            if (!Uri.TryCreate(url, UriKind.RelativeOrAbsolute, out var uri))
            {
                return _appOptions.Domain.ToLowerInvariant();
            }

            var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);

            var serviceName = segments.Length > 1 && segments[0] == "api" ? segments[1] : uri.Host;

            return serviceName.ToLowerInvariant();
        }
        catch
        {
            return _appOptions.Domain.ToLowerInvariant();
        }
    }

    private async ValueTask<ApiResponse> TryDeserializeApiResponse(HttpResponseMessage response, bool isSuccessful = false, bool external = false, CancellationToken cancellationToken = default)
    {
        try
        {
            if (external)
            {
                var externalResult = new ApiResponse();

                if (!isSuccessful)
                {
                    var body = await response.Content.ReadAsStringAsync(cancellationToken);

                    externalResult.AddMessage(CreateExternalServiceError(response, body));
                }

                return externalResult;
            }

            var responseStream = await response.Content.ReadAsStreamAsync(cancellationToken);

            var result = await JsonSerializer.DeserializeAsync<ApiResponse>(responseStream, _jsonSerializerOptions, cancellationToken);

            if (result is not null)
            {
                if (isSuccessful)
                {
                    return result;
                }

                if (result.Success)
                {
                    result.AddMessage(new ResponseMessage()
                    {
                        Code = UnexpectedSuccessErrorCode,
                        Message = "The response was expected to be an error, but indicates success.",
                        Severity = MessageSeverity.Error
                    });
                }

                return result;
            }

            result = new ApiResponse();

            result.AddMessage(new ResponseMessage()
            {
                Code = DeserializationFailedErrorCode,
                Message = "Unable to deserialize the response",
                Severity = MessageSeverity.Error
            });

            return result;
        }
        catch (Exception ex)
        {
            var result = new ApiResponse();

            result.AddMessage(new ResponseMessage()
            {
                Code = ex.ToErrorCode(),
                Message = ex.Message,
                Exception = _isProductionLike ? ex.Message : ex.ToString(),
                Severity = MessageSeverity.Error
            });

            return result;
        }
    }

    private async ValueTask<ApiResponse<TResponse>> TryDeserializeApiResponse<TResponse>(HttpResponseMessage response, bool isSuccessful = false, bool external = false, CancellationToken cancellationToken = default)
    {
        try
        {
            if (external)
            {
                var body = await response.Content.ReadAsStringAsync(cancellationToken);
                var externalResult = new ApiResponse<TResponse>();

                if (!isSuccessful)
                {
                    externalResult.Value = TryDeserializeExternalErrorValue<TResponse>(body);
                    externalResult.AddMessage(CreateExternalServiceError(response, body));

                    return externalResult;
                }

                if (!string.IsNullOrWhiteSpace(body))
                {
                    externalResult.Value = JsonSerializer.Deserialize<TResponse>(body, _jsonSerializerOptions);
                }

                return externalResult;
            }

            var responseStream = await response.Content.ReadAsStreamAsync(cancellationToken);

            var result = await JsonSerializer.DeserializeAsync<ApiResponse<TResponse>>(responseStream, _jsonSerializerOptions, cancellationToken);

            if (result is not null)
            {
                if (isSuccessful)
                {
                    return result;
                }

                if (result.Success)
                {
                    result.AddMessage(new ResponseMessage()
                    {
                        Code = UnexpectedSuccessErrorCode,
                        Message = "The response was expected to be an error, but indicates success.",
                        Severity = MessageSeverity.Error
                    });
                }

                return result;
            }

            result = new ApiResponse<TResponse>();

            result.AddMessage(new ResponseMessage()
            {
                Code = DeserializationFailedErrorCode,
                Message = "Unable to deserialize the response",
                Severity = MessageSeverity.Error
            });

            return result;
        }
        catch (Exception ex)
        {
            var result = new ApiResponse<TResponse>();

            result.AddMessage(new ResponseMessage()
            {
                Code = ex.ToErrorCode(),
                Message = ex.Message,
                Exception = _isProductionLike ? ex.Message : ex.ToString(),
                Severity = MessageSeverity.Error
            });

            return result;
        }
    }

    private async ValueTask<ApiResponse<string>> TryReadApiResponseContent(
        HttpResponseMessage response,
        bool external,
        bool isSuccessful,
        CancellationToken cancellationToken)
    {
        try
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken);

            if (external)
            {
                var externalResult = new ApiResponse<string> { Value = body };

                if (!isSuccessful)
                {
                    externalResult.AddMessage(CreateExternalServiceError(response, body));
                }

                return externalResult;
            }

            if (string.IsNullOrWhiteSpace(body))
            {
                return CreateContentReadError("Empty response body");
            }

            if (!isSuccessful)
            {
                return CreateContentReadErrorFromBody(body, "Unable to read the response");
            }

            if (!IsApiResponseBodySuccessful(body))
            {
                return CreateContentReadErrorFromBody(body, "Unable to read the response");
            }

            return new ApiResponse<string> { Value = body };
        }
        catch (Exception ex)
        {
            var result = new ApiResponse<string>();

            result.AddMessage(new ResponseMessage()
            {
                Code = ex.ToErrorCode(),
                Message = ex.Message,
                Exception = _isProductionLike ? ex.Message : ex.ToString(),
                Severity = MessageSeverity.Error
            });

            return result;
        }
    }

    private ResponseMessage CreateExternalServiceError(HttpResponseMessage response, string? body)
    {
        var status = (int)response.StatusCode;

        return new ResponseMessage()
        {
            Code = ExternalServiceErrorCode,
            Message = $"The external service returned HTTP {status}.",
            Exception = _isProductionLike ? null : FormatExternalServiceErrorDetail(response, body),
            Severity = MessageSeverity.Error
        };
    }

    private TResponse? TryDeserializeExternalErrorValue<TResponse>(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return default;
        }

        try
        {
            return JsonSerializer.Deserialize<TResponse>(body, _jsonSerializerOptions);
        }
        catch (Exception)
        {
            return default;
        }
    }

    private static string FormatExternalServiceErrorDetail(HttpResponseMessage response, string? body)
    {
        var detail = $"HTTP {(int)response.StatusCode} {response.ReasonPhrase}";

        if (string.IsNullOrWhiteSpace(body))
        {
            return detail;
        }

        return $"{detail}: {TruncateForFailureLog(body, FailureLogJsonMaxChars)}";
    }

    private static string ReadExternalServiceErrorBodyForLog(HttpResponseMessage? response, ApiResponse result)
    {
        if (response is null || !result.Messages.Any(static m => m.Code == ExternalServiceErrorCode))
        {
            return "-";
        }

        try
        {
            using var stream = response.Content.ReadAsStream();
            using var reader = new StreamReader(stream, Encoding.UTF8);

            var body = reader.ReadToEnd();

            return string.IsNullOrWhiteSpace(body) ? "-" : TruncateForFailureLog(body, FailureLogJsonMaxChars);
        }
        catch (Exception)
        {
            return "-";
        }
    }

    private static ApiResponse<string> CreateContentReadError(string message)
    {
        var result = new ApiResponse<string>();

        result.AddMessage(new ResponseMessage()
        {
            Code = DeserializationFailedErrorCode,
            Message = message,
            Severity = MessageSeverity.Error
        });

        return result;
    }

    private ApiResponse<string> CreateContentReadErrorFromBody(string body, string fallbackMessage)
    {
        var result = new ApiResponse<string>();

        TryAddMessagesFromJsonBody(result, body);

        if (result.Messages.Count == 0)
        {
            result.AddMessage(new ResponseMessage()
            {
                Code = DeserializationFailedErrorCode,
                Message = fallbackMessage,
                Severity = MessageSeverity.Error
            });
        }

        return result;
    }

    private static bool IsApiResponseBodySuccessful(string body)
    {
        using var doc = JsonDocument.Parse(body);

        if (doc.RootElement.TryGetProperty("success", out var successEl)
            && successEl.ValueKind == JsonValueKind.False)
        {
            return false;
        }

        return true;
    }

    private void TryAddMessagesFromJsonBody(ApiResponse target, string body)
    {
        try
        {
            var parsed = JsonSerializer.Deserialize<ApiResponse>(body, _jsonSerializerOptions);

            if (parsed is not null && parsed.Messages.Count > 0)
            {
                target.AddMessage(parsed);
            }
        }
        catch (JsonException)
        {
        }
    }

    private async ValueTask<PaginatedApiResponse<TResponse>> TryDeserializePaginatedApiResponse<TResponse>(HttpResponseMessage response, bool isSuccessful = false, bool external = false, CancellationToken cancellationToken = default)
    {
        try
        {
            if (external)
            {
                var body = await response.Content.ReadAsStringAsync(cancellationToken);

                if (!isSuccessful)
                {
                    var externalError = new PaginatedApiResponse<TResponse>();

                    externalError.AddMessage(CreateExternalServiceError(response, body));

                    return externalError;
                }

                if (string.IsNullOrWhiteSpace(body))
                {
                    return new PaginatedApiResponse<TResponse>();
                }

                var externalValue = JsonSerializer.Deserialize<PaginatedApiResponse<TResponse>>(body, _jsonSerializerOptions);

                if (externalValue is not null)
                {
                    return externalValue;
                }

                var externalDeserializationError = new PaginatedApiResponse<TResponse>();

                externalDeserializationError.AddMessage(new ResponseMessage()
                {
                    Code = DeserializationFailedErrorCode,
                    Message = "Unable to deserialize the response",
                    Severity = MessageSeverity.Error
                });

                return externalDeserializationError;
            }

            var responseStream = await response.Content.ReadAsStreamAsync(cancellationToken);

            var result = await JsonSerializer.DeserializeAsync<PaginatedApiResponse<TResponse>>(responseStream, _jsonSerializerOptions, cancellationToken);

            if (result is not null)
            {
                if (isSuccessful)
                {
                    return result;
                }

                if (result.Success)
                {
                    result.AddMessage(new ResponseMessage()
                    {
                        Code = UnexpectedSuccessErrorCode,
                        Message = "The response was expected to be an error, but indicates success.",
                        Severity = MessageSeverity.Error
                    });
                }

                return result;
            }

            result = new PaginatedApiResponse<TResponse>();

            result.AddMessage(new ResponseMessage()
            {
                Code = DeserializationFailedErrorCode,
                Message = "Unable to deserialize the response",
                Severity = MessageSeverity.Error
            });

            return result;
        }
        catch (Exception ex)
        {
            var result = new PaginatedApiResponse<TResponse>();

            result.AddMessage(new ResponseMessage()
            {
                Code = ex.ToErrorCode(),
                Message = ex.Message,
                Exception = _isProductionLike ? ex.Message : ex.ToString(),
                Severity = MessageSeverity.Error
            });

            return result;
        }
    }

    private void LogHttpClientException(string operation, Exception ex, string? url, HttpMethod? method, Guid? serviceId = null, string? requestSummary = null)
    {
        _logger.LogError(
            ex,
            "HttpClient {Operation} {Method} {Url} ServiceId={ServiceId} Request={Request}",
            operation,
            method?.Method ?? "-",
            TruncateUrlForLog(url),
            serviceId,
            requestSummary ?? "-");
    }

    private static string TruncateUrlForLog(string? url)
    {
        if (string.IsNullOrEmpty(url))
        {
            return "-";
        }

        if (url.Length <= SuccessLogUrlMaxChars)
        {
            return url;
        }

        return string.Concat(url.AsSpan(0, SuccessLogUrlMaxChars), "...");
    }

    private void LogHttpClientSuccessIfEnabled(
        string operation,
        HttpMethod? method,
        string? url,
        TimeSpan? elapsed,
        HttpResponseMessage? httpResponse,
        ApiResponse result,
        Guid? serviceId = null)
    {
        if (!elapsed.HasValue || httpResponse is null || !httpResponse.IsSuccessStatusCode || !result.Success || !_logger.IsEnabled(LogLevel.Debug))
        {
            return;
        }

        _logger.LogDebug(
            "HttpClient {Operation} {Method} {Url} completed in {ElapsedMs}ms ServiceId={ServiceId}",
            operation,
            method?.Method ?? "-",
            TruncateUrlForLog(url),
            (int)elapsed.Value.TotalMilliseconds,
            serviceId);
    }

    private void LogHttpClientFailureIfNeeded(
        string operation,
        HttpMethod? method,
        string? url,
        HttpResponseMessage? httpResponse,
        ApiResponse result,
        Guid? serviceId = null,
        string? requestSummary = null)
    {
        var httpFail = httpResponse is not null && !httpResponse.IsSuccessStatusCode;
        var apiFail = !result.Success;

        if (!httpFail && !apiFail)
        {
            return;
        }

        _logger.LogError(
            "HttpClient {Operation} {Method} {Url} HTTP={HttpStatus} ServiceId={ServiceId} ApiSuccess={ApiSuccess} Details={Details} Request={Request} ResponseBody={ResponseBody}",
            operation,
            method?.Method ?? "-",
            TruncateUrlForLog(url),
            httpResponse is not null ? (int)httpResponse.StatusCode : 0,
            serviceId,
            result.Success,
            ApiResponseLogSummary.Format(result),
            requestSummary ?? "-",
            ReadExternalServiceErrorBodyForLog(httpResponse, result));
    }

    private string FormatOutboundRequestForLog(
        HttpMethod? method,
        string? effectiveUrl,
        Dictionary<string, dynamic>? parameters,
        Guid? callServiceId = null,
        Guid? catalogServiceIdForGetService = null)
    {
        // L-2: rent from the existing pool instead of allocating a new StringBuilder each call.
        var sb = StringBuilderPool.Get();

        try
        {
            if (callServiceId.HasValue)
            {
                sb.Append("callServiceId=");
                sb.Append(callServiceId.Value);
                sb.Append(' ');
            }

            if (catalogServiceIdForGetService.HasValue)
            {
                sb.Append("catalogServiceId=");
                sb.Append(catalogServiceIdForGetService.Value);
                sb.Append(' ');
            }

            if (method is not null)
            {
                sb.Append(method.Method);
                sb.Append(' ');
            }

            if (!string.IsNullOrEmpty(effectiveUrl))
            {
                sb.Append(TruncateForFailureLog(effectiveUrl, FailureLogUrlMaxChars));
            }

            if (parameters is { Count: > 0 })
            {
                if (sb.Length > 0)
                {
                    sb.Append(' ');
                }

                try
                {
                    var json = JsonSerializer.Serialize(parameters, _jsonSerializerOptions);
                    sb.Append("body=");
                    sb.Append(TruncateForFailureLog(json, FailureLogJsonMaxChars));
                }
                catch
                {
                    sb.Append("body=<unserializable>");
                }
            }

            var s = sb.Length == 0 ? "-" : sb.ToString();

            return TruncateForFailureLog(s, FailureLogRequestMaxChars);
        }
        finally
        {
            StringBuilderPool.Return(sb);
        }
    }

    private static string TruncateForFailureLog(string s, int maxChars)
    {
        if (string.IsNullOrEmpty(s) || s.Length <= maxChars)
        {
            return s;
        }

        return string.Concat(s.AsSpan(0, maxChars), "...");
    }

    private struct Void;
}