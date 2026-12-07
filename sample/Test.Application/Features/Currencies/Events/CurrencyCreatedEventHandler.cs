using BiUM.Core.MessageBroker.EntityEvents;
using Microsoft.Extensions.Logging;
using System.Threading;
using System.Threading.Tasks;

namespace BiApp.Test.Application.Features.Currencies.Events;

[EntityEventSource("test", "Currency")]
public class CurrencyEventModel
{
    public string Name { get; set; } = string.Empty;

    public string Code { get; set; } = string.Empty;
}

public class CurrencyCreatedEventHandler : IEntityCreatedHandler<CurrencyEventModel>
{
    private readonly ILogger<CurrencyCreatedEventHandler> _logger;

    public CurrencyCreatedEventHandler(ILogger<CurrencyCreatedEventHandler> logger)
    {
        _logger = logger;
    }

    public Task CreatedAsync(EntityEventContext<CurrencyEventModel> context, CancellationToken cancellationToken)
    {
        _logger.LogWarning("Currency created event triggered for {Name}", context.Data.Name);

        return Task.CompletedTask;
    }
}