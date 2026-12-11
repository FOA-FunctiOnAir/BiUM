using BiUM.Specialized.Database;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Xunit;

namespace BiUM.Tests.Database;

public sealed class DatabaseConnectionStringsTests
{
    private const string PostgresConnectionString = "Host=localhost;Database=app;Username=u;Password=p";
    private const string SqlServerConnectionString = "Server=localhost;Database=app;User Id=u;Password=p";

    [Fact]
    public void ForNpgsql_ShouldFillDefaultsWhenNotGiven()
    {
        var builder = new NpgsqlConnectionStringBuilder(DatabaseConnectionStrings.ForNpgsql(PostgresConnectionString, "BiApp.Parameters"));

        Assert.True(builder.Pooling);
        Assert.Equal(DatabaseConnectionStrings.DefaultMaxPoolSize, builder.MaxPoolSize);
        Assert.Equal(30, builder.MaxPoolSize);
        Assert.Equal(DatabaseConnectionStrings.DefaultKeepAliveSeconds, builder.KeepAlive);
        Assert.Equal(30, builder.KeepAlive);
        Assert.Equal("BiApp.Parameters", builder.ApplicationName);
        Assert.Equal("localhost", builder.Host);
        Assert.Equal("app", builder.Database);
    }

    [Fact]
    public void ForNpgsql_ShouldUseGivenDefaultMaxPoolSize()
    {
        var builder = new NpgsqlConnectionStringBuilder(DatabaseConnectionStrings.ForNpgsql(PostgresConnectionString, "BiApp.Parameters", defaultMaxPoolSize: 7));

        Assert.Equal(7, builder.MaxPoolSize);
    }

    [Theory]
    [InlineData("Maximum Pool Size=80")]
    [InlineData("MaxPoolSize=80")]
    [InlineData("maximum pool size=80")]
    public void ForNpgsql_ShouldKeepMaxPoolSizeFromConnectionString(string setting)
    {
        var builder = new NpgsqlConnectionStringBuilder(DatabaseConnectionStrings.ForNpgsql($"{PostgresConnectionString};{setting}", "BiApp.Parameters"));

        Assert.Equal(80, builder.MaxPoolSize);
    }

    [Fact]
    public void ForNpgsql_ShouldKeepGivenKeepAliveApplicationNameAndPooling()
    {
        var builder = new NpgsqlConnectionStringBuilder(DatabaseConnectionStrings.ForNpgsql($"{PostgresConnectionString};Keepalive=5;Application Name=Custom;Pooling=false", "BiApp.Parameters"));

        Assert.Equal(5, builder.KeepAlive);
        Assert.Equal("Custom", builder.ApplicationName);
        Assert.False(builder.Pooling);
        Assert.Equal(30, builder.MaxPoolSize);
    }

    [Fact]
    public void ForNpgsql_ShouldKeepZeroKeepAliveWhenExplicitlyGiven()
    {
        var builder = new NpgsqlConnectionStringBuilder(DatabaseConnectionStrings.ForNpgsql($"{PostgresConnectionString};Keepalive=0", "BiApp.Parameters"));

        Assert.Equal(0, builder.KeepAlive);
    }

    [Fact]
    public void ForNpgsql_ShouldTruncateApplicationNameTo63Characters()
    {
        var longName = "BiApp." + new string('x', 100);

        var builder = new NpgsqlConnectionStringBuilder(DatabaseConnectionStrings.ForNpgsql(PostgresConnectionString, longName));

        Assert.Equal(63, builder.ApplicationName!.Length);
        Assert.Equal(longName[..63], builder.ApplicationName);
    }

    [Fact]
    public void ForSqlServer_ShouldSetApplicationNameOnlyWhenMissing()
    {
        var filled = new SqlConnectionStringBuilder(DatabaseConnectionStrings.ForSqlServer(SqlServerConnectionString, "BiApp.Sales"));
        var kept = new SqlConnectionStringBuilder(DatabaseConnectionStrings.ForSqlServer($"{SqlServerConnectionString};Application Name=Custom", "BiApp.Sales"));
        var keptSynonym = new SqlConnectionStringBuilder(DatabaseConnectionStrings.ForSqlServer($"{SqlServerConnectionString};App=Short", "BiApp.Sales"));

        Assert.Equal("BiApp.Sales", filled.ApplicationName);
        Assert.Equal("Custom", kept.ApplicationName);
        Assert.Equal("Short", keptSynonym.ApplicationName);
    }

    [Fact]
    public void ForSqlServer_ShouldSetMaxPoolSizeOnlyWhenDefaultIsPassedAndNotGiven()
    {
        var untouched = new SqlConnectionStringBuilder(DatabaseConnectionStrings.ForSqlServer(SqlServerConnectionString, "BiApp.Sales"));
        var filled = new SqlConnectionStringBuilder(DatabaseConnectionStrings.ForSqlServer(SqlServerConnectionString, "BiApp.Sales", defaultMaxPoolSize: 25));
        var kept = new SqlConnectionStringBuilder(DatabaseConnectionStrings.ForSqlServer($"{SqlServerConnectionString};Max Pool Size=60", "BiApp.Sales", defaultMaxPoolSize: 25));

        Assert.Equal(new SqlConnectionStringBuilder().MaxPoolSize, untouched.MaxPoolSize);
        Assert.Equal(25, filled.MaxPoolSize);
        Assert.Equal(60, kept.MaxPoolSize);
    }

    [Fact]
    public void ForSqlServer_ShouldTruncateApplicationNameTo128Characters()
    {
        var longName = new string('y', 200);

        var builder = new SqlConnectionStringBuilder(DatabaseConnectionStrings.ForSqlServer(SqlServerConnectionString, longName));

        Assert.Equal(128, builder.ApplicationName.Length);
    }

    [Theory]
    [InlineData("Parameters", null, "BiApp.Parameters")]
    [InlineData("Energy.Tracking", ".Lock", "BiApp.Energy.Tracking.Lock")]
    [InlineData(null, null, "BiApp.Unknown")]
    [InlineData("  ", ".Bolt", "BiApp.Unknown.Bolt")]
    public void GetApplicationName_ShouldUseDomainOrUnknownAndSuffix(string? domain, string? suffix, string expected)
    {
        Assert.Equal(expected, DatabaseConnectionStrings.GetApplicationName(domain, suffix));
    }

    [Fact]
    public void GetApplicationName_ShouldReadDomainFromConfiguration()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["BiAppOptions:Domain"] = "Customers" })
            .Build();

        Assert.Equal("BiApp.Customers", DatabaseConnectionStrings.GetApplicationName(configuration));
        Assert.Equal("BiApp.Customers.Bolt", DatabaseConnectionStrings.GetApplicationName(configuration, ".Bolt"));
        Assert.Equal("BiApp.Unknown", DatabaseConnectionStrings.GetApplicationName(new ConfigurationBuilder().Build()));
    }
}