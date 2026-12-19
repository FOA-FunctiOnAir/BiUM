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

public sealed class LicenseUserQuotaTests
{
    private const string Code = "BIBILEN_TOKEN";

    private static readonly DateTime Now = new(2026, 12, 19, 10, 0, 0, DateTimeKind.Utc);

    private sealed record Fixture(LicenseService Service, Mock<IRedisClient> Redis, Guid HolderId, Guid ApplicationId, Guid UserId, Guid RoleType);

    private static Fixture Create(Func<Guid, Guid, Guid, LicenseUserQuota[]> quotas, bool enforced = true, LicenseHolderType holderType = LicenseHolderType.Corporate, long poolLimit = 1000)
    {
        var holderId = Guid.NewGuid();
        var applicationId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var roleType = Guid.NewGuid();

        var source = new FakeLicenseEntitlementSource();

        source.Entitlements[holderId] = new HolderEntitlements
        {
            HolderId = holderId,
            HolderType = holderType,
            Status = LicenseStatus.Active,
            Limits = [new EntitlementLimit { FeatureCode = Code, Quantity = poolLimit, Scope = LicenseScope.HolderApplication }],
            UserQuotas = quotas(applicationId, userId, roleType),
            Enforced = enforced
        };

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
                User = new UserContext { Id = userId, RoleType = roleType, Identity = "1", IdentityOffice = "1", FullName = "U", Name = "U", Surname = "U" }
            }
        };

        var dateTime = new Mock<IDateTimeService>();

        dateTime.Setup(d => d.Now).Returns(Now);

        var reporter = new LicenseExceededReporter(provider, dateTime.Object, NullLogger<LicenseExceededReporter>.Instance);

        var service = new LicenseService(store, accessor, dateTime.Object, provider, NullLogger<LicenseService>.Instance, reporter, redis.Object);

        return new Fixture(service, redis, holderId, applicationId, userId, roleType);
    }

    private static string PoolKey(Fixture fixture)
    {
        return LicenseCacheKeys.Quota(Code, LicenseScope.HolderApplication, fixture.HolderId, fixture.ApplicationId, null, Now);
    }

    private static string UserKey(Fixture fixture)
    {
        return LicenseCacheKeys.UserQuotaUser(Code, fixture.HolderId, fixture.ApplicationId, fixture.UserId, Now);
    }

    private static string RoleTypeKey(Fixture fixture)
    {
        return LicenseCacheKeys.UserQuotaRoleType(Code, fixture.HolderId, fixture.ApplicationId, fixture.RoleType, Now);
    }

    [Fact]
    public async Task Check_denies_with_the_user_quota_code_when_the_user_rule_is_used_up()
    {
        var fixture = Create((app, user, _) => [new LicenseUserQuota { FeatureCode = Code, ApplicationId = app, TargetType = LicenseUserQuotaTargetType.User, TargetId = user, Limit = 50 }]);

        fixture.Redis.Setup(r => r.GetRawAsync(PoolKey(fixture))).ReturnsAsync("10");
        fixture.Redis.Setup(r => r.GetRawAsync(UserKey(fixture))).ReturnsAsync("50");

        var result = await fixture.Service.CheckQuotaAsync(Code, 1, LicenseScope.UserApplication, CancellationToken.None);

        result.Allowed.Should().BeFalse();
        result.MessageCode.Should().Be(LicenseMessageCodes.UserQuotaExceeded);
        result.Limit.Should().Be(50);
        result.Used.Should().Be(50);
    }

    [Fact]
    public async Task Check_returns_the_user_rule_when_it_leaves_less_room_than_the_pool()
    {
        var fixture = Create((app, user, _) => [new LicenseUserQuota { FeatureCode = Code, ApplicationId = app, TargetType = LicenseUserQuotaTargetType.User, TargetId = user, Limit = 50 }]);

        fixture.Redis.Setup(r => r.GetRawAsync(PoolKey(fixture))).ReturnsAsync("10");
        fixture.Redis.Setup(r => r.GetRawAsync(UserKey(fixture))).ReturnsAsync("20");

        var result = await fixture.Service.CheckQuotaAsync(Code, 1, LicenseScope.UserApplication, CancellationToken.None);

        result.Allowed.Should().BeTrue();
        result.Limit.Should().Be(50);
        result.Used.Should().Be(20);
    }

    [Fact]
    public async Task Shared_role_type_rule_uses_the_role_type_counter()
    {
        var fixture = Create((app, _, roleType) => [new LicenseUserQuota { FeatureCode = Code, ApplicationId = app, TargetType = LicenseUserQuotaTargetType.RoleType, TargetId = roleType, Limit = 300, Shared = true }]);

        fixture.Redis.Setup(r => r.GetRawAsync(PoolKey(fixture))).ReturnsAsync("10");
        fixture.Redis.Setup(r => r.GetRawAsync(RoleTypeKey(fixture))).ReturnsAsync("300");
        fixture.Redis.Setup(r => r.GetRawAsync(UserKey(fixture))).ReturnsAsync("5");

        var result = await fixture.Service.CheckQuotaAsync(Code, 1, LicenseScope.UserApplication, CancellationToken.None);

        result.Allowed.Should().BeFalse();
        result.MessageCode.Should().Be(LicenseMessageCodes.UserQuotaExceeded);
    }

    [Fact]
    public async Task Per_user_role_type_rule_uses_the_user_counter()
    {
        var fixture = Create((app, _, roleType) => [new LicenseUserQuota { FeatureCode = Code, ApplicationId = app, TargetType = LicenseUserQuotaTargetType.RoleType, TargetId = roleType, Limit = 30 }]);

        fixture.Redis.Setup(r => r.GetRawAsync(PoolKey(fixture))).ReturnsAsync("10");
        fixture.Redis.Setup(r => r.GetRawAsync(RoleTypeKey(fixture))).ReturnsAsync("500");
        fixture.Redis.Setup(r => r.GetRawAsync(UserKey(fixture))).ReturnsAsync("5");

        var result = await fixture.Service.CheckQuotaAsync(Code, 1, LicenseScope.UserApplication, CancellationToken.None);

        result.Allowed.Should().BeTrue();
        result.Limit.Should().Be(30);
        result.Used.Should().Be(5);
    }

    [Fact]
    public async Task User_rule_wins_over_the_role_type_rule()
    {
        var fixture = Create((app, user, roleType) =>
        [
            new LicenseUserQuota { FeatureCode = Code, ApplicationId = app, TargetType = LicenseUserQuotaTargetType.RoleType, TargetId = roleType, Limit = 10 },
            new LicenseUserQuota { FeatureCode = Code, ApplicationId = app, TargetType = LicenseUserQuotaTargetType.User, TargetId = user, Limit = 80 }
        ]);

        fixture.Redis.Setup(r => r.GetRawAsync(PoolKey(fixture))).ReturnsAsync("10");
        fixture.Redis.Setup(r => r.GetRawAsync(UserKey(fixture))).ReturnsAsync("50");

        var result = await fixture.Service.CheckQuotaAsync(Code, 1, LicenseScope.UserApplication, CancellationToken.None);

        result.Allowed.Should().BeTrue();
        result.Limit.Should().Be(80);
    }

    [Fact]
    public async Task User_rule_is_applied_even_when_enforcement_is_off()
    {
        var fixture = Create((app, user, _) => [new LicenseUserQuota { FeatureCode = Code, ApplicationId = app, TargetType = LicenseUserQuotaTargetType.User, TargetId = user, Limit = 50 }], enforced: false);

        fixture.Redis.Setup(r => r.GetRawAsync(PoolKey(fixture))).ReturnsAsync("10");
        fixture.Redis.Setup(r => r.GetRawAsync(UserKey(fixture))).ReturnsAsync("50");

        var result = await fixture.Service.CheckQuotaAsync(Code, 1, LicenseScope.UserApplication, CancellationToken.None);

        result.Allowed.Should().BeFalse();
        result.Observed.Should().BeFalse();
    }

    [Fact]
    public async Task Rule_of_another_application_is_ignored()
    {
        var fixture = Create((_, user, _) => [new LicenseUserQuota { FeatureCode = Code, ApplicationId = Guid.NewGuid(), TargetType = LicenseUserQuotaTargetType.User, TargetId = user, Limit = 1 }]);

        fixture.Redis.Setup(r => r.GetRawAsync(PoolKey(fixture))).ReturnsAsync("10");
        fixture.Redis.Setup(r => r.GetRawAsync(UserKey(fixture))).ReturnsAsync("50");

        var result = await fixture.Service.CheckQuotaAsync(Code, 1, LicenseScope.UserApplication, CancellationToken.None);

        result.Allowed.Should().BeTrue();
        result.Limit.Should().Be(1000);
    }

    [Fact]
    public async Task Consume_counts_the_user_and_role_type_and_reports_the_user_rule()
    {
        var fixture = Create((app, user, _) => [new LicenseUserQuota { FeatureCode = Code, ApplicationId = app, TargetType = LicenseUserQuotaTargetType.User, TargetId = user, Limit = 50 }]);

        fixture.Redis.Setup(r => r.IncrementAsync(PoolKey(fixture), 20, It.IsAny<TimeSpan?>(), It.IsAny<CancellationToken>())).ReturnsAsync(100);
        fixture.Redis.Setup(r => r.IncrementAsync(UserKey(fixture), 20, It.IsAny<TimeSpan?>(), It.IsAny<CancellationToken>())).ReturnsAsync(60);
        fixture.Redis.Setup(r => r.IncrementAsync(RoleTypeKey(fixture), 20, It.IsAny<TimeSpan?>(), It.IsAny<CancellationToken>())).ReturnsAsync(200);

        var result = await fixture.Service.ConsumeQuotaAsync(Code, 20, LicenseScope.UserApplication, CancellationToken.None);

        result.Allowed.Should().BeFalse();
        result.MessageCode.Should().Be(LicenseMessageCodes.UserQuotaExceeded);
        result.Used.Should().Be(60);
        fixture.Redis.Verify(r => r.IncrementAsync(UserKey(fixture), 20, LicenseCacheKeys.QuotaExpiry(Now), It.IsAny<CancellationToken>()), Times.Once);
        fixture.Redis.Verify(r => r.IncrementAsync(RoleTypeKey(fixture), 20, LicenseCacheKeys.QuotaExpiry(Now), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Consume_does_not_count_users_of_individual_holders()
    {
        var fixture = Create((_, _, _) => [], holderType: LicenseHolderType.Individual);

        fixture.Redis.Setup(r => r.IncrementAsync(PoolKey(fixture), 5, It.IsAny<TimeSpan?>(), It.IsAny<CancellationToken>())).ReturnsAsync(5);

        var result = await fixture.Service.ConsumeQuotaAsync(Code, 5, LicenseScope.UserApplication, CancellationToken.None);

        result.Allowed.Should().BeTrue();
        fixture.Redis.Verify(r => r.IncrementAsync(UserKey(fixture), It.IsAny<long>(), It.IsAny<TimeSpan?>(), It.IsAny<CancellationToken>()), Times.Never);
    }
}