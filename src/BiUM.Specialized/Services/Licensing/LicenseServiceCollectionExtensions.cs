using BiUM.Core.Licensing;
using BiUM.Specialized.Database;
using BiUM.Specialized.Services.Licensing;
using Microsoft.Extensions.DependencyInjection.Extensions;
using System;
using System.Linq;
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
        var registration = new LicenseCapacityRegistration<TEntity>(featureCode, filter, holder, onExceeded);

        EnsureSingleCapacityKind<LicenseCapacitySumRegistration>(services, featureCode, r => r.FeatureCode);

        services.AddSingleton<LicenseCapacityRegistration>(registration);

        return services.AddBiUMLicensing();
    }

    public static IServiceCollection AddLicenseCapacitySum<TEntity>(
        this IServiceCollection services,
        string featureCode,
        Expression<Func<TEntity, bool>> filter,
        Expression<Func<TEntity, decimal>> value,
        Expression<Func<TEntity, Guid>>? holder = null,
        CapacityExceededBehavior onExceeded = CapacityExceededBehavior.Reject)
        where TEntity : class
    {
        var registration = new LicenseCapacitySumRegistration<TEntity>(featureCode, filter, value, holder, onExceeded);

        EnsureSingleCapacityKind<LicenseCapacityRegistration>(services, featureCode, r => r.FeatureCode);

        services.AddSingleton<LicenseCapacitySumRegistration>(registration);

        return services.AddBiUMLicensing();
    }

    private static void EnsureSingleCapacityKind<TOther>(IServiceCollection services, string featureCode, Func<TOther, string> getFeatureCode)
        where TOther : class
    {
        var conflict = services.Any(d =>
            d.ServiceType == typeof(TOther)
            && !d.IsKeyedService
            && d.ImplementationInstance is TOther other
            && string.Equals(getFeatureCode(other), featureCode, StringComparison.OrdinalIgnoreCase));

        if (conflict)
        {
            throw new ArgumentException($"Licence capacity {featureCode} cannot be registered both as a count and as a sum.", nameof(featureCode));
        }
    }
}