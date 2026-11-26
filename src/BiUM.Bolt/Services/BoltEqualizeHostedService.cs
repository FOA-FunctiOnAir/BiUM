using BiUM.Bolt.Database;
using BiUM.Core.Common.Configs;
using BiUM.Core.Locking;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Bolt.Services;

public sealed class BoltEqualizeHostedService : BackgroundService
{
    public const string LockName = "bolt-equalize";

    private readonly IServiceProvider _serviceProvider;
    private readonly IHostApplicationLifetime _applicationLifetime;
    private readonly BoltOptions _boltOptions;
    private readonly ILogger<BoltEqualizeHostedService> _logger;

    public BoltEqualizeHostedService(
        IServiceProvider serviceProvider,
        IHostApplicationLifetime applicationLifetime,
        IOptions<BoltOptions> boltOptions,
        ILogger<BoltEqualizeHostedService> logger)
    {
        _serviceProvider = serviceProvider;
        _applicationLifetime = applicationLifetime;
        _boltOptions = boltOptions.Value;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (_boltOptions.ForceRead && !_boltOptions.IsForceReadValid)
        {
            _logger.LogWarning(
                "Bolt ForceRead is ignored because the main database name ({MainDatabaseName}) is the same as the Bolt database name ({BoltDatabaseName}).",
                _boltOptions.MainDatabaseName,
                _boltOptions.BoltDatabaseName);
        }

        if (!_boltOptions.CanRead)
        {
            return;
        }

        if (!await WaitForApplicationStartedAsync(stoppingToken))
        {
            return;
        }

        try
        {
            var distributedLock = _serviceProvider.GetService<IDistributedLock>();
            var lockHandle = distributedLock is null ? null : await distributedLock.TryAcquireAsync(LockName, stoppingToken);

            if (distributedLock is not null && lockHandle is null)
            {
                _logger.LogInformation("Bolt equalize skipped because another instance is applying Bolt.");

                return;
            }

            await using (lockHandle)
            {
                using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, lockHandle?.LockLost ?? CancellationToken.None);

                _logger.LogInformation("Bolt equalize started.");

                using var scope = _serviceProvider.CreateScope();

                var initialiser = scope.ServiceProvider.GetRequiredService<IBoltDbContextInitialiser>();

                await initialiser.EqualizeAsync(cancellation.Token);

                _logger.LogInformation("Bolt equalize finished.");
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Bolt equalize failed.");
        }
    }

    private async Task<bool> WaitForApplicationStartedAsync(CancellationToken stoppingToken)
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        using var startedRegistration = _applicationLifetime.ApplicationStarted.Register(() => started.TrySetResult());
        using var stoppingRegistration = stoppingToken.Register(() => started.TrySetCanceled(stoppingToken));

        try
        {
            await started.Task;

            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }
}