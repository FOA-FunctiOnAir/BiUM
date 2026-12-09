using BiUM.Specialized.Services.RedisAdmin;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace BiUM.Tests.Caching.Redis;

public sealed class RedisAdminOptionsTests
{
    [Fact]
    public void Redis_admin_is_enabled_by_default_without_registration()
    {
        using var provider = new ServiceCollection().AddOptions().BuildServiceProvider();

        provider.GetRequiredService<IOptions<RedisAdminOptions>>().Value.Enabled.Should().BeTrue();
    }

    [Fact]
    public void AddBiUMRedisAdmin_without_configure_keeps_admin_enabled()
    {
        using var provider = new ServiceCollection().AddBiUMRedisAdmin().BuildServiceProvider();

        provider.GetRequiredService<IOptions<RedisAdminOptions>>().Value.Enabled.Should().BeTrue();
    }

    [Fact]
    public void AddBiUMRedisAdmin_can_disable_admin()
    {
        using var provider = new ServiceCollection().AddBiUMRedisAdmin(options => options.Enabled = false).BuildServiceProvider();

        provider.GetRequiredService<IOptions<RedisAdminOptions>>().Value.Enabled.Should().BeFalse();
    }

    [Fact]
    public void AddBiUMRedisAdmin_can_add_protected_patterns()
    {
        using var provider = new ServiceCollection().AddBiUMRedisAdmin(options => options.ProtectedPatterns.Add("biapp:custom:*")).BuildServiceProvider();

        var options = provider.GetRequiredService<IOptions<RedisAdminOptions>>().Value;

        options.Enabled.Should().BeTrue();
        options.ProtectedPatterns.Should().Contain(["biapp:custom:*", "bium:lock:*"]);
    }
}