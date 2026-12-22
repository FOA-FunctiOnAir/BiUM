using BiUM.Contract.Models.Api;
using BiUM.Core.MessageBroker;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Specialized.Services.DynamicApi;

public sealed class DynamicApiEvents : IDynamicApiEvents
{
    private readonly IDynamicApiEventPublisher _eventPublisher;

    public DynamicApiEvents(IDynamicApiEventPublisher eventPublisher)
    {
        _eventPublisher = eventPublisher;
    }

    public Task<ApiResponse> PublishAsync(Guid eventId, CancellationToken cancellationToken = default) =>
        PublishAfterCommitAsync(() => _eventPublisher.PublishAsync(eventId, CancellationToken.None), cancellationToken);

    public Task<ApiResponse> PublishAsync(string eventCode, CancellationToken cancellationToken = default) =>
        PublishAfterCommitAsync(() => _eventPublisher.PublishAsync(eventCode, CancellationToken.None), cancellationToken);

    private static async Task<ApiResponse> PublishAfterCommitAsync(Func<Task<ApiResponse>> publish, CancellationToken cancellationToken)
    {
        if (AfterCommitEventScope.Current is null)
        {
            cancellationToken.ThrowIfCancellationRequested();

            return await publish();
        }

        await AfterCommitEventScope.RunAfterCommitAsync(publish);

        return new ApiResponse();
    }
}