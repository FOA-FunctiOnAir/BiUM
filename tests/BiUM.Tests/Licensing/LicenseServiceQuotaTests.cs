using BiUM.Contract.Models;
using BiUM.Core.Caching.Redis;
using BiUM.Core.Licensing;
using BiUM.Infrastructure.Common.Services;
using BiUM.Specialized.Services.Licensing;
using BiUM.Tests.Helpers;
using FluentAssertions;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace BiUM.Tests.Licensing;

public sealed class LicenseServiceQuotaTests
{
    private const string Code = "BIBILEN_MESSAGE";

    private static readonly DateTime Now = new(2026, 12, 11, 10, 0, 0, DateTimeKind.Utc);

    private sealed record Fixture(LicenseService Service, Mock<IRedisClient> Redis, FakeLicenseEntitlementSource Source, LicenseEntitlementStore Store, Guid HolderId, Guid ApplicationId, Guid UserId);

    private static Fixture Create(LicenseStatus status, params EntitlementLimit[] limits)
    {
        return Create(status, _ => limits);
    }

    private static Fixture Create(LicenseStatus status, Func<Guid, EntitlementLimit[]> limitsFactory)
    {
        var holderId = Guid.NewGuid();
        var applicationId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var limits = limitsFactory(applicationId);

        var source = new FakeLicenseEntitlementSource();

        source.Entitlements[holderId] = LicenseTestSupport.Entitlements(holderId, status, limits);

        var services = new ServiceCollection();

        services.AddSingleton<ILicenseEntitlementSource>(source);

        var provider = services.BuildServiceProvider();

        var redis = new Mock<IRedisClient>();

        var store = new LicenseEntitlementStore(
            new MemoryCache(new MemoryCacheOptions()),
            provider.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<LicenseEntitlementStore>.Instance,
            redis.Object);

        var accessor = new TestCorrelationContextAccessor
        {
            CorrelationContext = new CorrelationContext
            {
                CorrelationId = Guid.NewGuid(),
                TenantId = holderId,
                ApplicationId = applicationId,
                LanguageId = CorrelationContext.DefaultLanguageId,
                User = new UserContext { Id = userId, Identity = "1", IdentityOffice = "1", FullName = "U", Name = "U", Surname = "U" }
            }
        };

        var dateTime = new Mock<IDateTimeService>();

        dateTime.Setup(d => d.Now).Returns(Now);

        var reporter = new LicenseExceededReporter(provider, dateTime.Object, NullLogger<LicenseExceededReporter>.Instance);

        var service = new LicenseService(store, accessor, dateTime.Object, provider, NullLogger<LicenseService>.Instance, reporter, redis.Object);

        return new Fixture(service, redis, source, store, holderId, applicationId, userId);
    }

    [Fact]
    public async Task Check_denies_when_the_counter_plus_amount_exceeds_the_application_limit()
    {
        var fixture = Create(LicenseStatus.Active, new EntitlementLimit { FeatureCode = Code, Quantity = 100 });
        var key = LicenseCacheKeys.Quota(Code, LicenseScope.UserApplication, fixture.HolderId, fixture.ApplicationId, fixture.UserId, Now);

        fixture.Redis.Setup(r => r.GetRawAsync(key)).ReturnsAsync("100");

        var result = await fixture.Service.CheckQuotaAsync(Code, 1, LicenseScope.UserApplication, CancellationToken.None);

        result.Allowed.Should().BeFalse();
        result.MessageCode.Should().Be(LicenseMessageCodes.LimitExceeded);
        result.Limit.Should().Be(100);
        result.Used.Should().Be(100);
    }

    [Fact]
    public async Task Check_allows_and_marks_observed_when_enforcement_is_off()
    {
        var fixture = Create(LicenseStatus.Active, new EntitlementLimit { FeatureCode = Code, Quantity = 100 });
        var key = LicenseCacheKeys.Quota(Code, LicenseScope.UserApplication, fixture.HolderId, fixture.ApplicationId, fixture.UserId, Now);

        fixture.Source.Entitlements[fixture.HolderId] = new HolderEntitlements
        {
            HolderId = fixture.HolderId,
            Status = LicenseStatus.Active,
            Limits = [new EntitlementLimit { FeatureCode = Code, Quantity = 100 }],
            Enforced = false
        };

        fixture.Redis.Setup(r => r.GetRawAsync(key)).ReturnsAsync("100");

        var result = await fixture.Service.CheckQuotaAsync(Code, 1, LicenseScope.UserApplication, CancellationToken.None);

        result.Allowed.Should().BeTrue();
        result.Observed.Should().BeTrue();
        result.MessageCode.Should().Be(LicenseMessageCodes.LimitExceeded);
    }

    [Fact]
    public async Task Consume_increments_the_monthly_counter_with_the_amount()
    {
        var fixture = Create(LicenseStatus.Active, new EntitlementLimit { FeatureCode = Code, Quantity = 1000 });
        var key = LicenseCacheKeys.Quota(Code, LicenseScope.HolderApplication, fixture.HolderId, fixture.ApplicationId, null, Now);

        fixture.Redis.Setup(r => r.IncrementAsync(key, 250, It.IsAny<TimeSpan?>(), It.IsAny<CancellationToken>())).ReturnsAsync(900);

        var result = await fixture.Service.ConsumeQuotaAsync(Code, 250, LicenseScope.HolderApplication, CancellationToken.None);

        result.Allowed.Should().BeTrue();
        result.Used.Should().Be(900);
        fixture.Redis.Verify(r => r.IncrementAsync(key, 250, LicenseCacheKeys.QuotaExpiry(Now), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Daily_limit_entry_uses_the_daily_counter_for_check_and_consume()
    {
        var fixture = Create(LicenseStatus.Active, new EntitlementLimit { FeatureCode = Code, Quantity = 10, Period = LicenseQuotaPeriod.Daily });
        var key = LicenseCacheKeys.Quota(Code, LicenseScope.Holder, fixture.HolderId, null, null, Now, LicenseQuotaPeriod.Daily);

        fixture.Redis.Setup(r => r.GetRawAsync(key)).ReturnsAsync("10");
        fixture.Redis.Setup(r => r.IncrementAsync(key, 1, It.IsAny<TimeSpan?>(), It.IsAny<CancellationToken>())).ReturnsAsync(5);

        var check = await fixture.Service.CheckQuotaAsync(Code, 1, LicenseScope.Holder, CancellationToken.None);
        var consume = await fixture.Service.ConsumeQuotaAsync(Code, 1, LicenseScope.Holder, CancellationToken.None);

        key.Should().EndWith(":20261211");
        check.Allowed.Should().BeFalse();
        check.Used.Should().Be(10);
        consume.Allowed.Should().BeTrue();
        fixture.Redis.Verify(r => r.IncrementAsync(key, 1, LicenseCacheKeys.QuotaExpiry(Now, LicenseQuotaPeriod.Daily), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(LicenseScope.User, LicenseScope.Holder, false, true)]
    [InlineData(LicenseScope.Holder, LicenseScope.UserApplication, false, false)]
    [InlineData(LicenseScope.HolderApplication, LicenseScope.User, true, false)]
    public async Task Limit_entry_scope_overrides_the_call_scope_for_the_counter_key(LicenseScope entryScope, LicenseScope callScope, bool withApplication, bool withUser)
    {
        var fixture = Create(LicenseStatus.Active, new EntitlementLimit { FeatureCode = Code, Quantity = 1000, Scope = entryScope });
        var key = LicenseCacheKeys.Quota(Code, fixture.HolderId, withApplication ? fixture.ApplicationId : null, withUser ? fixture.UserId : null, Now);

        fixture.Redis.Setup(r => r.IncrementAsync(It.IsAny<string>(), 1, It.IsAny<TimeSpan?>(), It.IsAny<CancellationToken>())).ReturnsAsync(1);

        _ = await fixture.Service.ConsumeQuotaAsync(Code, 1, callScope, CancellationToken.None);

        fixture.Redis.Verify(r => r.IncrementAsync(key, 1, It.IsAny<TimeSpan?>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Call_scope_is_used_when_the_limit_entry_has_no_scope()
    {
        var fixture = Create(LicenseStatus.Active, new EntitlementLimit { FeatureCode = Code, Quantity = 1000 });
        var key = LicenseCacheKeys.Quota(Code, fixture.HolderId, null, fixture.UserId, Now);

        fixture.Redis.Setup(r => r.IncrementAsync(It.IsAny<string>(), 1, It.IsAny<TimeSpan?>(), It.IsAny<CancellationToken>())).ReturnsAsync(1);

        _ = await fixture.Service.ConsumeQuotaAsync(Code, 1, LicenseScope.User, CancellationToken.None);

        fixture.Redis.Verify(r => r.IncrementAsync(key, 1, It.IsAny<TimeSpan?>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Quota_uses_the_application_entry_and_its_scope_before_the_general_entry()
    {
        var fixture = Create(LicenseStatus.Active, appId =>
        [
            new EntitlementLimit { FeatureCode = Code, Quantity = 10, Scope = LicenseScope.User },
            new EntitlementLimit { FeatureCode = Code, ApplicationId = appId, Quantity = 500, Scope = LicenseScope.HolderApplication }
        ]);
        var key = LicenseCacheKeys.Quota(Code, fixture.HolderId, fixture.ApplicationId, null, Now);

        fixture.Redis.Setup(r => r.GetRawAsync(key)).ReturnsAsync("400");

        var result = await fixture.Service.CheckQuotaAsync(Code, 1, LicenseScope.UserApplication, CancellationToken.None);

        result.Allowed.Should().BeTrue();
        result.Limit.Should().Be(500);
        result.Used.Should().Be(400);
    }

    [Fact]
    public async Task Read_only_status_rejects_quota_consumption_without_touching_the_counter()
    {
        var fixture = Create(LicenseStatus.ReadOnly, new EntitlementLimit { FeatureCode = Code, Quantity = 1000 });

        var result = await fixture.Service.ConsumeQuotaAsync(Code, 1, LicenseScope.Holder, CancellationToken.None);

        result.Allowed.Should().BeFalse();
        result.MessageCode.Should().Be(LicenseMessageCodes.ReadOnly);
        fixture.Redis.Verify(r => r.IncrementAsync(It.IsAny<string>(), It.IsAny<long>(), It.IsAny<TimeSpan?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Suspended_status_hides_flag_features()
    {
        var fixture = Create(LicenseStatus.Suspended);

        (await fixture.Service.HasFeatureAsync("ANY", CancellationToken.None)).Should().BeFalse();
    }

    [Fact]
    public async Task Entitlements_are_loaded_once_and_cached_until_invalidated()
    {
        var fixture = Create(LicenseStatus.Active, new EntitlementLimit { FeatureCode = Code, Quantity = 1 });

        var calls = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => fixture.Service.GetEntitlementsAsync(fixture.HolderId, CancellationToken.None)));

        calls.Should().OnlyContain(e => e.HolderId == fixture.HolderId);
        fixture.Source.EntitlementCalls.Should().Be(1);
        fixture.Redis.Verify(r => r.AddAsync(LicenseCacheKeys.HolderEntitlements(fixture.HolderId), It.IsAny<HolderEntitlements>(), LicenseCacheKeys.RedisTtl), Times.Once);

        await fixture.Service.InvalidateAsync(fixture.HolderId, CancellationToken.None);

        _ = await fixture.Service.GetEntitlementsAsync(fixture.HolderId, CancellationToken.None);

        fixture.Source.EntitlementCalls.Should().Be(2);
        fixture.Redis.Verify(r => r.RemoveAsync(LicenseCacheKeys.HolderEntitlements(fixture.HolderId)), Times.Once);
    }
}