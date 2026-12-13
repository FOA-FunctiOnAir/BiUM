using BiUM.Infrastructure.Services.Caching.Redis;
using FluentAssertions;
using StackExchange.Redis;
using System;
using System.Text.Json;
using Xunit;

namespace BiUM.Tests.Caching.Redis;

public class RedisValueExtensionsTests
{
    [Theory]
    [InlineData("token")]
    [InlineData("a+b/c==")]
    [InlineData("<?xml version=\"1.0\"?>\n<url>ğüşıöç</url>")]
    [InlineData("\"quoted\"")]
    [InlineData("123")]
    [InlineData("")]
    public void StringValue_ShouldBeReadAsItWasWritten(string value)
    {
        Read<string>(JsonSerializer.Serialize(value)).Should().Be(value);
    }

    [Theory]
    [InlineData("token")]
    [InlineData("123")]
    [InlineData("a\"b")]
    [InlineData("\"")]
    [InlineData("\"a\" and \"b\"")]
    [InlineData("\"a\\x\"")]
    public void RawStringValue_ShouldBeReturnedUnchanged(string value)
    {
        Read<string>(value).Should().Be(value);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BoolValue_ShouldBeReadAsItWasWritten(bool value)
    {
        Read<bool>(JsonSerializer.Serialize(value)).Should().Be(value);
        Read<bool?>(JsonSerializer.Serialize<bool?>(value)).Should().Be(value);
    }

    [Fact]
    public void OtherValues_ShouldBeReadAsTheyWereWritten()
    {
        var id = Guid.CreateVersion7();
        var date = new DateTime(2026, 12, 14, 10, 30, 0, DateTimeKind.Utc);

        Read<int>(JsonSerializer.Serialize(42)).Should().Be(42);
        Read<long?>(JsonSerializer.Serialize<long?>(42)).Should().Be(42);
        Read<decimal>(JsonSerializer.Serialize(12.5m)).Should().Be(12.5m);
        Read<Guid>(JsonSerializer.Serialize(id)).Should().Be(id);
        Read<DateTime>(JsonSerializer.Serialize(date)).Should().Be(date);
        Read<string[]>(JsonSerializer.Serialize(new[] { "a", "b" })).Should().Equal("a", "b");
    }

    [Fact]
    public void MissingValue_ShouldHaveNoValue()
    {
        RedisValueExtensions.RedisValueToCacheValue<string>(RedisValue.Null).Value.Should().BeNull();
    }

    private static T Read<T>(string stored)
    {
        var item = RedisValueExtensions.RedisValueToCacheValue<T>(stored);

        item.Value.Should().NotBeNull();

        return item.Value!;
    }
}