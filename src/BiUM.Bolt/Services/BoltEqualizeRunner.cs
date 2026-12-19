using BiUM.Bolt.Database;
using BiUM.Core.Locking;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Bolt.Services;

public sealed class BoltEqualizeRunner : IDisposable
{
    public const string LockName = "bolt-equalize";

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IHostApplicationLifetime _applicationLifetime;
    private readonly BoltStatusStore _statusStore;
    private readonly ILogger<BoltEqualizeRunner> _logger;
    private readonly IDistributedLock? _distributedLock;
    private readonly SemaphoreSlim _localGate = new(1, 1);

    public BoltEqualizeRunner(
        IServiceScopeFactory scopeFactory,
        IHostApplicationLifetime applicationLifetime,
        BoltStatusStore statusStore,
        ILogger<BoltEqualizeRunner> logger,
        IDistributedLock? distributedLock = null)
    {
        _scopeFactory = scopeFactory;
        _applicationLifetime = applicationLifetime;
        _statusStore = statusStore;
        _logger = logger;
        _distributedLock = distributedLock;
    }

    public async Task<BoltEqualizeRunDto?> RunAsync(string trigger, CancellationToken cancellationToken)
    {
        var started = await TryStartAsync(trigger, cancellationToken);

        if (started is null)
        {
            return null;
        }

        await ExecuteAsync(started.Value.Run, started.Value.LockHandle, cancellationToken);

        return started.Value.Run;
    }

    public async Task<BoltEqualizeRunDto?> StartAsync(string trigger, CancellationToken cancellationToken)
    {
        var started = await TryStartAsync(trigger, cancellationToken);

        if (started is null)
        {
            return null;
        }

        _ = Task.Run(() => ExecuteAsync(started.Value.Run, started.Value.LockHandle, _applicationLifetime.ApplicationStopping));

        return started.Value.Run;
    }

    public Task<BoltEqualizeRunDto?> GetLastRunAsync()
    {
        return _statusStore.GetEqualizeAsync();
    }

    public void Dispose()
    {
        _localGate.Dispose();
    }

    private async Task<(BoltEqualizeRunDto Run, IDistributedLockHandle? LockHandle)?> TryStartAsync(string trigger, CancellationToken cancellationToken)
    {
        if (!await _localGate.WaitAsync(0, cancellationToken))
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
                    _localGate.Release();

                    return null;
                }
            }

            var run = new BoltEqualizeRunDto
            {
                Id = Guid.CreateVersion7(),
                Trigger = trigger,
                Status = BoltJobStatuses.Running,
                StartedAt = DateTime.UtcNow
            };

            await _statusStore.SaveEqualizeAsync(run);

            return (run, lockHandle);
        }
        catch
        {
            if (lockHandle is not null)
            {
                await lockHandle.DisposeAsync();
            }

            _localGate.Release();

            throw;
        }
    }

    private async Task ExecuteAsync(BoltEqualizeRunDto run, IDistributedLockHandle? lockHandle, CancellationToken stoppingToken)
    {
        await using var ownedLockHandle = lockHandle;

        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, lockHandle?.LockLost ?? CancellationToken.None);

        try
        {
            _logger.LogInformation("Bolt equalize started ({Trigger}).", run.Trigger);

            using var scope = _scopeFactory.CreateScope();

            var initialiser = scope.ServiceProvider.GetRequiredService<IBoltDbContextInitialiser>();
            var result = await initialiser.EqualizeAsync(cancellation.Token);

            run.PendingGroups = result.PendingGroups;
            run.AppliedGroups = result.AppliedGroups;
            run.ClearedKeys = result.ClearedKeys;
            run.Error = result.Error;
            run.Status = result.Error is null ? BoltJobStatuses.Completed : BoltJobStatuses.Failed;

            _logger.LogInformation(
                "Bolt equalize finished ({Trigger}): {Applied} of {Pending} groups applied, {Rows} rows changed, {Cleared} cache keys cleared.",
                run.Trigger,
                result.AppliedGroups,
                result.PendingGroups,
                result.AppliedRows,
                result.ClearedKeys);
        }
        catch (Exception ex)
        {
            if (ex is OperationCanceledException && stoppingToken.IsCancellationRequested)
            {
                run.Error = "Cancelled";
            }
            else
            {
                _logger.LogError(ex, "Bolt equalize failed ({Trigger}).", run.Trigger);

                run.Error = ex.Message;
            }

            run.Status = BoltJobStatuses.Failed;
        }
        finally
        {
            run.FinishedAt = DateTime.UtcNow;

            await _statusStore.SaveEqualizeAsync(run);

            _localGate.Release();
        }
    }
}