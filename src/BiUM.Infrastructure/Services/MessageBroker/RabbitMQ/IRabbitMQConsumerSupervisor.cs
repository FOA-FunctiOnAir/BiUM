using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Infrastructure.Services.MessageBroker.RabbitMQ;

internal interface IRabbitMQConsumerSupervisor
{
    Task EnsureConsumersAsync(CancellationToken cancellationToken);

    RabbitMQConsumerHealth GetConsumerHealth();
}