using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Core.MessageBroker;

public interface IBatchEventHandler<TEvent> where TEvent : IBaseEvent
{
    Task HandleAsync(IReadOnlyList<EventEnvelope<TEvent>> events, CancellationToken cancellationToken = default);
}