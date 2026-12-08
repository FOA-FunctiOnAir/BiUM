using BiUM.Core.Caching.Redis;
using FluentAssertions;
using Xunit;

namespace BiUM.Tests.Caching.Redis;

public sealed class RedisKeyPatternTests
{
    [Theory]
    [InlineData("Configuration", "biapp:configuration:")]
    [InlineData("EnergyTracking", "biapp:energytracking:")]
    [InlineData("Energy.Tracking", "biapp:energytracking:")]
    [InlineData("DeviceCallGuard", "biapp:devicecallguard:")]
    [InlineData("HumanResources.Absence", "biapp:humanresourcesabsence:")]
    public void DomainPrefix_ShouldRemoveDotsAndLowercase(string domain, string expected)
    {
        RedisKeyPattern.DomainPrefix(domain).Should().Be(expected);
    }

    [Theory]
    [InlineData("biapp:authentication:revoked-login:123", "biapp:authentication:revoked-login:*", true)]
    [InlineData("biapp:authentication:me:123", "biapp:authentication:revoked-login:*", false)]
    [InlineData("bium:lock:bolt-equalize", "bium:lock:*", true)]
    [InlineData("biapp:a.b:c", "biapp:a?b:*", true)]
    [InlineData("biapp:a(b):c", "biapp:a(b):c", true)]
    [InlineData("biapp:configuration", "biapp:configuration:*", false)]
    public void IsMatch_ShouldFollowRedisGlob(string key, string pattern, bool expected)
    {
        RedisKeyPattern.IsMatch(key, pattern).Should().Be(expected);
    }
}