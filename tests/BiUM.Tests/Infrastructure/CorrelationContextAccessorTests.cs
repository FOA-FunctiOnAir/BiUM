using BiUM.Infrastructure.Services.Authorization;
using BiUM.Tests.Helpers;
using Xunit;

namespace BiUM.Tests.Infrastructure;

public sealed class CorrelationContextAccessorTests
{
    private readonly CorrelationContextAccessor _accessor = new();

    [Fact]
    public async Task Change_and_restore_in_a_called_method_keeps_the_context_of_the_caller()
    {
        var original = CorrelationTestHelper.CreateBpmnLike(Guid.NewGuid(), Guid.NewGuid());

        _accessor.CorrelationContext = original;

        await ChangeAndRestoreAsync();

        Assert.Same(original, _accessor.CorrelationContext);

        await ChangeAndRestoreAsync();

        Assert.Same(original, _accessor.CorrelationContext);
    }

    [Fact]
    public async Task Change_in_a_called_method_does_not_reach_the_caller()
    {
        var original = CorrelationTestHelper.CreateBpmnLike(Guid.NewGuid(), Guid.NewGuid());

        _accessor.CorrelationContext = original;

        await ChangeAsync();

        Assert.Same(original, _accessor.CorrelationContext);
    }

    [Fact]
    public async Task Change_reaches_the_methods_called_afterwards()
    {
        _accessor.CorrelationContext = CorrelationTestHelper.CreateBpmnLike(Guid.NewGuid(), Guid.NewGuid());

        var changed = CorrelationTestHelper.CreateBpmnLike(Guid.NewGuid(), Guid.NewGuid());

        _accessor.CorrelationContext = changed;

        Assert.Same(changed, await ReadAsync());
    }

    [Fact]
    public async Task Null_clears_the_context_of_the_caller_too()
    {
        _accessor.CorrelationContext = CorrelationTestHelper.CreateBpmnLike(Guid.NewGuid(), Guid.NewGuid());

        await ClearAsync();

        Assert.Null(_accessor.CorrelationContext);
    }

    [Fact]
    public async Task Restoring_an_empty_context_leaves_nothing_behind()
    {
        _accessor.CorrelationContext = null;

        await ChangeAndRestoreAsync();

        Assert.Null(_accessor.CorrelationContext);
    }

    private async Task ChangeAndRestoreAsync()
    {
        var previous = _accessor.CorrelationContext;

        _accessor.CorrelationContext = CorrelationTestHelper.CreateBpmnLike(Guid.NewGuid(), Guid.NewGuid());

        try
        {
            await Task.Yield();
        }
        finally
        {
            _accessor.CorrelationContext = previous;
        }

        Assert.Same(previous, _accessor.CorrelationContext);
    }

    private async Task ChangeAsync()
    {
        _accessor.CorrelationContext = CorrelationTestHelper.CreateBpmnLike(Guid.NewGuid(), Guid.NewGuid());

        await Task.Yield();
    }

    private async Task ClearAsync()
    {
        await Task.Yield();

        _accessor.CorrelationContext = null;
    }

    private async Task<object?> ReadAsync()
    {
        await Task.Yield();

        return _accessor.CorrelationContext;
    }
}