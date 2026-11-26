using BiUM.Contract.Models;
using BiUM.Core.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Bolt.Services;

public sealed class BoltBulkPushJobRunner
{
    public const string StatusRunning = "Running";
    public const string StatusCompleted = "Completed";
    public const string StatusCompletedWithErrors = "CompletedWithErrors";
    public const string StatusFailed = "Failed";

    private const int MaxErrors = 100;

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IHostApplicationLifetime _applicationLifetime;
    private readonly ILogger<BoltBulkPushJobRunner> _logger;
    private readonly ConcurrentDictionary<Guid, JobState> _jobs = new();
    private readonly Lock _startLock = new();

    private JobState? _runningJob;

    public BoltBulkPushJobRunner(
        IServiceScopeFactory scopeFactory,
        IHostApplicationLifetime applicationLifetime,
        ILogger<BoltBulkPushJobRunner> logger)
    {
        _scopeFactory = scopeFactory;
        _applicationLifetime = applicationLifetime;
        _logger = logger;
    }

    public BoltBulkPushJobDto Start(CorrelationContext correlationContext)
    {
        lock (_startLock)
        {
            if (_runningJob is not null && _runningJob.Status == StatusRunning)
            {
                return _runningJob.ToDto();
            }

            var job = new JobState
            {
                Id = Guid.CreateVersion7(),
                StartedAt = DateTime.UtcNow,
                Status = StatusRunning
            };

            _jobs[job.Id] = job;
            _runningJob = job;

            _ = Task.Run(() => RunAsync(job, correlationContext, _applicationLifetime.ApplicationStopping));

            return job.ToDto();
        }
    }

    public BoltBulkPushJobDto? Get(Guid jobId)
    {
        return _jobs.TryGetValue(jobId, out var job) ? job.ToDto() : null;
    }

    private async Task RunAsync(JobState job, CorrelationContext correlationContext, CancellationToken cancellationToken)
    {
        try
        {
            var plan = new List<(string Name, IReadOnlyList<Guid> Ids)>();

            using (var scope = _scopeFactory.CreateScope())
            {
                SetCorrelationContext(scope.ServiceProvider, correlationContext);

                var sources = scope.ServiceProvider.GetServices<IBoltPushSource>().OrderBy(s => s.Order).ThenBy(s => s.Name).ToList();

                foreach (var source in sources)
                {
                    var ids = await source.GetIdsAsync(cancellationToken);

                    plan.Add((source.Name, ids));
                }
            }

            job.Total = plan.Sum(p => p.Ids.Count);

            foreach (var (name, ids) in plan)
            {
                job.CurrentSource = name;

                foreach (var id in ids)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    using var scope = _scopeFactory.CreateScope();

                    SetCorrelationContext(scope.ServiceProvider, correlationContext.WithCorrelationId(Guid.CreateVersion7()));

                    var source = scope.ServiceProvider.GetServices<IBoltPushSource>().First(s => s.Name == name);

                    await PushOneAsync(job, source, id, cancellationToken);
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