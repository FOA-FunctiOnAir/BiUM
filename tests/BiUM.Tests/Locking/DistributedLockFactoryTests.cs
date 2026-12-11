using BiUM.Core.Caching.Redis;
using BiUM.Core.Common.Configs;
using BiUM.Core.Constants;
using BiUM.Infrastructure.Services.Locking;
using BiUM.Specialized.Services.Locking;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace BiUM.Tests.Locking;

public sealed class DistributedLockFactoryTests
{
    [Fact]
    public void Create_ShouldPreferRedisWhenRedisClientIsRegistered()
    {
        var services = CreateServices(DatabaseTypes.PostgreSQL, "Host=localhost;Database=x");

        services.AddSingleton(Mock.Of<IRedisClient>());

        using var provider = services.BuildServiceProvider();

        Assert.IsType<RedisDistributedLock>(DistributedLockFactory.Create(provider));
    }

    [Theory]
    [InlineData(DatabaseTypes.PostgreSQL, "Host=localhost;Database=x")]
    [InlineData(DatabaseTypes.MSSQL, "Server=localhost;Database=x")]
    public void Create_ShouldUseDatabaseLockForRelationalDatabasesWithoutRedis(string type, string connectionString)
    {
        using var provider = CreateServices(type, connectionString).BuildServiceProvider();

        Assert.IsType<DatabaseDistributedLock>(DistributedLockFactory.Create(provider));
    }

    [Theory]
    [InlineData(DatabaseTypes.PostgreSQL, null)]
    [InlineData(DatabaseTypes.MSSQL, "  ")]
    [InlineData(DatabaseTypes.InMemory, "ignored")]
    [InlineData("SQLite", "Data Source=x.db")]
    public void Create_ShouldFallBackToInProcessLock(string type, string? connectionString)
    {
        using var provider = CreateServices(type, connectionString).BuildServiceProvider();

        Assert.IsType<InProcessDistributedLock>(DistributedLockFactory.Create(provider));
    }

    [Fact]
    public void Create_ShouldFallBackToInProcessLockWithoutDatabaseSection()
    {
        var services = new ServiceCollection();

        services.AddLogging();
        services.AddSingleton(Options.Create(new BiAppOptions { Environment = BiAppEnvironments.Development, Domain = "Tests" }));
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());

        using var provider = services.BuildServiceProvider();

        Assert.IsType<InProcessDistributedLock>(DistributedLockFactory.Create(provider));
    }

    private static ServiceCollection CreateServices(string type, string? connectionString)
    {
        var services = new ServiceCollection();

        services.AddLogging();
        services.AddSingleton(Options.Create(new BiAppOptions { Environment = BiAppEnvironments.Development, Domain = "Tests" }));
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Databases:Default:Type"] = type,
                ["Databases:Default:ConnectionString"] = connectionString
            })
            .Build());

        return services;
    }
}