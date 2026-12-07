using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Core.MessageBroker.EntityEvents;

public interface IEntityCreatedHandler<TModel>
    where TModel : class, new()
{
    Task CreatedAsync(EntityEventContext<TModel> context, CancellationToken cancellationToken);
}

public interface IEntityUpdatedHandler<TModel>
    where TModel : class, new()
{
    Task UpdatedAsync(EntityEventContext<TModel> context, CancellationToken cancellationToken);
}

public interface IEntityDeletedHandler<TModel>
    where TModel : class, new()
{
    Task DeletedAsync(EntityEventContext<TModel> context, CancellationToken cancellationToken);
}

public interface IEntityEventHandler<TModel> : IEntityCreatedHandler<TModel>, IEntityUpdatedHandler<TModel>, IEntityDeletedHandler<TModel>
    where TModel : class, new()
{
}