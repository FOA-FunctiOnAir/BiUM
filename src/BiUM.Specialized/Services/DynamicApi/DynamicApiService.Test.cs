using BiUM.Contract.Models.Api;
using BiUM.Core.Constants;
using BiUM.Infrastructure.Common.Models;
using BiUM.Specialized.Common.API;
using BiUM.Specialized.Common.DynamicApi;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Specialized.Services.DynamicApi;

public partial class DynamicApiService
{
    internal const int TestTimeoutSeconds = 60;
    internal const int MaxTestResultLength = 1024 * 1024;
    internal const string TestBusyCode = "dynamic_api_test_busy";

    private static readonly SemaphoreSlim _testGate = new(2, 2);
    private static readonly TimeSpan _testGateWait = TimeSpan.FromSeconds(10);
    private static readonly JsonSerializerOptions _testResultJsonOptions = new(JsonSerializerDefaults.Web);

    public virtual async Task<ApiResponse<DynamicApiValidationResultDto>> ValidateDomainDynamicApiAsync(
        ValidateDomainDynamicApiCommand command,
        CancellationToken cancellationToken)
    {
        var response = new ApiResponse<DynamicApiValidationResultDto>();
        var prepared = await PrepareTestCompileAsync(command, response, cancellationToken);

        if (prepared is null)
        {
            return response;
        }

        if (!await _testGate.WaitAsync(_testGateWait, cancellationToken))
        {
            await AddMessage(response, TestBusyCode, cancellationToken);

            return response;
        }

        try
        {
            var compile = await CompileForTestAsync(prepared, cancellationToken);

            response.Value = new DynamicApiValidationResultDto
            {
                Success = compile.Result.Success,
                Diagnostics = compile.Result.Diagnostics
            };
        }
        finally
        {
            _ = _testGate.Release();
        }

        return response;
    }

    public virtual async Task<ApiResponse<DynamicApiTestResultDto>> TestDomainDynamicApiAsync(
        TestDomainDynamicApiCommand command,
        CancellationToken cancellationToken)
    {
        var response = new ApiResponse<DynamicApiTestResultDto>();
        var prepared = await PrepareTestCompileAsync(command, response, cancellationToken);

        if (prepared is null)
        {
            return response;
        }

        if (!await _testGate.WaitAsync(_testGateWait, cancellationToken))
        {
            await AddMessage(response, TestBusyCode, cancellationToken);

            return response;
        }

        try
        {
            var compile = await CompileForTestAsync(prepared, cancellationToken);

            if (!compile.Result.Success)
            {
                response.Value = new DynamicApiTestResultDto
                {
                    Success = false,
                    Diagnostics = compile.Result.Diagnostics
                };

                return response;
            }

            response.Value = await RunTestAsync(prepared, command, compile.Result, cancellationToken);
        }
        finally
        {
            _ = _testGate.Release();
        }

        return response;
    }

    private sealed record DynamicApiTestTarget(Guid DynamicApiId, string Code, Guid HttpType, string SourceCode, DomainDynamicApi Definition);

    private async Task<DynamicApiTestTarget?> PrepareTestCompileAsync(
        ValidateDomainDynamicApiCommand command,
        ApiResponse response,
        CancellationToken cancellationToken)
    {
        if (command.ApplicationId == Guid.Empty || command.MicroserviceId == Guid.Empty)
        {
            await AddMessage(response, "dynamic_api_application_or_microservice_is_required", cancellationToken);

            return null;
        }

        if (string.IsNullOrWhiteSpace(command.SourceCode))
        {
            await AddMessage(response, "dynamic_api_code_and_source_required", cancellationToken);

            return null;
        }

        var existing = command.Id is { } id && id != Guid.Empty
            ? await DbContext.DomainDynamicApis.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
            : null;

        if (existing is null ? !CanCreateDefinition() : !CanMutateDefinition(existing))
        {
            await AddMessage(response, "dynamic_api_definition_access_denied", cancellationToken);

            return null;
        }

        var dynamicApiId = existing?.Id ?? command.Id ?? Guid.Empty;
        var code = string.IsNullOrWhiteSpace(command.Code) ? existing?.Code ?? "test" : command.Code.Trim();
        var definition = new DomainDynamicApi
        {
            Id = dynamicApiId,
            TenantId = existing?.TenantId ?? CorrelationContext.TenantId ?? Guid.Empty,
            ApplicationId = command.ApplicationId,
            MicroserviceId = command.MicroserviceId,
            Code = code,
            Name = code,
            SourceCode = command.SourceCode
        };

        return new DynamicApiTestTarget(dynamicApiId, code, command.HttpType, command.SourceCode, definition);
    }

    private async Task<DynamicApiCompileOutcome> CompileForTestAsync(DynamicApiTestTarget target, CancellationToken cancellationToken)
    {
        var preValidation = DynamicApiSourcePreValidator.Validate(target.SourceCode);

        if (preValidation.Count > 0)
        {
            return Failed(preValidation);
        }

        var messages = new ApiResponse();

        if (!await ValidateAndSyncTableReferencesAsync(
                target.Definition,
                target.Definition.ApplicationId,
                target.Definition.MicroserviceId,
                target.SourceCode,
                requirePhysicalTable: true,
                messages,
                cancellationToken,
                syncTables: false))
        {
            return Failed(ToDiagnostics(messages));
        }

        var compile = await CompileSourceAsync(target.Code, target.DynamicApiId == Guid.Empty ? Guid.NewGuid() : target.DynamicApiId, target.SourceCode, messages, cancellationToken);

        return compile ?? Failed(ToDiagnostics(messages));

        static DynamicApiCompileOutcome Failed(IReadOnlyList<DynamicApiDiagnostic> diagnostics) =>
            new(
                new DynamicApiCompileResult
                {
                    Success = false,
                    Diagnostics = diagnostics,
                    Error = string.Join(Environment.NewLine, diagnostics.Select(d => d.ToString()))
                },
                false);
    }

    private static List<DynamicApiDiagnostic> ToDiagnostics(ApiResponse messages) =>
        messages.Messages
            .Select(m => new DynamicApiDiagnostic
            {
                Severity = DynamicApiDiagnostic.ErrorSeverity,
                Code = string.IsNullOrWhiteSpace(m.Code) ? "dynamic_api_validation" : m.Code,
                Message = m.Message
            })
            .ToList();

    private async Task<DynamicApiTestResultDto> RunTestAsync(
        DynamicApiTestTarget target,
        TestDomainDynamicApiCommand command,
        DynamicApiCompileResult compileResult,
        CancellationToken cancellationToken)
    {
        var http = new DynamicApiTestHttp(command.HttpMocks.ToList());
        var events = new DynamicApiTestEvents();
        using var memoryCache = new MemoryCache(new MemoryCacheOptions());
        using var isolated = DynamicApiRuntimeCache.LoadIsolated(compileResult.AssemblyBytes!, compileResult.EntryPointTypeName!);
        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(TimeSpan.FromSeconds(TestTimeoutSeconds));

        var isGet = target.HttpType == Ids.Parameter.HttpType.Values.Get;
        var context = new DynamicApiExecutionContext(
            DbContext,
            command.Parameters ?? new Dictionary<string, object?>(),
            isGet ? command.PageStart : null,
            isGet ? command.PageSize : null,
            CorrelationContext,
            target.DynamicApiId,
            http,
            new DynamicApiTestCache(target.DynamicApiId, memoryCache),
            new DynamicApiMemoryCache(target.DynamicApiId, null, memoryCache),
            events,
            _dbType,
            isGet,
            TestTimeoutSeconds);

        var database = DbContext.Database;
        var isRelational = database.IsRelational();
        var previousCommandTimeout = isRelational ? database.GetCommandTimeout() : null;
        var stopwatch = Stopwatch.StartNew();
        object? result = null;
        string? error = null;

        if (isRelational)
        {
            database.SetCommandTimeout(TestTimeoutSeconds);
        }

        try
        {
            result = await InvokeHandlerAsync(isolated.Handler, context, target.HttpType, timeoutSource.Token);
        }
        catch (OperationCanceledException) when (timeoutSource.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            error = "dynamic_api_timeout";
        }
        catch (Exception ex)
        {
            error = DescribeException(ex);
        }
        finally
        {
            stopwatch.Stop();

            if (isRelational)
            {
                database.SetCommandTimeout(previousCommandTimeout);
            }

            await DiscardTestChangesAsync();
        }

        var (serialized, truncated) = SerializeTestResult(result);

        return new DynamicApiTestResultDto
        {
            Success = error is null,
            Result = serialized,
            ResultTruncated = truncated,
            Error = error,
            ElapsedMs = stopwatch.ElapsedMilliseconds,
            HttpCalls = http.Calls,
            Events = events.Events
        };
    }

    private async Task DiscardTestChangesAsync()
    {
        if (DbContext is DbContext efContext)
        {
            efContext.ChangeTracker.Clear();
        }

        if (DbContext.Database.CurrentTransaction is { } transaction)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            await transaction.DisposeAsync();
        }

        var httpContext = _serviceProvider.GetService<IHttpContextAccessor>()?.HttpContext;

        if (httpContext is not null)
        {
            httpContext.Items[ApiResponseTransactionRollbackFilter.RollbackRequestedKey] = true;
        }
    }

    private static (object? Result, bool Truncated) SerializeTestResult(object? result)
    {
        if (result is null)
        {
            return (null, false);
        }

        var json = JsonSerializer.Serialize(result, result.GetType(), _testResultJsonOptions);

        if (json.Length > MaxTestResultLength)
        {
            return (json[..MaxTestResultLength], true);
        }

        return (JsonDocument.Parse(json).RootElement.Clone(), false);
    }

    private static string DescribeException(Exception exception)
    {
        var current = exception;

        while (current is TargetInvocationException or AggregateException && current.InnerException is not null)
        {
            current = current.InnerException;
        }

        return $"{current.GetType().Name}: {current.Message}";
    }
}