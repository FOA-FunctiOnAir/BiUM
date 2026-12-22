using BiUM.Contract.Models;
using BiUM.Core.Authorization;
using BiUM.Core.Locking;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Bolt.Services;

public sealed class BoltBulkPushJobRunner : IDisposable
{
    public const string StatusRunning = "Running";
    public const string StatusCompleted = "Completed";
    public const string StatusCompletedWithErrors = "CompletedWithErrors";
    public const string StatusFailed = "Failed";
    public const string LockName = "bolt-bulk-push";

    private const int MaxErrors = 100;

    private static readonly TimeSpan ProgressSaveInterval = TimeSpan.FromSeconds(1);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IHostApplicationLifetime _applicationLifetime;
    private readonly IDistributedLock? _distributedLock;
    private readonly BoltBulkPushJobStore _jobStore;
    private readonly ILogger<BoltBulkPushJobRunner> _logger;
    private readonly SemaphoreSlim _startGate = new(1, 1);

    public BoltBulkPushJobRunner(
        IServiceScopeFactory scopeFactory,
        IHostApplicationLifetime applicationLifetime,
        BoltBulkPushJobStore jobStore,
        ILogger<BoltBulkPushJobRunner> logger,
        IDistributedLock? distributedLock = null)
    {
        _scopeFactory = scopeFactory;
        _applicationLifetime = applicationLifetime;
        _jobStore = jobStore;
        _logger = logger;
        _distributedLock = distributedLock;
    }

    public async Task<BoltBulkPushJobDto?> StartAsync(CorrelationContext correlationContext, CancellationToken cancellationToken)
    {
        await _startGate.WaitAsync(cancellationToken);

        try
        {
            IDistributedLockHandle? lockHandle = null;

            if (_distributedLock is not null)
            {
                lockHandle = await _distributedLock.TryAcquireAsync(LockName, cancellationToken);

                if (lockHandle is null)
                {
                    var current = await _jobStore.GetCurrentAsync();

                    return current is { Status: StatusRunning } ? current : null;
                }
            }

            var job = new JobState
            {
                Id = Guid.CreateVersion7(),
                StartedAt = DateTime.UtcNow,
                Status = StatusRunning
            };

            var started = job.ToDto();

            await _jobStore.SaveAsync(started, current: true);

            _ = Task.Run(() => RunAsync(job, correlationContext, lockHandle));

            return started;
        }
        finally
        {
            _startGate.Release();
        }
    }

    public void Dispose()
    {
        _startGate.Dispose();
    }

    public Task<BoltBulkPushJobDto?> GetAsync(Guid jobId)
    {
        return _jobStore.GetAsync(jobId);
    }

    private async Task RunAsync(JobState job, CorrelationContext correlationContext, IDistributedLockHandle? lockHandle)
    {
        await using var ownedLockHandle = lockHandle;

        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(
            _applicationLifetime.ApplicationStopping,
            lockHandle?.LockLost ?? CancellationToken.None);

        var cancellationToken = cancellation.Token;
        var lastSaved = Stopwatch.GetTimestamp();

        try
        {
            var plan = new List<(string Name, int BatchSize, IReadOnlyList<Guid> Ids)>();

            using (var scope = _scopeFactory.CreateScope())
            {
                SetCorrelationContext(scope.ServiceProvider, correlationContext);

                var sources = scope.ServiceProvider.GetServices<IBoltPushSource>().OrderBy(s => s.Order).ThenBy(s => s.Name).ToList();

                foreach (var source in sources)
                {
                    var ids = await source.GetIdsAsync(cancellationToken);

                    plan.Add((source.Name, Math.Max(1, source.BatchSize), ids));
                }
            }

            job.Total = plan.Sum(p => p.Ids.Count);

            await _jobStore.SaveAsync(job.ToDto(), current: false);

            foreach (var (name, batchSize, ids) in plan)
            {
                job.CurrentSource = name;

                foreach (var chunk in ids.Chunk(batchSize))
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    if (chunk.Length == 1 || !await PushChunkAsync(job, name, chunk, correlationContext, cancellationToken))
                    {
                        foreach (var id in chunk)
                        {
                            cancellationToken.ThrowIfCancellationRequested();

                            using var scope = _scopeFactory.CreateScope();

                            SetCorrelationContext(scope.ServiceProvider, correlationContext.WithCorrelationId(Guid.CreateVersion7()));

                            var source = scope.ServiceProvider.GetServices<IBoltPushSource>().First(s => s.Name == name);

                            await PushOneAsync(job, source, id, cancellationToken);
                        }
                    }

                    if (Stopwatch.GetElapsedTime(lastSaved) >= ProgressSaveInterval)
                    {
                        await _jobStore.SaveAsync(job.ToDto(), current: false);

                        lastSaved = Stopwatch.GetTimestamp();
                    }
                }
            }

            job.CurrentSource = null;
            job.Status = job.Failed == 0 ? StatusCompleted : StatusCompletedWithErrors;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Bolt bulk push job {JobId} failed.", job.Id);

            job.AddError($"{job.CurrentSource}: {ex.Message}");
            job.Status = StatusFailed;
        }
        finally
        {
            job.FinishedAt = DateTime.UtcNow;

            await _jobStore.SaveAsync(job.ToDto(), current: false);
        }
    }

    private async Task<bool> PushChunkAsync(JobState job, string name, Guid[] ids, CorrelationContext correlationContext, CancellationToken cancellationToken)
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();

            SetCorrelationContext(scope.ServiceProvider, correlationContext.WithCorrelationId(Guid.CreateVersion7()));

            var source = scope.ServiceProvider.GetServices<IBoltPushSource>().First(s => s.Name == name);
            var response = await source.PushBatchAsync(ids, cancellationToken);

            if (!response.Success)
            {
                return false;
            }

            job.Processed += ids.Length;

            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Bolt bulk push batch failed for {Source} ({Count} ids), retrying one by one.", name, ids.Length);

            return false;
        }
    }

    private async Task PushOneAsync(JobState job, IBoltPushSource source, Guid id, CancellationToken cancellationToken)
    {
        try
        {
            var response = await source.PushAsync(id, cancellationToken);

            if (!response.Success)
            {
                job.Failed++;
                job.AddError($"{source.Name} {id}: {string.Join(", ", response.Messages.Select(m => m.Message))}");
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Bolt bulk push failed for {Source} {Id}.", source.Name, id);

            job.Failed++;
            job.AddError($"{source.Name} {id}: {ex.Message}");
        }
        finally
        {
            job.Processed++;
        }
    }

    private static void SetCorrelationContext(IServiceProvider serviceProvider, CorrelationContext correlationContext)
    {
        var accessor = serviceProvider.GetService<ICorrelationContextAccessor>();

        if (accessor is not null)
        {
            accessor.CorrelationContext = correlationContext;
        }
    }

    private sealed class JobState
    {
        private readonly ConcurrentQueue<string> _errors = new();

        public Guid Id { get; init; }

        public DateTime StartedAt { get; init; }

        public volatile string Status = StatusRunning;

        public DateTime? FinishedAt { get; set; }

        public volatile string? CurrentSource;

        public int Total { get; set; }

        public int Processed { get; set; }

        public int Failed { get; set; }

        public void AddError(string error)
        {
            if (_errors.Count < MaxErrors)
            {
                _errors.Enqueue(error);
            }
        }

        public BoltBulkPushJobDto ToDto()
        {
            return new BoltBulkPushJobDto
            {
                Id = Id,
                Status = Status,
                StartedAt = StartedAt,
                FinishedAt = FinishedAt,
                CurrentSource = CurrentSource,
                Total = Total,
                Processed = Processed,
                Failed = Failed,
                Errors = _errors.ToArray()
            };
        }
    }
}