using BiUM.Core.Compensation;
using BiUM.Specialized.Services.Compensation;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Microsoft.Extensions.DependencyInjection;

public static class CompensationCommitHookServiceCollectionExtensions
{
    public static IServiceCollection AddCompensationCommitHook<TEntity, THook>(this IServiceCollection services)
        where TEntity : class
        where THook : class, ICompensationCommitHook<TEntity>
    {
        services.TryAddEnumerable(ServiceDescriptor.Scoped<ICompensationCommitHook<TEntity>, THook>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<ICompensationCommitHookDispatcher, CompensationCommitHookDispatcher<TEntity>>());

        return services;
    }
}