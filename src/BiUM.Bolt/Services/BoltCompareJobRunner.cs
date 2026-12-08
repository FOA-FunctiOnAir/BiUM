using BiUM.Contract.Models;
using BiUM.Core.Authorization;
using BiUM.Core.Locking;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Bolt.Services;

public sealed class BoltCompareJobRunner : IDisposable
{
    public const string LockName = "bolt-compare";

    private static readonly TimeSpan ProgressSaveInterval = TimeSpan.FromSeconds(1);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IHostApplicationLifetime _applicationLifetime;
    private readonly BoltStatusStore _statusStore;
    private readonly ILogger<BoltCompareJobRunner> _logger;
    private readonly IDistributedLock? _distributedLock;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public BoltCompareJobRunner(
        IServiceScopeFactory scopeFactory,
        IHostApplicationLifetime applicationLifetime,
        BoltStatusStore statusStore,
        ILogger<BoltCompareJobRunner> logger,
        IDistributedLock? distributedLock = null)
    {
        _scopeFactory = scopeFactory;
        _applicationLifetime = applicationLifetime;
        _statusStore = statusStore;
        _logger = logger;
        _distributedLock = distributedLock;
    }

    public async Task<BoltCompareJobDto?> StartAsync(CorrelationContext correlationContext, CancellationToken cancellationToken)
    {
        if (!await _gate.WaitAsync(0, cancellationToken))
        {
            return null;
        }

        IDistributedLockHandle? lockHandle = null;

        try
        {
            if (_distributedLock is not null)
            {
                lockHandle = await _distributedLock.TryAcquireAsync(LockName, cancellationToken);

                if (lockHandle is null)
                {
                    _gate.Release();

                    return null;
                }
            }

            var job = new BoltCompareJobDto
            {
                Id = Guid.CreateVersion7(),
                Status = BoltJobStatuses.Running,
                StartedAt = DateTime.UtcNow
            };

            await _statusStore.SaveCompareAsync(job);

            _ = Task.Run(() => RunAsync(job, correlationContext, lockHandle));

            return job;
        }
        catch
        {
            if (lockHandle is not null)
            {
                await lockHandle.DisposeAsync();
            }

            _gate.Release();

            throw;
        }
    }

    public void Dispose()
    {
        _gate.Dispose();
    }

    private async Task RunAsync(BoltCompareJobDto job, CorrelationContext correlationContext, IDistributedLockHandle? lockHandle)
    {
        await using var ownedLockHandle = lockHandle;

        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(
            _applicationLifetime.ApplicationStopping,
            lockHandle?.LockLost ?? CancellationToken.None);

        var cancellationToken = cancellation.Token;
        var lastSaved = Stopwatch.GetTimestamp();
        var items = new List<BoltCompareItemDto>();

        try
        {
            var plan = new List<(string Name, IReadOnlyList<Guid> Ids)>();

            using (var scope = _scopeFactory.CreateScope())
            {
                SetCorrelationContext(scope.ServiceProvider, correlationContext);

                foreach (var source in scope.ServiceProvider.GetServices<IBoltPushSource>().OrderBy(s => s.Order).ThenBy(s => s.Name))
                {
                    plan.Add((source.Name, await source.GetIdsAsync(cancellationToken)));
                }
            }

            job.Total = plan.Sum(p => p.Ids.Count);

            await _statusStore.SaveCompareAsync(job);

            foreach (var (name, ids) in plan)
            {
                job.CurrentSource = name;

                string? rootTable = null;

                foreach (var id in ids)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    using (var scope = _scopeFactory.CreateScope())
                    {
                        SetCorrelationContext(scope.ServiceProvider, correlationContext.WithCorrelationId(Guid.CreateVersion7()));

                        var source = scope.ServiceProvider.GetServices<IBoltPushSource>().First(s => s.Name == name);
                        var (item, table) = await BoltCompareEngine.CompareAsync(source, id, cancellationToken);

                        rootTable ??= table;

                        if (item is not null)
                        {
                            items.Add(item);
                        }
                    }

                    job.Processed++;
                    UpdateCounts(job, items);

                    if (Stopwatch.GetElapsedTime(lastSaved) >= ProgressSaveInterval)
                    {
                        await _statusStore.SaveCompareAsync(job);

                        lastSaved = Stopwatch.GetTimestamp();
                    }
                }

                if (rootTable is not null)
                {
                    using var scope = _scopeFactory.CreateScope();

                    SetCorrelationContext(scope.ServiceProvider, correlationContext);

                    var source = scope.ServiceProvider.GetServices<IBoltPushSource>().First(s => s.Name == name);

                    items.AddRange(await BoltCompareEngine.FindBoltOnlyAsync(scope.ServiceProvider, source, rootTable, cancellationToken));
                    UpdateCounts(job, items);
                }
            }

            job.CurrentSource = null;
            job.Status = job.ErrorCount == 0 ? BoltJobStatuses.Completed : BoltJobStatuses.CompletedWithErrors;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Bolt compare job {JobId} failed.", job.Id);

            job.Error = $"{job.CurrentSource}: {ex.Message}";
            job.Status = BoltJobStatuses.Failed;
        }
        finally
        {
            job.FinishedAt = DateTime.UtcNow;

            await _statusStore.SaveCompareItemsAsync(items);
            await _statusStore.SaveCompareAsync(job);

            _gate.Release();
        }
    }

    private static void UpdateCounts(BoltCompareJobDto job, List<BoltCompareItemDto> items)
    {
        job.DifferenceCount = items.Count(i => i.Kind != BoltCompareKinds.Error);
        job.ErrorCount = items.Count(i => i.Kind == BoltCompareKinds.Error);
    }

    private static void SetCorrelationContext(IServiceProvider serviceProvider, CorrelationContext correlationContext)
    {
        var accessor = serviceProvider.GetService<ICorrelationContextAccessor>();

        if (accessor is not null)
        {
            accessor.CorrelationContext = correlationContext;
        }
    }
}