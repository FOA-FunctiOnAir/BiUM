using BiUM.Core.Common.Configs;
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
    public const string LockName = BoltEqualizeRunner.LockName;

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
            var run = await _serviceProvider.GetRequiredService<BoltEqualizeRunner>().RunAsync(BoltEqualizeTriggers.Startup, stoppingToken);

            if (run is null)
            {
                _logger.LogInformation("Bolt equalize skipped because another instance is applying Bolt.");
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