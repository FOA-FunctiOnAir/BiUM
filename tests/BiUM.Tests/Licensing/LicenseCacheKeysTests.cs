using BiUM.Core.Licensing;
using FluentAssertions;
using Xunit;

namespace BiUM.Tests.Licensing;

public sealed class LicenseCacheKeysTests
{
    private static readonly Guid HolderId = Guid.Parse("01a26503-0000-7000-8000-000000000001");
    private static readonly Guid AppId = Guid.Parse("01a26503-0000-7000-8000-000000000002");
    private static readonly Guid UserId = Guid.Parse("01a26503-0000-7000-8000-000000000003");
    private static readonly DateTime Now = new(2026, 12, 11, 10, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(LicenseScope.Holder, "-", "-")]
    [InlineData(LicenseScope.HolderApplication, "app", "-")]
    [InlineData(LicenseScope.User, "-", "user")]
    [InlineData(LicenseScope.UserApplication, "app", "user")]
    public void Quota_key_contains_only_the_parts_of_the_scope(LicenseScope scope, string application, string user)
    {
        var key = LicenseCacheKeys.Quota("BIBILEN_MESSAGE", scope, HolderId, AppId, UserId, Now);

        var expectedApplication = application == "app" ? AppId.ToString() : "-";
        var expectedUser = user == "user" ? UserId.ToString() : "-";

        key.Should().Be($"biapp:subscription:quota:BIBILEN_MESSAGE:{HolderId}:{expectedApplication}:{expectedUser}:202612");
    }

    [Fact]
    public void Quota_expiry_is_end_of_month_plus_35_days()
    {
        var expiry = LicenseCacheKeys.QuotaExpiry(Now);

        (Now + expiry).Should().Be(new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddDays(35));
    }

    [Fact]
    public void Daily_quota_key_rolls_over_at_utc_midnight()
    {
        var beforeMidnight = new DateTime(2026, 12, 11, 23, 59, 59, DateTimeKind.Utc);
        var afterMidnight = new DateTime(2026, 12, 12, 0, 0, 0, DateTimeKind.Utc);

        var first = LicenseCacheKeys.Quota("BIBILEN_MESSAGE", LicenseScope.Holder, HolderId, AppId, UserId, beforeMidnight, LicenseQuotaPeriod.Daily);
        var second = LicenseCacheKeys.Quota("BIBILEN_MESSAGE", LicenseScope.Holder, HolderId, AppId, UserId, afterMidnight, LicenseQuotaPeriod.Daily);

        first.Should().Be($"biapp:subscription:quota:BIBILEN_MESSAGE:{HolderId}:-:-:20261211");
        second.Should().Be($"biapp:subscription:quota:BIBILEN_MESSAGE:{HolderId}:-:-:20261212");
    }

    [Fact]
    public void Monthly_period_overload_matches_the_default_key_and_expiry()
    {
        var monthly = LicenseCacheKeys.Quota("BIBILEN_MESSAGE", LicenseScope.UserApplication, HolderId, AppId, UserId, Now, LicenseQuotaPeriod.Monthly);

        monthly.Should().Be(LicenseCacheKeys.Quota("BIBILEN_MESSAGE", LicenseScope.UserApplication, HolderId, AppId, UserId, Now));
        monthly.Should().EndWith(":202612");
        LicenseCacheKeys.QuotaExpiry(Now, LicenseQuotaPeriod.Monthly).Should().Be(LicenseCacheKeys.QuotaExpiry(Now));
    }

    [Fact]
    public void Daily_quota_expiry_is_end_of_day_plus_2_days()
    {
        var expiry = LicenseCacheKeys.QuotaExpiry(Now, LicenseQuotaPeriod.Daily);

        (Now + expiry).Should().Be(new DateTime(2026, 12, 14, 0, 0, 0, DateTimeKind.Utc));
    }

    [Fact]
    public void Entitlement_keys_follow_the_contract()
    {
        LicenseCacheKeys.HolderEntitlements(HolderId).Should().Be($"biapp:subscription:holder-entitlements:{HolderId}");
        LicenseCacheKeys.PackageContents.Should().Be("biapp:subscription:package-contents");
    }
}