using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace BiUM.Infrastructure.Services.MessageBroker.RabbitMQ;

public static class RabbitMQServiceCollectionExtensions
{
    public static IServiceCollection AddRabbitMQEventHandlers(this IServiceCollection services)
    {
        foreach (var handler in RabbitMQUtils.GetAllHandlers())
        {
            services.AddScoped(handler.Interface, handler.Implementation);
        }

        foreach (var subscription in RabbitMQUtils.GetAllEntityEventSubscriptions())
        {
            services.TryAddScoped(subscription.HandlerImplementationType);
        }

        return services;
    }
}