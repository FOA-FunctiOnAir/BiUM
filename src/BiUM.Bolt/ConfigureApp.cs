using BiUM.Bolt.Database;
using BiUM.Core.Common.Configs;
using BiUM.Core.Locking;
using Microsoft.Extensions.Options;
using System;
using System.Threading.Tasks;

namespace Microsoft.Extensions.DependencyInjection;

public static partial class ConfigureApp
{
    public static async Task SyncBolt(this IServiceProvider serviceProvider)
    {
        var boltOptions = serviceProvider.GetRequiredService<IOptions<BoltOptions>>();

        if (!boltOptions.Value.CanWrite)
        {
            return;
        }

        var initialiser = serviceProvider.GetRequiredService<IBoltDbContextInitialiser>();

        await serviceProvider.GetService<IDistributedLock>().RunExclusiveAsync(
            StartupLocks.Bolt,
            StartupLocks.Timeout,
            async () =>
            {
                await initialiser.InitialiseAsync();

                await initialiser.SeedAsync();
            });
    }
}