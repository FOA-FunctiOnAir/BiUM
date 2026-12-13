using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Logs;
using OpenTelemetry.Resources;
using System;
using System.Threading;

namespace BiUM.Infrastructure.Services.Diagnostics;

internal sealed class UnhandledExceptionReporter : BaseProcessor<LogRecord>
{
    private const int FlushTimeoutMilliseconds = 5000;

    private static UnhandledExceptionReporter? _current;
    private static int _attached;

    private readonly Action<OpenTelemetryLoggerOptions> _configureExporter;
    private readonly Action<ResourceBuilder> _configureResource;
    private readonly IConfiguration _configuration;

    private volatile bool _started;

    public UnhandledExceptionReporter(
        IConfiguration configuration,
        Action<ResourceBuilder> configureResource,
        Action<OpenTelemetryLoggerOptions>? configureExporter = null)
    {
        _configuration = configuration;
        _configureResource = configureResource;
        _configureExporter = configureExporter ?? AddOtlpExporter;
    }

    public static UnhandledExceptionReporter Attach(IConfiguration configuration, Action<ResourceBuilder> configureResource)
    {
        var reporter = new UnhandledExceptionReporter(configuration, configureResource);

        Volatile.Write(ref _current, reporter);

        if (Interlocked.Exchange(ref _attached, 1) == 0)
        {
            AppDomain.CurrentDomain.UnhandledException += (_, args) => Volatile.Read(ref _current)?.Report(args.ExceptionObject);
        }

        return reporter;
    }

    public static void MarkCurrentStarted()
    {
        Volatile.Read(ref _current)?.MarkStarted();
    }

    public void MarkStarted()
    {
        _started = true;
    }

    public void Report(object exceptionObject)
    {
        if (exceptionObject is HostAbortedException)
        {
            return;
        }

        try
        {
            WriteLog(exceptionObject);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Unhandled exception could not be exported: {ex}");
        }

        try
        {
            if (ParentProvider is LoggerProvider loggerProvider)
            {
                loggerProvider.ForceFlush(FlushTimeoutMilliseconds);
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Pending logs could not be flushed: {ex}");
        }
    }

    private void WriteLog(object exceptionObject)
    {
        using var loggerFactory = LoggerFactory.Create(logging =>
        {
            logging.Services.AddSingleton(_configuration);

            logging.AddOpenTelemetry(options =>
            {
                var resourceBuilder = ResourceBuilder.CreateDefault();

                _configureResource(resourceBuilder);

                options.IncludeFormattedMessage = true;
                options.SetResourceBuilder(resourceBuilder);

                _configureExporter(options);
            });
        });

        var logger = loggerFactory.CreateLogger<UnhandledExceptionReporter>();
        var exception = exceptionObject as Exception;
        var reason = GetReason(exceptionObject);

        if (_started)
        {
            logger.LogCritical(exception, "Application terminated by an unhandled exception: {Reason}", reason);
        }
        else
        {
            logger.LogCritical(exception, "Application failed to start: {Reason}", reason);
        }
    }

    private static string GetReason(object exceptionObject)
    {
        if (exceptionObject is not Exception exception)
        {
            return exceptionObject.ToString() ?? "unknown";
        }

        var rootException = exception.GetBaseException();

        return ReferenceEquals(rootException, exception)
            ? exception.Message
            : $"{exception.Message} -> {rootException.Message}";
    }

    private static void AddOtlpExporter(OpenTelemetryLoggerOptions options)
    {
        options.AddOtlpExporter((_, processorOptions) => processorOptions.ExportProcessorType = ExportProcessorType.Simple);
    }
}