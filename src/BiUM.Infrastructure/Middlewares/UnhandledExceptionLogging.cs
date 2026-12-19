using Microsoft.Extensions.Logging;
using System;

namespace BiUM.Infrastructure.Middlewares;

internal static class UnhandledExceptionLogging
{
    public static LogLevel LevelFor(Exception exception)
    {
        return exception is OperationCanceledException ? LogLevel.Warning : LogLevel.Error;
    }
}