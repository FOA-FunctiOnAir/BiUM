using BiUM.Specialized.Services.BackgroundJobs;
using BiUM.Specialized.Services.DynamicExporter;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using System.Collections.Concurrent;
using Xunit;

namespace BiUM.Tests.BackgroundJobs;

public sealed class BiUMBackgroundJobHostTests
{
    [Fact]
    public void Registration_ShouldDefaultToTenSecondInterval()
    {
        var registration = new BiUMBackgroundJobRegistration { JobType = typeof(RecordingJob) };

        Assert.Equal(TimeSpan.FromSeconds(10), registration.Interval);
    }

    [Fact]
    public async Task ExecuteAsync_ShouldNotRunJobsWhenStoppedDuringInitialDelay()
    {
        var recorder = new JobRecorder();
        var host = CreateHost(recorder, new BiUMBackgroundJobRegistration { JobType = typeof(RecordingJob), Interval = TimeSpan.FromMilliseconds(10) });

        await host.StartAsync(CancellationToken.None);
        await host.StopAsync(CancellationToken.None);

        Assert.Empty(recorder.Calls);
    }

    [Fact]
    public async Task ExecuteAsync_ShouldRunJobsRepeatedlyInNewScopesAndSurviveFailures()
    {
        var recorder = new JobRecorder();
        var host = CreateHost(
            recorder,
            new BiUMBackgroundJobRegistration { JobType = typeof(FailingJob), Interval = TimeSpan.FromMilliseconds(10) },
            new BiUMBackgroundJobRegistration { JobType = typeof(RecordingJob), Interval = TimeSpan.FromMilliseconds(10) });

        await host.StartAsync(CancellationToken.None);

        var deadline = DateTime.UtcNow.AddSeconds(20);

        while (recorder.Calls.Count(c => c.Name == nameof(RecordingJob)) < 2 && DateTime.UtcNow < deadline)
        {
            await Task.Delay(50);
        }

        await host.StopAsync(CancellationToken.None);

        var recordingCalls = recorder.Calls.Where(c => c.Name == nameof(RecordingJob)).ToList();

        Assert.True(recordingCalls.Count >= 2);
        Assert.True(recorder.Calls.Count(c => c.Name == nameof(FailingJob)) >= 2);
        Assert.Equal(recordingCalls.Count, recordingCalls.Select(c => c.ScopeId).Distinct().Count());
        Assert.True(recorder.Disposed.Count >= recordingCalls.Count);
    }

    [Fact]
    public async Task DynamicExportJob_ShouldProcessThenExpireInItsOwnScope()
    {
        var order = new ConcurrentQueue<string>();
        var exporter = new Mock<IDynamicExporterService>(MockBehavior.Strict);

        exporter.Setup(x => x.ProcessPendingExportsAsync(It.IsAny<CancellationToken>())).Callback(() => order.Enqueue("process")).Returns(Task.CompletedTask);
        exporter.Setup(x => x.ExpireOldExportsAsync(It.IsAny<CancellationToken>())).Callback(() => order.Enqueue("expire")).Returns(Task.CompletedTask);

        var services = new ServiceCollection();
        var scopes = 0;

        services.AddScoped(_ =>
        {
            Interlocked.Increment(ref scopes);

            return exporter.Object;
        });

        await using var provider = services.BuildServiceProvider();

        var job = new DynamicExportBiUMBackgroundJob(provider);

        await job.ExecuteAsync(CancellationToken.None);
        await job.ExecuteAsync(CancellationToken.None);

        Assert.Equal(["process", "expire", "process", "expire"], order.ToArray());
        Assert.Equal(2, scopes);
    }

    [Fact]
    public async Task DynamicExportJob_ShouldNotExpireWhenProcessingThrows()
    {
        var exporter = new Mock<IDynamicExporterService>(MockBehavior.Strict);

        exporter.Setup(x => x.ProcessPendingExportsAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("db down"));

        var services = new ServiceCollection();

        services.AddScoped(_ => exporter.Object);

        await using var provider = services.BuildServiceProvider();

        var job = new DynamicExportBiUMBackgroundJob(provider);

        await Assert.ThrowsAsync<InvalidOperationException>(() => job.ExecuteAsync(CancellationToken.None));

        exporter.Verify(x => x.ExpireOldExportsAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    private static BiUMBackgroundJobHost CreateHost(JobRecorder recorder, params BiUMBackgroundJobRegistration[] registrations)
    {
        var services = new ServiceCollection();

        services.AddSingleton(recorder);
        services.AddScoped<ScopeMarker>();
        services.AddScoped<RecordingJob>();
        services.AddScoped<FailingJob>();

        return new BiUMBackgroundJobHost(services.BuildServiceProvider(), registrations, NullLogger<BiUMBackgroundJobHost>.Instance);
    }

    private sealed class JobRecorder
    {
        public ConcurrentQueue<(string Name, Guid ScopeId)> Calls { get; } = new();

        public ConcurrentQueue<Guid> Disposed { get; } = new();
    }

    private sealed class ScopeMarker : IDisposable
    {
        private readonly JobRecorder _recorder;

        public ScopeMarker(JobRecorder recorder)
        {
            _recorder = recorder;
        }

        public Guid Id { get; } = Guid.NewGuid();

        public void Dispose()
        {
            _recorder.Disposed.Enqueue(Id);
        }
    }

    private sealed class RecordingJob : IBiUMBackgroundJob
    {
        private readonly JobRecorder _recorder;
        private readonly ScopeMarker _marker;

        public RecordingJob(JobRecorder recorder, ScopeMarker marker)
        {
            _recorder = recorder;
            _marker = marker;
        }

        public Task ExecuteAsync(CancellationToken cancellationToken)
        {
            _recorder.Calls.Enqueue((nameof(RecordingJob), _marker.Id));

            return Task.CompletedTask;
        }
    }

    private sealed class FailingJob : IBiUMBackgroundJob
    {
        private readonly JobRecorder _recorder;

        public FailingJob(JobRecorder recorder)
        {
            _recorder = recorder;
        }

        public Task ExecuteAsync(CancellationToken cancellationToken)
        {
            _recorder.Calls.Enqueue((nameof(FailingJob), Guid.Empty));

            throw new InvalidOperationException("job failed");
        }
    }
}