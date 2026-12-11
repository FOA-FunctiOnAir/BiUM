using BiUM.Core.Common.Configs;
using BiUM.Core.Database.Native;
using BiUM.Core.Extensions;
using BiUM.Specialized.Database;
using BiUM.Specialized.Database.Native;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Npgsql;
using System;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

namespace Microsoft.Extensions.DependencyInjection;

public static class NativeDatabaseServiceCollectionExtensions
{
    public static IServiceCollection AddBiUMNativeDatabase(
        this IServiceCollection services,
        IConfiguration configuration,
        string name,
        params Assembly[] migrationAssemblies)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        if (services.Any(descriptor => descriptor.IsKeyedService && Equals(descriptor.ServiceKey, name) && descriptor.ServiceType == typeof(INativeDatabase)))
        {
            return services;
        }

        var databaseType = GetSupportedDatabaseType(configuration, name);
        var connectionString = BuildConnectionString(configuration, name, databaseType, 100, false);

        AddNativeDataSource(services, name, databaseType, connectionString, false);

        services.AddSingleton(new NativeDatabaseRegistration(name, databaseType, connectionString));

        if (!services.Any(descriptor => descriptor.ServiceType == typeof(NativeDatabaseInitialiser)))
        {
            services.AddSingleton<NativeDatabaseInitialiser>();
        }

        foreach (var migrationType in migrationAssemblies
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => type is { IsAbstract: false, IsInterface: false } && typeof(NativeSchemaMigration).IsAssignableFrom(type)))
        {
            var migration = (NativeSchemaMigration)Activator.CreateInstance(migrationType)!;

            if (string.Equals(migration.Database, name, StringComparison.OrdinalIgnoreCase))
            {
                services.AddSingleton(migration);
            }
        }

        services.AddHealthChecks().Add(new Diagnostics.HealthChecks.HealthCheckRegistration(
            $"native-database-{name.ToLowerInvariant()}",
            serviceProvider => new NativeDatabaseHealthCheck(serviceProvider.GetRequiredKeyedService<INativeDatabase>(name)),
            failureStatus: null,
            tags: ["ready"]));

        return services;
    }

    public static IServiceCollection AddBiUMReadOnlyNativeDatabase(
        this IServiceCollection services,
        IConfiguration configuration,
        string name,
        int maxPoolSize = 10)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        if (services.Any(descriptor => descriptor.IsKeyedService && Equals(descriptor.ServiceKey, name) && descriptor.ServiceType == typeof(INativeDatabase)))
        {
            return services;
        }

        var databaseType = GetSupportedDatabaseType(configuration, name);

        AddNativeDataSource(services, name, databaseType, BuildConnectionString(configuration, name, databaseType, maxPoolSize, true), true);

        return services;
    }

    private const string ReadOnlySessionOption = "-c default_transaction_read_only=on";

    private static string GetSupportedDatabaseType(IConfiguration configuration, string name)
    {
        var databaseType = configuration.GetDatabaseOptions(name).Type;

        if (databaseType is not (DatabaseTypes.PostgreSQL or DatabaseTypes.MSSQL))
        {
            throw new NotSupportedException($"Native database {name} supports only {DatabaseTypes.PostgreSQL} and {DatabaseTypes.MSSQL}; configured type is {databaseType}.");
        }

        return databaseType;
    }

    private static string BuildConnectionString(IConfiguration configuration, string name, string databaseType, int maxPoolSize, bool readOnly)
    {
        var applicationName = DatabaseConnectionStrings.GetApplicationName(configuration, $".Native.{name}");
        var connectionString = configuration.GetRequiredDatabaseConnectionString(name);

        if (databaseType == DatabaseTypes.MSSQL)
        {
            var sqlBuilder = new SqlConnectionStringBuilder(DatabaseConnectionStrings.ForSqlServer(connectionString, applicationName, maxPoolSize));

            if (readOnly)
            {
                sqlBuilder.ApplicationIntent = ApplicationIntent.ReadOnly;
            }

            return sqlBuilder.ConnectionString;
        }

        var npgsqlBuilder = new NpgsqlConnectionStringBuilder(DatabaseConnectionStrings.ForNpgsql(connectionString, applicationName, maxPoolSize));

        if (readOnly)
        {
            npgsqlBuilder.Options = string.IsNullOrWhiteSpace(npgsqlBuilder.Options)
                ? ReadOnlySessionOption
                : $"{npgsqlBuilder.Options} {ReadOnlySessionOption}";
        }

        return npgsqlBuilder.ConnectionString;
    }

    private static void AddNativeDataSource(IServiceCollection services, string name, string databaseType, string connectionString, bool readOnly)
    {
        if (databaseType == DatabaseTypes.MSSQL)
        {
            services.AddKeyedSingleton<INativeDatabase>(name, (serviceProvider, key) =>
                new SqlServerNativeDatabase(
                    (string)key!,
                    connectionString,
                    readOnly,
                    serviceProvider.GetRequiredService<ILogger<SqlServerNativeDatabase>>()));

            return;
        }

        services.AddKeyedSingleton(name, (serviceProvider, _) =>
            new NpgsqlDataSourceBuilder(connectionString)
                .UseLoggerFactory(serviceProvider.GetRequiredService<ILoggerFactory>())
                .Build());

        services.AddKeyedSingleton<INativeDatabase>(name, (serviceProvider, key) =>
            new NpgsqlNativeDatabase(
                (string)key!,
                serviceProvider.GetRequiredKeyedService<NpgsqlDataSource>(key),
                serviceProvider.GetRequiredService<ILogger<NpgsqlNativeDatabase>>()));
    }

    public static Task InitialiseNativeDatabases(this IServiceProvider serviceProvider, CancellationToken cancellationToken = default)
    {
        var initialiser = serviceProvider.GetService<NativeDatabaseInitialiser>();

        return initialiser is null ? Task.CompletedTask : initialiser.InitialiseAsync(cancellationToken);
    }
}