using BiUM.Core.Licensing;
using BiUM.Specialized.Database;
using BiUM.Specialized.Services.Licensing;
using Microsoft.Extensions.DependencyInjection.Extensions;
using System;
using System.Linq.Expressions;

namespace Microsoft.Extensions.DependencyInjection;

public static class LicenseServiceCollectionExtensions
{
    public static IServiceCollection AddBiUMLicensing(this IServiceCollection services)
    {
        services.AddMemoryCache();

        services.TryAddSingleton<LicenseEntitlementStore>();
        services.TryAddScoped<ILicenseEntitlementSource, HttpLicenseEntitlementSource>();
        services.TryAddScoped<LicenseExceededReporter>();
        services.TryAddScoped<ILicenseService, LicenseService>();
        services.TryAddScoped<ILicenseUsageService, LicenseUsageService>();
        services.TryAddScoped<LicenseCapacityLockScope>();
        services.TryAddScoped<LicenseCapacityEnforcer>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBiUMTranslationSeedSource, LicenseTranslationSeedData>());

        return services;
    }

    public static IServiceCollection AddLicenseCapacity<TEntity>(
        this IServiceCollection services,
        string featureCode,
        Expression<Func<TEntity, bool>> filter,
        Expression<Func<TEntity, Guid>>? holder = null,
        CapacityExceededBehavior onExceeded = CapacityExceededBehavior.Reject)
        where TEntity : class
    {
        services.AddSingleton<LicenseCapacityRegistration>(new LicenseCapacityRegistration<TEntity>(featureCode, filter, holder, onExceeded));

        return services.AddBiUMLicensing();
    }
}