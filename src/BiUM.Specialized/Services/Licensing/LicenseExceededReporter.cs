using BiUM.Core.Caching.Redis;
using BiUM.Core.Licensing;
using BiUM.Core.MessageBroker.Events;
using BiUM.Core.MessageBroker.RabbitMQ;
using BiUM.Infrastructure.Common.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Specialized.Services.Licensing;

public sealed class LicenseExceededReporter
{
    private readonly IServiceProvider _serviceProvider;
    private readonly IDateTimeService _dateTimeService;
    private readonly ILogger<LicenseExceededReporter> _logger;

    public LicenseExceededReporter(IServiceProvider serviceProvider, IDateTimeService dateTimeService, ILogger<LicenseExceededReporter> logger)
    {
        _serviceProvider = serviceProvider;
        _dateTimeService = dateTimeService;
        _logger = logger;
    }

    public async Task ReportAsync(Guid holderId, Guid? applicationId, LicenseCheckResult result, long requested, bool enforced, CancellationToken cancellationToken)
    {
        var featureCode = result.FeatureCode ?? string.Empty;
        var now = _dateTimeService.Now;

        _logger.LogWarning(
            "Licence limit exceeded ({Mode}): holder {HolderId} feature {FeatureCode} application {ApplicationId} limit {Limit} used {Used} requested {Requested} {MessageCode}",
            enforced ? "enforced" : "observed",
            holderId,
            featureCode,
            applicationId,
            result.Limit,
            result.Used,
            requested,
            result.MessageCode);

        try
        {
            if (_serviceProvider.GetService<IRedisClient>() is { } redisClient)
            {
                var key = LicenseCacheKeys.ExceededReport(holderId, featureCode, applicationId, now);

                if (!await redisClient.AddIfNotExistsAsync(key, 1, TimeSpan.FromHours(2)))
                {
                    return;
                }
            }

            if (_serviceProvider.GetService<IRabbitMQClient>() is not { } rabbitMQClient)
            {
                return;
            }

            var message = new LicenseLimitExceededEvent
            {
                HolderId = holderId,
                FeatureCode = featureCode,
                ApplicationId = applicationId is { } appId && appId != Guid.Empty ? appId : null,
                Limit = result.Limit,
                Used = result.Used,
                Requested = requested,
                MessageCode = result.MessageCode,
                Enforced = enforced,
                OccurredAt = now
            };

            using (ExecutionContext.SuppressFlow())
            {
                _ = Task.Run(() => PublishAsync(rabbitMQClient, message), CancellationToken.None);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Licence limit exceeded report of holder {HolderId} feature {FeatureCode} failed", holderId, featureCode);
        }
    }

    private async Task PublishAsync(IRabbitMQClient rabbitMQClient, LicenseLimitExceededEvent message)
    {
        try
        {
            await rabbitMQClient.PublishAsync(message, CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "LicenseLimitExceededEvent of holder {HolderId} could not be published", message.HolderId);
        }
    }
}