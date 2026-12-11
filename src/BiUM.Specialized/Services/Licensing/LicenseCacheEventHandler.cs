using BiUM.Core.MessageBroker;
using BiUM.Core.MessageBroker.Events;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Specialized.Services.Licensing;

public sealed class LicenseCacheEventHandler :
    IEventHandler<LicenseChangedEvent>,
    IEventHandler<LicenseStatusChangedEvent>,
    IEventHandler<LicenseCatalogChangedEvent>
{
    private readonly LicenseEntitlementStore? _store;

    public LicenseCacheEventHandler(IServiceProvider serviceProvider)
    {
        _store = serviceProvider.GetService<LicenseEntitlementStore>();
    }

    public Task HandleAsync(LicenseChangedEvent @event, CancellationToken cancellationToken = default)
    {
        return _store?.InvalidateHolderAsync(@event.HolderId) ?? Task.CompletedTask;
    }

    public Task HandleAsync(LicenseStatusChangedEvent @event, CancellationToken cancellationToken = default)
    {
        return _store?.InvalidateHolderAsync(@event.HolderId) ?? Task.CompletedTask;
    }

    public Task HandleAsync(LicenseCatalogChangedEvent @event, CancellationToken cancellationToken = default)
    {
        return _store?.InvalidateCatalogAsync() ?? Task.CompletedTask;
    }
}