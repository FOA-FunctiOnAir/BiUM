using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using System;
using System.Threading.Tasks;

namespace BiUM.Infrastructure.Services.MessageBroker.RabbitMQ;

internal sealed class RabbitMQConsumerSession : IAsyncDisposable
{
    private readonly RabbitMQBatchBuffer? _batch;

    private bool _disposed;

    public RabbitMQConsumerSession(IChannel channel, AsyncEventingBasicConsumer consumer, RabbitMQBatchBuffer? batch)
    {
        Channel = channel;
        Consumer = consumer;
        _batch = batch;
    }

    public IChannel Channel { get; }

    public AsyncEventingBasicConsumer Consumer { get; }

    public bool IsActive => !_disposed && Channel.IsOpen && Consumer.IsRunning;

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        if (_batch is not null)
        {
            await _batch.DisposeAsync();
        }

        try
        {
            if (Channel.IsOpen)
            {
                await Channel.CloseAsync();
            }

            await Channel.DisposeAsync();
        }
        catch
        {
        }
    }
}