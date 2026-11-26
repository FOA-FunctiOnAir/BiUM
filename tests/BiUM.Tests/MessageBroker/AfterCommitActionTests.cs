using BiUM.Core.MessageBroker;
using BiUM.Specialized.Database;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BiUM.Tests.MessageBroker;

public sealed class AfterCommitActionTests
{
    [Fact]
    public async Task RunAfterCommitAsync_ShouldRunImmediatelyWithoutScope()
    {
        var executed = false;

        await AfterCommitEventScope.RunAfterCommitAsync(() =>
        {
            executed = true;

            return Task.CompletedTask;
        });

        executed.Should().BeTrue();
    }

    [Fact]
    public async Task RunAfterCommitAsync_ShouldRunOnFlushAndNotAfterDiscard()
    {
        var executed = 0;

        var scope = AfterCommitEventScope.BeginOwned();

        scope.Should().NotBeNull();

        try
        {
            await AfterCommitEventScope.RunAfterCommitAsync(() =>
            {
                executed++;

                return Task.CompletedTask;
            });

            executed.Should().Be(0);

            await AfterCommitEventDispatcher.FlushAsync(scope, null, NullLogger.Instance);

            executed.Should().Be(1);

            await AfterCommitEventScope.RunAfterCommitAsync(() =>
            {
                executed++;

                return Task.CompletedTask;
            });

            scope!.Discard();

            await AfterCommitEventDispatcher.FlushAsync(scope, null, NullLogger.Instance);

            executed.Should().Be(1);
        }
        finally
        {
            scope?.End();
        }
    }
}