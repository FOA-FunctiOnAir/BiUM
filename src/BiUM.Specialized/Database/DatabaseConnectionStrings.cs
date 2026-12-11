using BiUM.Core.Common.Configs;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Npgsql;
using System.Data.Common;
using System.Linq;

namespace BiUM.Specialized.Database;

public static class DatabaseConnectionStrings
{
    public const int DefaultMaxPoolSize = 30;
    public const int DefaultKeepAliveSeconds = 30;

    private const int PostgreSqlApplicationNameMaxLength = 63;
    private const int SqlServerApplicationNameMaxLength = 128;

    private static readonly string[] PoolingKeys = ["Pooling"];
    private static readonly string[] MaxPoolSizeKeys = ["Maximum Pool Size", "Max Pool Size", "MaxPoolSize"];
    private static readonly string[] KeepAliveKeys = ["Keepalive", "Keep Alive"];
    private static readonly string[] ApplicationNameKeys = ["Application Name", "ApplicationName", "App"];

    public static string GetApplicationName(IConfiguration configuration, string? suffix = null)
    {
        var domain = configuration.GetSection(BiAppOptions.Name)[nameof(BiAppOptions.Domain)];

        return GetApplicationName(domain, suffix);
    }

    public static string GetApplicationName(string? domain, string? suffix = null)
    {
        return $"BiApp.{(string.IsNullOrWhiteSpace(domain) ? "Unknown" : domain)}{suffix}";
    }

    public static string ForNpgsql(string connectionString, string applicationName, int defaultMaxPoolSize = DefaultMaxPoolSize)
    {
        var given = Parse(connectionString);
        var builder = new NpgsqlConnectionStringBuilder(connectionString);

        if (!HasAny(given, PoolingKeys))
        {
            builder.Pooling = true;
        }

        if (!HasAny(given, MaxPoolSizeKeys))
        {
            builder.MaxPoolSize = defaultMaxPoolSize;
        }

        if (!HasAny(given, KeepAliveKeys))
        {
            builder.KeepAlive = DefaultKeepAliveSeconds;
        }

        if (!HasAny(given, ApplicationNameKeys))
        {
            builder.ApplicationName = Truncate(applicationName, PostgreSqlApplicationNameMaxLength);
        }

        return builder.ConnectionString;
    }

    public static string ForSqlServer(string connectionString, string applicationName, int? defaultMaxPoolSize = null)
    {
        var given = Parse(connectionString);
        var builder = new SqlConnectionStringBuilder(connectionString);

        if (defaultMaxPoolSize is int maxPoolSize && !HasAny(given, MaxPoolSizeKeys))
        {
            builder.MaxPoolSize = maxPoolSize;
        }

        if (!HasAny(given, ApplicationNameKeys))
        {
            builder.ApplicationName = Truncate(applicationName, SqlServerApplicationNameMaxLength);
        }

        return builder.ConnectionString;
    }

    private static DbConnectionStringBuilder Parse(string connectionString)
    {
        return new DbConnectionStringBuilder { ConnectionString = connectionString };
    }

    private static bool HasAny(DbConnectionStringBuilder builder, string[] keys)
    {
        return keys.Any(builder.ContainsKey);
    }

    private static string Truncate(string value, int maxLength)
    {
        return value.Length <= maxLength ? value : value[..maxLength];
    }
}