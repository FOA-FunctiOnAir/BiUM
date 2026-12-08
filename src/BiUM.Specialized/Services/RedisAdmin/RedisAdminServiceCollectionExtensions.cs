using BiUM.Specialized.Services.RedisAdmin;
using System;

namespace Microsoft.Extensions.DependencyInjection;

public static class RedisAdminServiceCollectionExtensions
{
    public static IServiceCollection AddBiUMRedisAdmin(this IServiceCollection services, Action<RedisAdminOptions>? configure = null)
    {
        services.Configure<RedisAdminOptions>(options =>
        {
            options.Enabled = true;

            configure?.Invoke(options);
        });

        return services;
    }
}