using BiUM.Core.Mapping;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Specialized.Mapping;

internal sealed class MappingWarmupHostedService : BackgroundService
{
    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<MappingWarmupHostedService> _logger;

    public MappingWarmupHostedService(IServiceProvider serviceProvider, ILogger<MappingWarmupHostedService> logger)
    {
        _serviceProvider = serviceProvider;
        _logger = logger;
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        return Task.Run(() => Warmup(stoppingToken), stoppingToken);
    }

    private void Warmup(CancellationToken stoppingToken)
    {
        if (stoppingToken.IsCancellationRequested)
        {
            return;
        }

        try
        {
            var stopwatch = Stopwatch.StartNew();

            if (_serviceProvider.GetService(typeof(IObjectMapper)) is not IObjectMapperWarmup warmup)
            {
                return;
            }

            var failures = warmup.Warmup();

            foreach (var failure in failures)
            {
                _logger.LogWarning("Mapping warmup failed: {Failure}", failure);
            }

            _logger.LogInformation("Mapping warmup completed in {ElapsedMilliseconds} ms with {FailureCount} failure(s)", stopwatch.ElapsedMilliseconds, failures.Count);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Mapping warmup could not be completed");
        }
    }
}