using BiUM.Core.Common.Exceptions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BiUM.Tests.Bolt;

public sealed class BoltConfigurationTests
{
    [Fact]
    public void AddBolt_WithoutSection_ShouldNameTheMissingSection()
    {
        var exception = Assert.Throws<ApplicationStartupException>(() => AddServices([]));

        Assert.Contains("'BoltOptions' is missing", exception.Message);
        Assert.Contains("ConnectionString", exception.Message);
    }

    [Fact]
    public void AddBolt_EnabledWithoutConnectionString_ShouldNameTheMissingSetting()
    {
        var exception = Assert.Throws<ApplicationStartupException>(() => AddServices(new Dictionary<string, string?>
        {
            ["BoltOptions:Enable"] = "true",
            ["BoltOptions:Branch"] = "Development",
            ["BoltOptions:DatabaseName"] = "test"
        }));

        Assert.Contains("'BoltOptions:ConnectionString' is empty", exception.Message);
    }

    private static void AddServices(Dictionary<string, string?> settings)
    {
        settings["Databases:Default:Type"] = "InMemory";

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();

        new ServiceCollection().AddDomainInfrastructureServices(configuration);
    }
}