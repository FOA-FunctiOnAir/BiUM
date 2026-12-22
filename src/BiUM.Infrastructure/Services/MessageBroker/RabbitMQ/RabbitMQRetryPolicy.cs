using BiUM.Core.Common.Configs;
using System;
using System.Collections.Generic;
using System.Linq;

namespace BiUM.Infrastructure.Services.MessageBroker.RabbitMQ;

internal static class RabbitMQRetryPolicy
{
    internal const string RetryExchangePrefix = "common.retry.";

    internal static readonly int[] DefaultRetryDelaysSeconds = [5, 30, 120];

    public static IReadOnlyList<int> GetRetryDelaysSeconds(RabbitMqOptions options)
    {
        var delays = options.RetryDelaysSeconds is { Length: > 0 } configured
            ? configured
            : DefaultRetryDelaysSeconds;

        return [.. delays.Select(d => Math.Max(0, d))];
    }

    public static int GetDelaySeconds(RabbitMqOptions options, int retryNumber)
    {
        var delays = GetRetryDelaysSeconds(options);

        var index = Math.Clamp(retryNumber - 1, 0, delays.Count - 1);

        return delays[index];
    }

    public static IReadOnlyList<int> GetUsedDelaysSeconds(RabbitMqOptions options)
    {
        var delays = new HashSet<int>();

        for (var retryNumber = 1; retryNumber <= options.MaxRetryCount; retryNumber++)
        {
            var delay = GetDelaySeconds(options, retryNumber);

            if (delay > 0)
            {
                delays.Add(delay);
            }
        }

        return [.. delays.Order()];
    }

    public static string GetRetryName(int delaySeconds)
    {
        return $"{RetryExchangePrefix}{delaySeconds}s";
    }
}