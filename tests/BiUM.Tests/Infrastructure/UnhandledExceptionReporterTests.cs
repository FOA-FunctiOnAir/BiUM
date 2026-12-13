using BiUM.Infrastructure.Services.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Logs;
using OpenTelemetry.Resources;
using System.Collections.Concurrent;
using Xunit;

namespace BiUM.Tests.Infrastructure;

public sealed class UnhandledExceptionReporterTests
{
    [Fact]
    public void Report_BeforeStart_ShouldExportStartupFailureWithRootReason()
    {
        var exporter = new ListExporter();
        var reporter = CreateReporter(exporter);

        reporter.Report(new InvalidOperationException("outer", new InvalidOperationException("root")));

        var entry = Assert.Single(exporter.Entries);

        Assert.Equal(LogLevel.Critical, entry.Level);
        Assert.Equal("Application failed to start: outer -> root", entry.Message);
        Assert.Equal("BiApp.Test", entry.ServiceName);
    }

    [Fact]
    public void Report_AfterStart_ShouldExportTermination()
    {
        var exporter = new ListExporter();
        var reporter = CreateReporter(exporter);

        reporter.MarkStarted();
        reporter.Report(new InvalidOperationException("crash"));

        var entry = Assert.Single(exporter.Entries);

        Assert.Equal("Application terminated by an unhandled exception: crash", entry.Message);
    }

    [Fact]
    public void Report_HostAborted_ShouldBeIgnored()
    {
        var exporter = new ListExporter();
        var reporter = CreateReporter(exporter);

        reporter.Report(new HostAbortedException());

        Assert.Empty(exporter.Entries);
    }

    [Fact]
    public void Report_ShouldFlushPendingLogsOfApplicationPipeline()
    {
        var reporter = CreateReporter(new ListExporter());
        var pipelineExporter = new ListExporter();

        using var loggerFactory = LoggerFactory.Create(logging => logging.AddOpenTelemetry(options =>
        {
            options.IncludeFormattedMessage = true;
            options.AddProcessor(reporter);
            options.AddProcessor(new BatchLogRecordExportProcessor(pipelineExporter, scheduledDelayMilliseconds: 600000));
        }));

        loggerFactory.CreateLogger("test").LogError("pending");

        Assert.Empty(pipelineExporter.Entries);

        reporter.Report(new InvalidOperationException("crash"));

        Assert.Equal("pending", Assert.Single(pipelineExporter.Entries).Message);
    }

    [Fact]
    public void Report_FailingExporter_ShouldNotThrow()
    {
        var reporter = new UnhandledExceptionReporter(
            new ConfigurationBuilder().Build(),
            _ => { },
            _ => throw new InvalidOperationException("exporter"));

        var exception = Record.Exception(() => reporter.Report(new InvalidOperationException("crash")));

        Assert.Null(exception);
    }

    private static UnhandledExceptionReporter CreateReporter(ListExporter exporter)
    {
        return new UnhandledExceptionReporter(
            new ConfigurationBuilder().Build(),
            resource => resource.AddService("BiApp.Test"),
            options => options.AddProcessor(new SimpleLogRecordExportProcessor(exporter)));
    }

    private sealed class ListExporter : BaseExporter<LogRecord>
    {
        public ConcurrentQueue<(LogLevel Level, string? Message, string? ServiceName)> Entries { get; } = new();

        public override ExportResult Export(in Batch<LogRecord> batch)
        {
            var serviceName = ParentProvider.GetResource().Attributes.FirstOrDefault(a => a.Key == "service.name").Value as string;

            foreach (var record in batch)
            {
                Entries.Enqueue((record.LogLevel, record.FormattedMessage, serviceName));
            }

            return ExportResult.Success;
        }
    }
}