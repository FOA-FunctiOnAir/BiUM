using BiUM.Bolt.Database;
using BiUM.Contract.Models;
using BiUM.Contract.Models.Api;
using BiUM.Core.Authorization;
using BiUM.Core.Common.Configs;
using BiUM.Specialized.Common;
using BiUM.Specialized.Database;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Bolt.Services;

public interface IBoltCompareService
{
    Task<ApiResponse<BoltCompareJobDto>> StartAsync(CancellationToken cancellationToken);

    Task<ApiResponse> PushItemAsync(string? key, CancellationToken cancellationToken);

    Task<ApiResponse> DeleteItemAsync(string? key, CancellationToken cancellationToken);
}

public interface IBoltEqualizeService
{
    Task<ApiResponse<BoltEqualizeRunDto>> StartAsync(CancellationToken cancellationToken);

    Task<ApiResponse<BoltEqualizeStatusDto>> GetStatusAsync(CancellationToken cancellationToken);
}

public sealed class BoltCompareService : SpecializedBase, IBoltCompareService
{
    public const string AlreadyRunningMessageCode = "bolt_compare_already_running";
    public const string ItemNotFoundMessageCode = "bolt_compare_item_not_found";
    public const string ItemBoltOnlyMessageCode = "bolt_compare_item_bolt_only";
    public const string ItemNotBoltOnlyMessageCode = "bolt_compare_item_not_bolt_only";

    private readonly IServiceProvider _serviceProvider;
    private readonly BoltOptions _boltOptions;
    private readonly BoltStatusStore _statusStore;

    public BoltCompareService(IServiceProvider serviceProvider) : base(serviceProvider)
    {
        _serviceProvider = serviceProvider;
        _boltOptions = serviceProvider.GetRequiredService<IOptions<BoltOptions>>().Value;
        _statusStore = serviceProvider.GetRequiredService<BoltStatusStore>();
    }

    public async Task<ApiResponse<BoltCompareJobDto>> StartAsync(CancellationToken cancellationToken)
    {
        var response = new ApiResponse<BoltCompareJobDto>();

        if (!await CanWriteAsync(response, cancellationToken))
        {
            return response;
        }

        var job = await _serviceProvider.GetRequiredService<BoltCompareJobRunner>().StartAsync(CorrelationContext, cancellationToken);

        if (job is null)
        {
            await AddMessage(response, AlreadyRunningMessageCode, cancellationToken);

            return response;
        }

        response.Value = job;

        return response;
    }

    public async Task<ApiResponse> PushItemAsync(string? key, CancellationToken cancellationToken)
    {
        var response = new ApiResponse();
        var item = await GetItemAsync(response, key, cancellationToken);

        if (item is null)
        {
            return response;
        }

        if (item.Kind == BoltCompareKinds.BoltOnly)
        {
            await AddMessage(response, ItemBoltOnlyMessageCode, cancellationToken);

            return response;
        }

        using (var scope = CreateScope())
        {
            var source = FindSource(scope.ServiceProvider, item.Source);

            if (source is null)
            {
                await AddMessage(response, ItemNotFoundMessageCode, cancellationToken);

                return response;
            }

            var pushResponse = await source.PushAsync(item.RootId, cancellationToken);

            if (!pushResponse.Success)
            {
                return pushResponse;
            }
        }

        BoltCompareItemDto? refreshed;

        using (var scope = CreateScope())
        {
            (refreshed, _) = await BoltCompareEngine.CompareAsync(FindSource(scope.ServiceProvider, item.Source)!, item.RootId, cancellationToken);
        }

        await ReplaceItemAsync(item.Key, refreshed);

        return response;
    }

    public async Task<ApiResponse> DeleteItemAsync(string? key, CancellationToken cancellationToken)
    {
        var response = new ApiResponse();
        var item = await GetItemAsync(response, key, cancellationToken);

        if (item is null)
        {
            return response;
        }

        if (item.Kind != BoltCompareKinds.BoltOnly || string.IsNullOrEmpty(item.RootTable))
        {
            await AddMessage(response, ItemNotBoltOnlyMessageCode, cancellationToken);

            return response;
        }

        using (var scope = CreateScope())
        {
            var boltContext = scope.ServiceProvider.GetRequiredService<IBaseBoltDbContext>();
            var ids = await BoltCompareEngine.CollectBoltSubtreeAsync(scope.ServiceProvider, item.RootTable, item.RootId, cancellationToken);

            if (await boltContext.Delete(1, item.RootTable, ids.ToList(), cancellationToken))
            {
                await boltContext.SaveChangesAsync(cancellationToken);
            }
        }

        await ReplaceItemAsync(item.Key, null);

        return response;
    }

    private async Task<BoltCompareItemDto?> GetItemAsync(ApiResponse response, string? key, CancellationToken cancellationToken)
    {
        if (!await CanWriteAsync(response, cancellationToken))
        {
            return null;
        }

        if (await _statusStore.GetCompareAsync() is { Status: BoltJobStatuses.Running })
        {
            await AddMessage(response, AlreadyRunningMessageCode, cancellationToken);

            return null;
        }

        var items = await _statusStore.GetCompareItemsAsync(_statusStore.ServiceKey);
        var item = items.FirstOrDefault(i => string.Equals(i.Key, key, StringComparison.Ordinal));

        if (item is null)
        {
            await AddMessage(response, ItemNotFoundMessageCode, cancellationToken);
        }

        return item;
    }

    private async Task ReplaceItemAsync(string key, BoltCompareItemDto? replacement)
    {
        var items = new List<BoltCompareItemDto>(await _statusStore.GetCompareItemsAsync(_statusStore.ServiceKey));
        var index = items.FindIndex(i => string.Equals(i.Key, key, StringComparison.Ordinal));

        if (index < 0)
        {
            return;
        }

        if (replacement is null)
        {
            items.RemoveAt(index);
        }
        else
        {
            items[index] = replacement;
        }

        await _statusStore.SaveCompareItemsAsync(items);

        if (await _statusStore.GetCompareAsync() is { } job)
        {
            job.DifferenceCount = items.Count(i => i.Kind != BoltCompareKinds.Error);
            job.ErrorCount = items.Count(i => i.Kind == BoltCompareKinds.Error);

            await _statusStore.SaveCompareAsync(job);
        }
    }

    private IServiceScope CreateScope()
    {
        var scope = _serviceProvider.GetRequiredService<IServiceScopeFactory>().CreateScope();

        if (scope.ServiceProvider.GetService<ICorrelationContextAccessor>() is { } accessor)
        {
            accessor.CorrelationContext = CorrelationContext.WithCorrelationId(Guid.CreateVersion7());
        }

        return scope;
    }

    private static IBoltPushSource? FindSource(IServiceProvider serviceProvider, string name)
    {
        return serviceProvider.GetServices<IBoltPushSource>().FirstOrDefault(s => s.Name == name);
    }

    private async Task<bool> CanWriteAsync(ApiResponse response, CancellationToken cancellationToken)
    {
        var deniedMessageCode = _boltOptions.GetWriteDeniedMessageCode(CorrelationContext.TenantId, CorrelationContext.ApplicationId);

        if (deniedMessageCode is null && _serviceProvider.GetService<IBaseBoltDbContext>() is not null)
        {
            return true;
        }

        await AddMessage(response, deniedMessageCode ?? BoltPermissions.WriteNotAllowedMessageCode, cancellationToken);

        return false;
    }
}

public sealed class BoltEqualizeService : SpecializedBase, IBoltEqualizeService
{
    public const string AlreadyRunningMessageCode = "bolt_equalize_already_running";

    private readonly IServiceProvider _serviceProvider;
    private readonly BoltOptions _boltOptions;

    public BoltEqualizeService(IServiceProvider serviceProvider) : base(serviceProvider)
    {
        _serviceProvider = serviceProvider;
        _boltOptions = serviceProvider.GetRequiredService<IOptions<BoltOptions>>().Value;
    }

    public async Task<ApiResponse<BoltEqualizeRunDto>> StartAsync(CancellationToken cancellationToken)
    {
        var response = new ApiResponse<BoltEqualizeRunDto>();

        if (!await CanReadAsync(response, cancellationToken))
        {
            return response;
        }

        var run = await _serviceProvider.GetRequiredService<BoltEqualizeRunner>().StartAsync(BoltEqualizeTriggers.Manual, cancellationToken);

        if (run is null)
        {
            await AddMessage(response, AlreadyRunningMessageCode, cancellationToken);

            return response;
        }

        response.Value = run;

        return response;
    }

    public async Task<ApiResponse<BoltEqualizeStatusDto>> GetStatusAsync(CancellationToken cancellationToken)
    {
        var response = new ApiResponse<BoltEqualizeStatusDto>();

        if (!await CanReadAsync(response, cancellationToken))
        {
            return response;
        }

        var pending = await _serviceProvider.GetRequiredService<IBoltDbContextInitialiser>().GetPendingAsync(cancellationToken);
        var lastRun = await _serviceProvider.GetRequiredService<BoltEqualizeRunner>().GetLastRunAsync();

        response.Value = new BoltEqualizeStatusDto
        {
            PendingGroups = pending.PendingGroups,
            PendingTransactions = pending.PendingTransactions,
            LastAppliedTransactionAt = pending.LastAppliedTransactionAt,
            LastError = pending.LastError,
            LastRun = lastRun
        };

        return response;
    }

    private async Task<bool> CanReadAsync(ApiResponse response, CancellationToken cancellationToken)
    {
        var deniedMessageCode = _boltOptions.GetReadDeniedMessageCode(CorrelationContext.TenantId, CorrelationContext.ApplicationId);

        if (deniedMessageCode is null && _serviceProvider.GetService<IBoltDbContextInitialiser>() is not null)
        {
            return true;
        }

        await AddMessage(response, deniedMessageCode ?? BoltPermissions.ReadNotAllowedMessageCode, cancellationToken);

        return false;
    }
}