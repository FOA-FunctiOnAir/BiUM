using BiUM.Core.Common.Configs;
using BiUM.Specialized.Database;
using BiUM.Tests.Helpers;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using Xunit;

namespace BiUM.Tests.Infrastructure;

public sealed class HealthCheckRegistrationTests
{
    [Fact]
    public void AddBiUMRabbitMqClients_ShouldRegisterRabbitMqCheckOnlyForReadiness()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [$"{RabbitMqOptions.Name}:{RabbitMqOptions.DefaultClientKey}:{nameof(RabbitMqOptions.Enable)}"] = "true",
                [$"{RabbitMqOptions.Name}:{RabbitMqOptions.DefaultClientKey}:{nameof(RabbitMqOptions.Hostname)}"] = "localhost"
            })
            .Build();
        var services = new ServiceCollection();

        services.AddOptions();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddBiUMRabbitMqClients(configuration);
        services.AddBiUMRabbitMqClients(configuration);

        var registration = Assert.Single(GetRegistrations(services), r => r.Name == "rabbitmq");

        Assert.Equal(["ready"], registration.Tags);
        Assert.DoesNotContain("live", registration.Tags);
    }

    [Fact]
    public void AddDatabase_ShouldRegisterDbContextCheckOnlyForReadiness()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Databases:Default:Type"] = DatabaseTypes.InMemory
            })
            .Build();
        var services = new ServiceCollection();

        services.AddDatabase<TestBiDbContext, TestDbContextInitialiser>(configuration);

        var registration = Assert.Single(GetRegistrations(services), r => r.Name == nameof(TestBiDbContext));

        Assert.Equal(["ready"], registration.Tags);
    }

    [Theory]
    [InlineData(DatabaseTypes.PostgreSQL, "Host=localhost;Database=app")]
    [InlineData(DatabaseTypes.MSSQL, "Server=localhost;Database=app")]
    public void AddDatabase_ShouldRegisterReadinessCheckForRelationalProviders(string type, string connectionString)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Databases:Default:Type"] = type,
                ["Databases:Default:ConnectionString"] = connectionString
            })
            .Build();
        var services = new ServiceCollection();

        services.AddDatabase<TestBiDbContext, TestDbContextInitialiser>(configuration);

        Assert.Equal(["ready"], Assert.Single(GetRegistrations(services), r => r.Name == nameof(TestBiDbContext)).Tags);
        Assert.Contains(services, d => d.ServiceType == typeof(IDbContextInitialiser) && d.ImplementationType == typeof(TestDbContextInitialiser));
    }

    private static IReadOnlyList<HealthCheckRegistration> GetRegistrations(IServiceCollection services)
    {
        using var provider = services.BuildServiceProvider();

        return [.. provider.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value.Registrations];
    }

    private sealed class TestDbContextInitialiser : IDbContextInitialiser
    {
        public Task InitialiseAsync(CancellationToken cancellationToken = default)
        {
            return Task.CompletedTask;
        }

        public Task SeedAsync(CancellationToken cancellationToken = default)
        {
            return Task.CompletedTask;
        }
    }
}