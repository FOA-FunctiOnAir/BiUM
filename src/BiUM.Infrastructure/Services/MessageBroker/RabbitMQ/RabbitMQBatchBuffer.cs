using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Infrastructure.Services.MessageBroker.RabbitMQ;

internal sealed class RabbitMQBatchBuffer : IAsyncDisposable
{
    private readonly int _batchSize;
    private readonly Func<IReadOnlyList<RabbitMQBatchItem>, CancellationToken, Task> _flushAsync;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly CancellationTokenSource _lifetime = new();

    private List<RabbitMQBatchItem> _items = [];
    private Task? _timerTask;
    private bool _disposed;

    public RabbitMQBatchBuffer(int batchSize, Func<IReadOnlyList<RabbitMQBatchItem>, CancellationToken, Task> flushAsync)
    {
        _batchSize = Math.Max(1, batchSize);
        _flushAsync = flushAsync;
    }

    public int Count => _items.Count;

    public async Task AddAsync(RabbitMQBatchItem item, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);

        try
        {
            if (_disposed)
            {
                return;
            }

            _items.Add(item);

            if (_items.Count >= _batchSize)
            {
                await FlushCoreAsync(cancellationToken);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task FlushAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);

        try
        {
            if (_disposed)
            {
                return;
            }

            await FlushCoreAsync(cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    public void StartTimer(TimeSpan window, Action<Exception> onError)
    {
        if (_timerTask is not null)
        {
            return;
        }

        var token = _lifetime.Token;

        _timerTask = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(window > TimeSpan.Zero ? window : TimeSpan.FromSeconds(1));

            try
            {
                while (await timer.WaitForNextTickAsync(token))
                {
                    try
                    {
                        await FlushAsync(token);
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested)
                    {
                        return;
                    }
                    catch (Exception ex)
                    {
                        onError(ex);
                    }
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
            }
        });
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        await _lifetime.CancelAsync();

        if (_timerTask is not null)
        {
            try
            {
                await _timerTask;
            }
            catch
            {
            }
        }

        _items = [];

        _lifetime.Dispose();
    }

    private async Task FlushCoreAsync(CancellationToken cancellationToken)
    {
        if (_items.Count == 0)
        {
            return;
        }

        var items = _items;

        _items = [];

        await _flushAsync(items, cancellationToken);
    }
}