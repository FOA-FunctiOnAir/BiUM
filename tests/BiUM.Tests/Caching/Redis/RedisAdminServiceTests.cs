using BiUM.Contract.Models.Api;
using BiUM.Contract.Models.MessageBroker;
using BiUM.Core.Authorization;
using BiUM.Core.Caching.Redis;
using BiUM.Core.Common.Configs;
using BiUM.Core.Constants;
using BiUM.Core.Mapping;
using BiUM.Specialized.Common;
using BiUM.Specialized.Services;
using BiUM.Specialized.Services.RedisAdmin;
using BiUM.Tests.Helpers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace BiUM.Tests.Caching.Redis;

public sealed class RedisAdminServiceTests
{
    private readonly Mock<IRedisClient> _redis = new();
    private readonly Mock<IRedisKeyAdmin> _admin;

    public RedisAdminServiceTests()
    {
        _admin = _redis.As<IRedisKeyAdmin>();
    }

    [Fact]
    public async Task AllOperations_ShouldBeDeniedWhenAdminIsDisabled()
    {
        var service = CreateService(configure: o => o.Enabled = false);

        AssertMessage(await service.GetKeysAsync(new RedisKeysQuery(), CancellationToken.None), "redis_admin_disabled");
        AssertMessage(await service.GetKeyAsync("k", CancellationToken.None), "redis_admin_disabled");
        AssertMessage(await service.SetKeyTtlAsync(new RedisKeyTtlCommand { Key = "k" }, CancellationToken.None), "redis_admin_disabled");
        AssertMessage(await service.SetKeyValueAsync(new RedisKeyValueCommand { Key = "k" }, CancellationToken.None), "redis_admin_disabled");
        AssertMessage(await service.DeleteKeyAsync(new RedisKeyCommand { Key = "k" }, CancellationToken.None), "redis_admin_disabled");
        AssertMessage(await service.GetDeletePreviewAsync("a:*", CancellationToken.None), "redis_admin_disabled");
        AssertMessage(await service.DeleteKeysByPatternAsync(new RedisPatternCommand { Pattern = "a:*" }, CancellationToken.None), "redis_admin_disabled");
        _admin.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task GetKeysAsync_ShouldBeDeniedWithoutRedisClient()
    {
        var service = CreateService(redis: null);

        AssertMessage(await service.GetKeysAsync(new RedisKeysQuery(), CancellationToken.None), "redis_admin_disabled");
    }

    [Fact]
    public async Task GetKeysAsync_ShouldBeDeniedWhenRedisClientHasNoAdminSurface()
    {
        var service = CreateService(redis: new Mock<IRedisClient>().Object);

        AssertMessage(await service.GetKeysAsync(new RedisKeysQuery(), CancellationToken.None), "redis_admin_disabled");
    }

    [Fact]
    public async Task GetKeysAsync_ShouldRequireSystemTenant()
    {
        var service = CreateService(tenantId: Guid.NewGuid());

        AssertMessage(await service.GetKeysAsync(new RedisKeysQuery(), CancellationToken.None), "redis_admin_system_tenant_required");
        _admin.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(" biapp:* ", null, "biapp:*")]
    [InlineData(null, " user ", "*user*")]
    [InlineData(null, null, "*")]
    [InlineData("  ", "  ", "*")]
    public async Task GetKeysAsync_ShouldResolveScanPattern(string? pattern, string? q, string expected)
    {
        _admin.Setup(x => x.ScanKeysAsync(It.IsAny<string>(), It.IsAny<int>())).ReturnsAsync([]);
        _admin.Setup(x => x.DescribeKeysAsync(It.IsAny<IReadOnlyList<string>>())).ReturnsAsync([]);

        var service = CreateService();

        await service.GetKeysAsync(new RedisKeysQuery { Pattern = pattern, Q = q }, CancellationToken.None);

        _admin.Verify(x => x.ScanKeysAsync(expected, 10_000), Times.Once);
    }

    [Fact]
    public async Task GetKeysAsync_ShouldSortPageAndFlagProtectedKeys()
    {
        IReadOnlyList<string>? described = null;

        _admin.Setup(x => x.ScanKeysAsync("*", It.IsAny<int>())).ReturnsAsync(["c", "bium:lock:x", "a", "b", "d"]);
        _admin.Setup(x => x.DescribeKeysAsync(It.IsAny<IReadOnlyList<string>>()))
            .Callback<IReadOnlyList<string>>(keys => described = keys)
            .ReturnsAsync((IReadOnlyList<string> keys) => keys.Select(k => new RedisKeySummary { Key = k, Type = "string", TtlSeconds = 5, Size = 1 }).ToList());

        var service = CreateService();

        var response = await service.GetKeysAsync(new RedisKeysQuery { SortDirection = SortDirection.Desc, PageStart = 1, PageSize = 3 }, CancellationToken.None);

        Assert.True(response.Success);
        Assert.Equal(["c", "bium:lock:x", "b"], described);
        Assert.Equal(["c", "bium:lock:x", "b"], response.Value!.Select(k => k.Key));
        Assert.True(response.Value!.Single(k => k.Key == "bium:lock:x").Protected);
        Assert.False(response.Value!.Single(k => k.Key == "c").Protected);
        Assert.Equal(5, response.TotalCount);
    }

    [Fact]
    public async Task GetKeysAsync_ShouldUseDefaultAndMaximumPageSizes()
    {
        var keys = Enumerable.Range(0, 300).Select(i => $"k:{i:D3}").ToList();
        var sizes = new List<int>();

        _admin.Setup(x => x.ScanKeysAsync(It.IsAny<string>(), It.IsAny<int>())).ReturnsAsync(keys);
        _admin.Setup(x => x.DescribeKeysAsync(It.IsAny<IReadOnlyList<string>>()))
            .Callback<IReadOnlyList<string>>(k => sizes.Add(k.Count))
            .ReturnsAsync([]);

        var service = CreateService();

        await service.GetKeysAsync(new RedisKeysQuery(), CancellationToken.None);
        await service.GetKeysAsync(new RedisKeysQuery { PageSize = 1000, PageStart = -5 }, CancellationToken.None);

        Assert.Equal([20, 200], sizes);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    public async Task GetKeyAsync_ShouldReportBlankKeyAsNotFound(string? key)
    {
        var service = CreateService();

        AssertMessage(await service.GetKeyAsync(key, CancellationToken.None), "redis_key_not_found");
        _admin.Verify(x => x.GetKeyAsync(It.IsAny<string>(), It.IsAny<int>()), Times.Never);
    }

    [Fact]
    public async Task GetKeyAsync_ShouldReportMissingKey()
    {
        _admin.Setup(x => x.GetKeyAsync("k", 500)).ReturnsAsync((RedisKeyDetail?)null);

        var service = CreateService();

        AssertMessage(await service.GetKeyAsync("k", CancellationToken.None), "redis_key_not_found");
    }

    [Fact]
    public async Task GetKeyAsync_ShouldMapItemsAndProtectedFlag()
    {
        _admin.Setup(x => x.GetKeyAsync("bium:bolt-push:x", 500)).ReturnsAsync(new RedisKeyDetail
        {
            Key = "bium:bolt-push:x",
            Type = "hash",
            TtlSeconds = 30,
            Size = 2,
            Items = [new RedisKeyItem { Field = "f", Value = "v" }, new RedisKeyItem { Value = "m", Score = 1.5 }],
            Truncated = true
        });

        var service = CreateService();

        var response = await service.GetKeyAsync("bium:bolt-push:x", CancellationToken.None);
        var detail = response.Value!;

        Assert.True(response.Success);
        Assert.True(detail.Protected);
        Assert.True(detail.Truncated);
        Assert.Equal("hash", detail.Type);
        Assert.Equal(30, detail.TtlSeconds);
        Assert.Equal(2, detail.Items.Count);
        Assert.Contains("\"field\": \"f\"", detail.ItemsJson, StringComparison.Ordinal);
        Assert.Contains("\"score\": 1.5", detail.ItemsJson, StringComparison.Ordinal);
        Assert.DoesNotContain("\"field\": null", detail.ItemsJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetKeyAsync_ShouldTruncateLongValues()
    {
        var value = new string('x', 200_005);

        _admin.Setup(x => x.GetKeyAsync("k", 500)).ReturnsAsync(new RedisKeyDetail { Key = "k", Type = "string", Value = value });

        var service = CreateService();

        var detail = (await service.GetKeyAsync("k", CancellationToken.None)).Value!;

        Assert.Equal(200_000, detail.Value!.Length);
        Assert.True(detail.Truncated);
        Assert.Null(detail.ItemsJson);
        Assert.False(detail.Protected);
    }

    [Fact]
    public async Task SetKeyTtlAsync_ShouldValidateKeyAndTtl()
    {
        DescribeAs("k", "string");
        DescribeAs("bium:lock:k", "string");
        _admin.Setup(x => x.DescribeKeysAsync(It.Is<IReadOnlyList<string>>(k => k[0] == "missing"))).ReturnsAsync([]);

        var service = CreateService();

        AssertMessage(await service.SetKeyTtlAsync(new RedisKeyTtlCommand { Key = "missing", TtlSeconds = 5 }, CancellationToken.None), "redis_key_not_found");
        AssertMessage(await service.SetKeyTtlAsync(new RedisKeyTtlCommand { Key = " ", TtlSeconds = 5 }, CancellationToken.None), "redis_key_not_found");
        AssertMessage(await service.SetKeyTtlAsync(new RedisKeyTtlCommand { Key = "bium:lock:k", TtlSeconds = 5 }, CancellationToken.None), "redis_key_protected");
        AssertMessage(await service.SetKeyTtlAsync(new RedisKeyTtlCommand { Key = "k", TtlSeconds = 0 }, CancellationToken.None), "redis_ttl_invalid");
        AssertMessage(await service.SetKeyTtlAsync(new RedisKeyTtlCommand { Key = "k", TtlSeconds = -1 }, CancellationToken.None), "redis_ttl_invalid");
        _admin.Verify(x => x.SetExpirationAsync(It.IsAny<string>(), It.IsAny<TimeSpan?>()), Times.Never);
    }

    [Fact]
    public async Task SetKeyTtlAsync_ShouldSetOrPersistExpiration()
    {
        DescribeAs("k", "string");

        var service = CreateService();

        Assert.True((await service.SetKeyTtlAsync(new RedisKeyTtlCommand { Key = "k", TtlSeconds = 60 }, CancellationToken.None)).Success);
        Assert.True((await service.SetKeyTtlAsync(new RedisKeyTtlCommand { Key = "k", TtlSeconds = null }, CancellationToken.None)).Success);

        _admin.Verify(x => x.SetExpirationAsync("k", TimeSpan.FromSeconds(60)), Times.Once);
        _admin.Verify(x => x.SetExpirationAsync("k", null), Times.Once);
    }

    [Fact]
    public async Task SetKeyValueAsync_ShouldWriteStringValues()
    {
        DescribeAs("s", "string");

        var service = CreateService();

        Assert.True((await service.SetKeyValueAsync(new RedisKeyValueCommand { Key = "s", Value = "new" }, CancellationToken.None)).Success);
        Assert.True((await service.SetKeyValueAsync(new RedisKeyValueCommand { Key = "s", Value = null }, CancellationToken.None)).Success);

        _admin.Verify(x => x.SetStringAsync("s", "new"), Times.Once);
        _admin.Verify(x => x.SetStringAsync("s", string.Empty), Times.Once);
    }

    [Fact]
    public async Task SetKeyValueAsync_ShouldWriteHashFieldOnlyWhenFieldIsGiven()
    {
        DescribeAs("h", "hash");

        var service = CreateService();

        Assert.True((await service.SetKeyValueAsync(new RedisKeyValueCommand { Key = "h", Field = "f", Value = "v" }, CancellationToken.None)).Success);
        AssertMessage(await service.SetKeyValueAsync(new RedisKeyValueCommand { Key = "h", Value = "v" }, CancellationToken.None), "redis_value_not_editable");

        _admin.Verify(x => x.SetHashFieldAsync("h", "f", "v"), Times.Once);
    }

    [Fact]
    public async Task SetKeyValueAsync_ShouldRejectOtherTypes()
    {
        DescribeAs("l", "list");

        var service = CreateService();

        AssertMessage(await service.SetKeyValueAsync(new RedisKeyValueCommand { Key = "l", Value = "v" }, CancellationToken.None), "redis_value_not_editable");
        _admin.Verify(x => x.SetStringAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task DeleteKeyAsync_ShouldDeleteUnprotectedKeyOnly()
    {
        DescribeAs("k", "string");
        DescribeAs("biapp:authentication:revoked-login:1", "string");

        var service = CreateService();

        Assert.True((await service.DeleteKeyAsync(new RedisKeyCommand { Key = "k" }, CancellationToken.None)).Success);
        AssertMessage(await service.DeleteKeyAsync(new RedisKeyCommand { Key = "biapp:authentication:revoked-login:1" }, CancellationToken.None), "redis_key_protected");

        _admin.Verify(x => x.DeleteKeysAsync(It.Is<IReadOnlyList<string>>(k => k.Count == 1 && k[0] == "k")), Times.Once);
        _admin.Verify(x => x.DeleteKeysAsync(It.Is<IReadOnlyList<string>>(k => k.Contains("biapp:authentication:revoked-login:1"))), Times.Never);
    }

    [Fact]
    public async Task DeleteKeyAsync_ShouldHonourCustomProtectedPatterns()
    {
        DescribeAs("biapp:custom:1", "string");

        var service = CreateService(configure: o => o.ProtectedPatterns.Add("biapp:custom:*"));

        AssertMessage(await service.DeleteKeyAsync(new RedisKeyCommand { Key = "biapp:custom:1" }, CancellationToken.None), "redis_key_protected");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("*")]
    [InlineData(" *?* ")]
    public async Task PatternOperations_ShouldRejectMatchAllPatterns(string? pattern)
    {
        var service = CreateService();

        AssertMessage(await service.GetDeletePreviewAsync(pattern, CancellationToken.None), "redis_delete_pattern_invalid");
        AssertMessage(await service.DeleteKeysByPatternAsync(new RedisPatternCommand { Pattern = pattern }, CancellationToken.None), "redis_delete_pattern_invalid");
        _admin.Verify(x => x.ScanKeysAsync(It.IsAny<string>(), It.IsAny<int>()), Times.Never);
    }

    [Fact]
    public async Task GetDeletePreviewAsync_ShouldExcludeProtectedKeysAndSampleSorted()
    {
        var keys = Enumerable.Range(0, 25).Select(i => $"biapp:x:{24 - i:D2}").Append("bium:lock:biapp:x").ToList();

        _admin.Setup(x => x.ScanKeysAsync("biapp:x:*", 100_000)).ReturnsAsync(keys);

        var service = CreateService();

        var preview = (await service.GetDeletePreviewAsync("  biapp:x:*  ", CancellationToken.None)).Value!;

        Assert.Equal("biapp:x:*", preview.Pattern);
        Assert.Equal(25, preview.Count);
        Assert.Equal(1, preview.ProtectedCount);
        Assert.False(preview.LimitReached);
        Assert.Equal(20, preview.Sample.Count);
        Assert.Equal("biapp:x:00", preview.Sample[0]);
        Assert.Equal("biapp:x:19", preview.Sample[^1]);
        Assert.Equal(string.Join(Environment.NewLine, preview.Sample), preview.SampleText);
    }

    [Fact]
    public async Task GetDeletePreviewAsync_ShouldReportLimitReached()
    {
        var keys = Enumerable.Range(0, 100_000).Select(i => $"k:{i}").ToList();

        _admin.Setup(x => x.ScanKeysAsync("k:*", 100_000)).ReturnsAsync(keys);

        var service = CreateService();

        Assert.True((await service.GetDeletePreviewAsync("k:*", CancellationToken.None)).Value!.LimitReached);
    }

    [Fact]
    public async Task DeleteKeysByPatternAsync_ShouldDeleteOnlyUnprotectedKeys()
    {
        IReadOnlyList<string>? deleted = null;

        _admin.Setup(x => x.ScanKeysAsync("bium:*", 100_000)).ReturnsAsync(["bium:cache:1", "bium:lock:a", "bium:bolt-status:b", "bium:cache:2"]);
        _admin.Setup(x => x.DeleteKeysAsync(It.IsAny<IReadOnlyList<string>>()))
            .Callback<IReadOnlyList<string>>(k => deleted = k)
            .ReturnsAsync(2);

        var service = CreateService();

        var result = (await service.DeleteKeysByPatternAsync(new RedisPatternCommand { Pattern = " bium:* " }, CancellationToken.None)).Value!;

        Assert.Equal(["bium:cache:1", "bium:cache:2"], deleted);
        Assert.Equal(2, result.Deleted);
        Assert.Equal(2, result.Skipped);
    }

    private void DescribeAs(string key, string type)
    {
        _admin.Setup(x => x.DescribeKeysAsync(It.Is<IReadOnlyList<string>>(k => k.Count == 1 && k[0] == key)))
            .ReturnsAsync([new RedisKeySummary { Key = key, Type = type }]);
    }

    private RedisAdminService CreateService(Guid? tenantId = null, Action<RedisAdminOptions>? configure = null)
    {
        return CreateService(_redis.Object, tenantId, configure);
    }

    private static RedisAdminService CreateService(IRedisClient? redis, Guid? tenantId = null, Action<RedisAdminOptions>? configure = null)
    {
        var services = new ServiceCollection();
        var translation = new Mock<ITranslationService>();

        CrudTestHelper.WireTranslationMockToEchoCodes(translation);

        services.AddSingleton<ICorrelationContextProvider>(new TestCorrelationContextProvider
        {
            Context = CorrelationTestHelper.CreateBpmnLike(tenantId ?? Ids.Customer.System.Id, Ids.Application.BiDynamic.Id)
        });
        services.AddSingleton(translation.Object);
        services.AddSingleton<ILogger<SpecializedBase>>(NullLogger<SpecializedBase>.Instance);
        services.AddSingleton(Mock.Of<IObjectMapper>());
        services.AddSingleton(Options.Create(new BiAppOptions { Environment = BiAppEnvironments.Development, Domain = "Tests" }));
        services.AddBiUMRedisAdmin(configure);

        if (redis is not null)
        {
            services.AddSingleton(redis);
        }

        return new RedisAdminService(services.BuildServiceProvider());
    }

    private static void AssertMessage(ApiResponse response, string code)
    {
        Assert.False(response.Success);
        Assert.Contains(response.Messages, m => m.Code == code);
    }
}