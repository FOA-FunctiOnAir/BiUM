using BiUM.Bolt.Services;
using BiUM.Contract.Enums;
using BiUM.Contract.Models;
using BiUM.Contract.Models.Api;
using BiUM.Core.Authorization;
using BiUM.Core.Common.Configs;
using BiUM.Core.Constants;
using BiUM.Core.Locking;
using BiUM.Infrastructure.Services.Locking;
using BiUM.Tests.Helpers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using System.Collections.Concurrent;
using Xunit;

namespace BiUM.Tests.Bolt;

public sealed class BoltBulkPushJobRunnerTests
{
    [Fact]
    public async Task StartAsync_ShouldPushEverySourceInOrderAndComplete()
    {
        var log = new ConcurrentQueue<string>();
        var idsB = new[] { Guid.NewGuid(), Guid.NewGuid() };
        var idsA = new[] { Guid.NewGuid() };
        var idsC = new[] { Guid.NewGuid() };

        var (runner, store) = CreateRunner(services =>
        {
            services.AddScoped<IBoltPushSource>(_ => new FakePushSource("B", 1, idsB, log));
            services.AddScoped<IBoltPushSource>(_ => new FakePushSource("C", 0, idsC, log));
            services.AddScoped<IBoltPushSource>(_ => new FakePushSource("A", 1, idsA, log));
        });

        var started = await runner.StartAsync(NewContext(), CancellationToken.None);

        Assert.NotNull(started);
        Assert.Equal(BoltBulkPushJobRunner.StatusRunning, started!.Status);

        var finished = await WaitForFinishAsync(store, started.Id);

        Assert.Equal(BoltBulkPushJobRunner.StatusCompleted, finished.Status);
        Assert.Equal(4, finished.Total);
        Assert.Equal(4, finished.Processed);
        Assert.Equal(0, finished.Failed);
        Assert.Null(finished.CurrentSource);
        Assert.NotNull(finished.FinishedAt);
        Assert.Empty(finished.Errors);
        Assert.Equal([$"C:{idsC[0]}", $"A:{idsA[0]}", $"B:{idsB[0]}", $"B:{idsB[1]}"], log.ToArray());
        Assert.Same(await store.GetCurrentAsync(), await store.GetAsync(started.Id));
    }

    [Fact]
    public async Task StartAsync_ShouldCountFailedResponsesAndExceptions()
    {
        var failing = Guid.NewGuid();
        var throwing = Guid.NewGuid();
        var ok = Guid.NewGuid();

        var (runner, store) = CreateRunner(services =>
        {
            services.AddScoped<IBoltPushSource>(_ => new FakePushSource("Source", 0, [failing, throwing, ok], null)
            {
                FailIds = [failing],
                ThrowIds = [throwing]
            });
        });

        var started = await runner.StartAsync(NewContext(), CancellationToken.None);
        var finished = await WaitForFinishAsync(store, started!.Id);

        Assert.Equal(BoltBulkPushJobRunner.StatusCompletedWithErrors, finished.Status);
        Assert.Equal(3, finished.Processed);
        Assert.Equal(2, finished.Failed);
        Assert.Contains(finished.Errors, e => e == $"Source {failing}: push failed");
        Assert.Contains(finished.Errors, e => e == $"Source {throwing}: boom");
    }

    [Fact]
    public async Task StartAsync_ShouldFailJobWhenCollectingIdsThrows()
    {
        var (runner, store) = CreateRunner(services =>
        {
            services.AddScoped<IBoltPushSource>(_ => new FakePushSource("Source", 0, [], null) { ThrowOnGetIds = true });
        });

        var started = await runner.StartAsync(NewContext(), CancellationToken.None);
        var finished = await WaitForFinishAsync(store, started!.Id);

        Assert.Equal(BoltBulkPushJobRunner.StatusFailed, finished.Status);
        Assert.Contains(finished.Errors, e => e.Contains("ids failed", StringComparison.Ordinal));
    }

    [Fact]
    public async Task StartAsync_ShouldSetCorrelationContextForEachPushScope()
    {
        var seen = new ConcurrentBag<CorrelationContext?>();
        var context = NewContext();

        var (runner, store) = CreateRunner(services =>
        {
            services.AddScoped<TestCorrelationContextAccessor>();
            services.AddScoped<ICorrelationContextAccessor>(sp => sp.GetRequiredService<TestCorrelationContextAccessor>());
            services.AddScoped<IBoltPushSource>(sp => new FakePushSource("Source", 0, [Guid.NewGuid(), Guid.NewGuid()], null)
            {
                OnPush = () => seen.Add(sp.GetRequiredService<TestCorrelationContextAccessor>().CorrelationContext)
            });
        });

        var started = await runner.StartAsync(context, CancellationToken.None);

        await WaitForFinishAsync(store, started!.Id);

        Assert.Equal(2, seen.Count);
        Assert.All(seen, c =>
        {
            Assert.NotNull(c);
            Assert.Equal(context.TenantId, c!.TenantId);
            Assert.NotEqual(context.CorrelationId, c.CorrelationId);
        });
        Assert.Equal(2, seen.Select(c => c!.CorrelationId).Distinct().Count());
    }

    [Fact]
    public async Task StartAsync_ShouldReturnRunningJobWhenAnotherInstanceHoldsTheLock()
    {
        var distributedLock = new InProcessDistributedLock(new BiAppOptions { Environment = BiAppEnvironments.Development, Domain = Guid.NewGuid().ToString("N") });

        await using var held = await distributedLock.TryAcquireAsync(BoltBulkPushJobRunner.LockName);

        var (runner, store) = CreateRunner(_ => { }, distributedLock);

        Assert.Null(await runner.StartAsync(NewContext(), CancellationToken.None));

        var running = new BoltBulkPushJobDto { Id = Guid.NewGuid(), Status = BoltBulkPushJobRunner.StatusRunning };

        await store.SaveAsync(running, current: true);

        Assert.Same(running, await runner.StartAsync(NewContext(), CancellationToken.None));

        await store.SaveAsync(new BoltBulkPushJobDto { Id = running.Id, Status = BoltBulkPushJobRunner.StatusCompleted }, current: true);

        Assert.Null(await runner.StartAsync(NewContext(), CancellationToken.None));
    }

    [Fact]
    public async Task StartAsync_ShouldReleaseTheLockWhenTheJobFinishes()
    {
        var distributedLock = new InProcessDistributedLock(new BiAppOptions { Environment = BiAppEnvironments.Development, Domain = Guid.NewGuid().ToString("N") });

        var (runner, store) = CreateRunner(services =>
        {
            services.AddScoped<IBoltPushSource>(_ => new FakePushSource("Source", 0, [Guid.NewGuid()], null));
        }, distributedLock);

        var first = await runner.StartAsync(NewContext(), CancellationToken.None);

        await WaitForFinishAsync(store, first!.Id);

        var deadline = DateTime.UtcNow.AddSeconds(10);
        IDistributedLockHandle? handle = null;

        while (handle is null && DateTime.UtcNow < deadline)
        {
            handle = await distributedLock.TryAcquireAsync(BoltBulkPushJobRunner.LockName);

            if (handle is null)
            {
                await Task.Delay(20);
            }
        }

        Assert.NotNull(handle);

        await handle!.DisposeAsync();
    }

    [Fact]
    public async Task GetAsync_ShouldReadFromStore()
    {
        var (runner, store) = CreateRunner(_ => { });
        var job = new BoltBulkPushJobDto { Id = Guid.NewGuid(), Status = BoltBulkPushJobRunner.StatusCompleted };

        await store.SaveAsync(job, current: false);

        Assert.Same(job, await runner.GetAsync(job.Id));
        Assert.Null(await runner.GetAsync(Guid.NewGuid()));
    }

    internal static CorrelationContext NewContext() => CorrelationTestHelper.CreateBpmnLike(Ids.Customer.System.Id, Ids.Application.BiDynamic.Id);

    internal static Mock<IHostApplicationLifetime> NewLifetime(CancellationToken stopping = default, CancellationToken started = default)
    {
        var lifetime = new Mock<IHostApplicationLifetime>();

        lifetime.SetupGet(x => x.ApplicationStopping).Returns(stopping);
        lifetime.SetupGet(x => x.ApplicationStarted).Returns(started);

        return lifetime;
    }

    private static (BoltBulkPushJobRunner Runner, BoltBulkPushJobStore Store) CreateRunner(Action<IServiceCollection> configure, IDistributedLock? distributedLock = null)
    {
        var services = new ServiceCollection();

        configure(services);

        var provider = services.BuildServiceProvider();
        var store = BoltBulkPushJobStoreTests.CreateStore(new ServiceCollection());
        var runner = new BoltBulkPushJobRunner(
            provider.GetRequiredService<IServiceScopeFactory>(),
            NewLifetime().Object,
            store,
            NullLogger<BoltBulkPushJobRunner>.Instance,
            distributedLock);

        return (runner, store);
    }

    private static async Task<BoltBulkPushJobDto> WaitForFinishAsync(BoltBulkPushJobStore store, Guid jobId)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);

        while (DateTime.UtcNow < deadline)
        {
            var job = await store.GetAsync(jobId);

            if (job is { FinishedAt: not null })
            {
                return job;
            }

            await Task.Delay(20);
        }

        throw new TimeoutException("Bolt bulk push job did not finish.");
    }

    [Fact]
    public async Task StartAsync_ShouldPushBatchSourcesInChunks()
    {
        var log = new ConcurrentQueue<string>();
        var ids = Enumerable.Range(0, 5).Select(_ => Guid.NewGuid()).ToArray();

        var (runner, store) = CreateRunner(services =>
        {
            services.AddScoped<IBoltPushSource>(_ => new FakeBatchPushSource("Batch", 0, 2, ids, log));
        });

        var started = await runner.StartAsync(NewContext(), CancellationToken.None);
        var finished = await WaitForFinishAsync(store, started!.Id);

        Assert.Equal(BoltBulkPushJobRunner.StatusCompleted, finished.Status);
        Assert.Equal(5, finished.Total);
        Assert.Equal(5, finished.Processed);
        Assert.Equal(0, finished.Failed);
        Assert.Equal([$"batch:{ids[0]},{ids[1]}", $"batch:{ids[2]},{ids[3]}", $"Batch:{ids[4]}"], log.ToArray());
    }

    [Fact]
    public async Task StartAsync_ShouldRetryFailedBatchOneByOneAndReportFailingId()
    {
        var log = new ConcurrentQueue<string>();
        var ok = Guid.NewGuid();
        var failing = Guid.NewGuid();

        var (runner, store) = CreateRunner(services =>
        {
            services.AddScoped<IBoltPushSource>(_ => new FakeBatchPushSource("Batch", 0, 10, [ok, failing], log)
            {
                FailIds = [failing]
            });
        });

        var started = await runner.StartAsync(NewContext(), CancellationToken.None);
        var finished = await WaitForFinishAsync(store, started!.Id);

        Assert.Equal(BoltBulkPushJobRunner.StatusCompletedWithErrors, finished.Status);
        Assert.Equal(2, finished.Processed);
        Assert.Equal(1, finished.Failed);
        Assert.Equal([$"batch:{ok},{failing}", $"Batch:{ok}", $"Batch:{failing}"], log.ToArray());
        Assert.Contains(finished.Errors, e => e == $"Batch {failing}: push failed");
    }

    [Fact]
    public async Task StartAsync_ShouldRetryThrowingBatchOneByOne()
    {
        var log = new ConcurrentQueue<string>();
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();

        var (runner, store) = CreateRunner(services =>
        {
            services.AddScoped<IBoltPushSource>(_ => new FakeBatchPushSource("Batch", 0, 10, [first, second], log)
            {
                ThrowOnBatch = true
            });
        });

        var started = await runner.StartAsync(NewContext(), CancellationToken.None);
        var finished = await WaitForFinishAsync(store, started!.Id);

        Assert.Equal(BoltBulkPushJobRunner.StatusCompleted, finished.Status);
        Assert.Equal(2, finished.Processed);
        Assert.Equal(0, finished.Failed);
        Assert.Equal([$"Batch:{first}", $"Batch:{second}"], log.Where(x => !x.StartsWith("batch:", StringComparison.Ordinal)).ToArray());
    }

    internal sealed class FakeBatchPushSource : IBoltPushSource
    {
        private readonly IReadOnlyList<Guid> _ids;
        private readonly ConcurrentQueue<string> _log;

        public FakeBatchPushSource(string name, int order, int batchSize, IReadOnlyList<Guid> ids, ConcurrentQueue<string> log)
        {
            Name = name;
            Order = order;
            BatchSize = batchSize;
            _ids = ids;
            _log = log;
        }

        public string Name { get; }

        public int Order { get; }

        public int BatchSize { get; }

        public HashSet<Guid> FailIds { get; init; } = [];

        public bool ThrowOnBatch { get; init; }

        public Task<IReadOnlyList<Guid>> GetIdsAsync(CancellationToken cancellationToken)
        {
            return Task.FromResult(_ids);
        }

        public Task<ApiResponse> PushAsync(Guid id, CancellationToken cancellationToken)
        {
            _log.Enqueue($"{Name}:{id}");

            return Task.FromResult(CreateResponse(FailIds.Contains(id)));
        }

        public Task<ApiResponse> PushBatchAsync(IReadOnlyList<Guid> ids, CancellationToken cancellationToken)
        {
            _log.Enqueue($"batch:{string.Join(",", ids)}");

            if (ThrowOnBatch)
            {
                throw new InvalidOperationException("batch boom");
            }

            return Task.FromResult(CreateResponse(ids.Any(FailIds.Contains)));
        }

        private static ApiResponse CreateResponse(bool failed)
        {
            var response = new ApiResponse();

            if (failed)
            {
                response.AddMessage(new ResponseMessage { Code = "push_failed", Message = "push failed", Severity = MessageSeverity.Error });
            }

            return response;
        }
    }

    internal sealed class FakePushSource : IBoltPushSource
    {
        private readonly IReadOnlyList<Guid> _ids;
        private readonly ConcurrentQueue<string>? _log;

        public FakePushSource(string name, int order, IReadOnlyList<Guid> ids, ConcurrentQueue<string>? log)
        {
            Name = name;
            Order = order;
            _ids = ids;
            _log = log;
        }

        public string Name { get; }

        public int Order { get; }

        public HashSet<Guid> FailIds { get; init; } = [];

        public HashSet<Guid> ThrowIds { get; init; } = [];

        public bool ThrowOnGetIds { get; init; }

        public Action? OnPush { get; init; }

        public Task<IReadOnlyList<Guid>> GetIdsAsync(CancellationToken cancellationToken)
        {
            if (ThrowOnGetIds)
            {
                throw new InvalidOperationException("ids failed");
            }

            return Task.FromResult(_ids);
        }

        public Task<ApiResponse> PushAsync(Guid id, CancellationToken cancellationToken)
        {
            _log?.Enqueue($"{Name}:{id}");
            OnPush?.Invoke();

            if (ThrowIds.Contains(id))
            {
                throw new InvalidOperationException("boom");
            }

            var response = new ApiResponse();

            if (FailIds.Contains(id))
            {
                response.AddMessage(new ResponseMessage { Code = "push_failed", Message = "push failed", Severity = MessageSeverity.Error });
            }

            return Task.FromResult(response);
        }
    }
}