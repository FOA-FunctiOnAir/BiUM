using BiUM.Core.Caching.Redis;
using BiUM.Core.Common.Configs;
using BiUM.Core.Extensions;
using BiUM.Core.Locking;
using BiUM.Infrastructure.Services.Locking;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System;

namespace BiUM.Specialized.Services.Locking;

public static class DistributedLockFactory
{
    public static IDistributedLock Create(IServiceProvider serviceProvider)
    {
        var biAppOptions = serviceProvider.GetRequiredService<IOptions<BiAppOptions>>().Value;
        var isService = serviceProvider.GetService<IServiceProviderIsService>();

        if (isService?.IsService(typeof(IRedisClient)) is true)
        {
            return new RedisDistributedLock(
                serviceProvider.GetRequiredService<IRedisClient>,
                biAppOptions,
                serviceProvider.GetRequiredService<ILogger<RedisDistributedLock>>());
        }

        var databaseOptions = serviceProvider.GetRequiredService<IConfiguration>().GetDatabaseOptions();

        if (databaseOptions.Type is (DatabaseTypes.PostgreSQL or DatabaseTypes.MSSQL) && !string.IsNullOrWhiteSpace(databaseOptions.ConnectionString))
        {
            return new DatabaseDistributedLock(
                databaseOptions,
                biAppOptions,
                serviceProvider.GetRequiredService<ILogger<DatabaseDistributedLock>>());
        }

        return new InProcessDistributedLock(biAppOptions);
    }
}