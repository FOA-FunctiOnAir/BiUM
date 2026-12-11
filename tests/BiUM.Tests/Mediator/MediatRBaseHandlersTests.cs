using BiUM.Contract.Enums;
using BiUM.Contract.Models.Api;
using BiUM.Core.Common.Behaviours;
using BiUM.Specialized.Common.MediatR;
using BiUM.Tests.Helpers;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System.Collections.Concurrent;
using System.Diagnostics;
using Xunit;

namespace BiUM.Tests.Mediator;

public sealed class MediatRBaseHandlersTests
{
    private const string SourceName = "BiUM.Tests.MediatR";

    [Fact]
    public async Task CommandHandler_ShouldHandleBaseCommandThroughSender()
    {
        await using var sp = BuildProvider();

        var id = Guid.NewGuid();
        var response = await sp.GetRequiredService<ISender>().Send(new TestCommand { Id = id, Name = "fail" });

        Assert.False(response.Success);
        Assert.Equal(id.ToString(), Assert.Single(response.Messages).Message);
    }

    [Fact]
    public async Task CommandResponseHandler_ShouldReturnTypedValue()
    {
        await using var sp = BuildProvider();

        var response = await sp.GetRequiredService<ISender>().Send(new TestValueCommand { Test = true });

        Assert.Equal(42, response.Value);
    }

    [Fact]
    public async Task QueryHandlers_ShouldReturnValueListAndPaginatedResponses()
    {
        await using var sp = BuildProvider();

        var sender = sp.GetRequiredService<ISender>();

        Assert.Equal("q=abc", (await sender.Send(new TestQuery { Q = "abc" })).Value);
        Assert.Equal([1, 2, 3], (await sender.Send(new TestForValuesQuery { Ids = [Guid.NewGuid()] })).Value!);

        var page = await sender.Send(new TestPaginatedQuery { PageStart = 2, PageSize = 2 });

        Assert.Equal([3, 4], page.Value!);
        Assert.Equal(10, page.TotalCount);
        Assert.Equal(2, page.PageNumber);
    }

    [Fact]
    public async Task TracingBehavior_ShouldStartActivityNamedAfterRequest()
    {
        var started = new ConcurrentQueue<string>();

        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == SourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStarted = activity => started.Enqueue(activity.OperationName)
        };

        ActivitySource.AddActivityListener(listener);

        await using var sp = BuildProvider();

        await sp.GetRequiredService<ISender>().Send(new TestQuery { Q = "x" });

        Assert.Contains(nameof(TestQuery), started);
    }

    [Fact]
    public async Task TracingBehavior_ShouldReturnNextResultWithoutListeners()
    {
        using var source = new ActivitySource("BiUM.Tests.Unobserved");
        var behavior = new TracingBehavior<TestQuery, ApiResponse<string>>(source);
        var expected = new ApiResponse<string>("ok");

        var result = await behavior.Handle(new TestQuery(), _ => Task.FromResult(expected), CancellationToken.None);

        Assert.Same(expected, result);
    }

    [Fact]
    public async Task LoggingBehaviour_ShouldLogRequestName()
    {
        var logger = new ListLogger<TestQuery>();
        var behaviour = new LoggingBehaviour<TestQuery>(logger);

        await behaviour.Process(new TestQuery { Q = "abc" }, CancellationToken.None);

        var entry = Assert.Single(logger.Entries);

        Assert.Equal(LogLevel.Information, entry.Level);
        Assert.StartsWith($"EA Request: {nameof(TestQuery)}", entry.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void BaseRequests_ShouldExposeExpectedResponseTypes()
    {
        Assert.True(typeof(IRequest<ApiResponse>).IsAssignableFrom(typeof(BaseCommandDto)));
        Assert.True(typeof(IRequest<ApiResponse<int>>).IsAssignableFrom(typeof(BaseCommandResponseDto<int>)));
        Assert.True(typeof(IRequest<ApiResponse<string>>).IsAssignableFrom(typeof(BaseQueryDto<string>)));
        Assert.True(typeof(IRequest<PaginatedApiResponse<int>>).IsAssignableFrom(typeof(BasePaginatedQueryDto<int>)));
        Assert.True(typeof(IRequest<ApiResponse<IList<int>>>).IsAssignableFrom(typeof(BaseForValuesQueryDto<int>)));
        Assert.True(typeof(BasePaginatedQueryDto<int>).IsAssignableFrom(typeof(BasePaginatedForValuesQueryDto<int>)));
        Assert.True(typeof(IBaseRequestHandler<TestQuery>).IsAssignableFrom(typeof(TestQueryHandler)));
    }

    private static ServiceProvider BuildProvider()
    {
        var services = new ServiceCollection();

        services.AddLogging();
        services.AddSingleton(new ActivitySource(SourceName));
        services.AddMediatR(config =>
        {
            config.RegisterServicesFromAssemblyContaining<MediatRBaseHandlersTests>();
            config.AddOpenBehavior(typeof(TracingBehavior<,>));
        });

        return services.BuildServiceProvider();
    }

    public sealed record TestCommand : BaseCommandDto
    {
        public string? Name { get; init; }
    }

    public sealed record TestValueCommand : BaseCommandResponseDto<int>;

    public sealed record TestQuery : BaseQueryDto<string>;

    public sealed record TestPaginatedQuery : BasePaginatedQueryDto<int>;

    public sealed record TestForValuesQuery : BaseForValuesQueryDto<int>;

    public sealed class TestCommandHandler : ICommandHandler<TestCommand>
    {
        public Task<ApiResponse> Handle(TestCommand command, CancellationToken cancellationToken)
        {
            var response = new ApiResponse();

            if (command.Name == "fail")
            {
                response.AddMessage(new ResponseMessage { Code = "failed", Message = command.Id.ToString()!, Severity = MessageSeverity.Error });
            }

            return Task.FromResult(response);
        }
    }

    public sealed class TestValueCommandHandler : ICommandResponseHandler<TestValueCommand, int>
    {
        public Task<ApiResponse<int>> Handle(TestValueCommand command, CancellationToken cancellationToken)
        {
            return Task.FromResult(new ApiResponse<int>(command.Test ? 42 : 0));
        }
    }

    public sealed class TestQueryHandler : IQueryHandler<TestQuery, string>
    {
        public Task<ApiResponse<string>> Handle(TestQuery query, CancellationToken cancellationToken)
        {
            return Task.FromResult(new ApiResponse<string>($"q={query.Q}"));
        }
    }

    public sealed class TestPaginatedQueryHandler : IPaginatedQueryHandler<TestPaginatedQuery, int>
    {
        public Task<PaginatedApiResponse<int>> Handle(TestPaginatedQuery query, CancellationToken cancellationToken)
        {
            var items = Enumerable.Range(1, 10).Skip(query.PageStart ?? 0).Take(query.PageSize ?? 10).ToList();

            return Task.FromResult(new PaginatedApiResponse<int>(query, items, 10));
        }
    }

    public sealed class TestForValuesQueryHandler : IForValuesQueryHandler<TestForValuesQuery, int>
    {
        public Task<ApiResponse<IList<int>>> Handle(TestForValuesQuery query, CancellationToken cancellationToken)
        {
            return Task.FromResult(new ApiResponse<IList<int>>([1, 2, 3]));
        }
    }
}