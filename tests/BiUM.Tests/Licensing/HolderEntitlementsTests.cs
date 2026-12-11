using BiUM.Core.Licensing;
using FluentAssertions;
using System.Text.Json;
using Xunit;

namespace BiUM.Tests.Licensing;

public sealed class HolderEntitlementsTests
{
    private static readonly Guid AppId = Guid.NewGuid();

    private static HolderEntitlements Create(params EntitlementLimit[] limits)
    {
        return new HolderEntitlements { HolderId = Guid.NewGuid(), Status = LicenseStatus.Active, Limits = limits };
    }

    [Fact]
    public void Application_specific_limit_wins_over_general_limit()
    {
        var entitlements = Create(
            new EntitlementLimit { FeatureCode = "BIBILEN_MESSAGE", Quantity = 100 },
            new EntitlementLimit { FeatureCode = "BIBILEN_MESSAGE", ApplicationId = AppId, Quantity = 10 });

        entitlements.GetLimit("BIBILEN_MESSAGE", AppId).Should().Be(10);
        entitlements.GetLimit("BIBILEN_MESSAGE", Guid.NewGuid()).Should().Be(100);
        entitlements.GetLimit("BIBILEN_MESSAGE", null).Should().Be(100);
    }

    [Fact]
    public void Missing_limit_resolves_to_zero_and_null()
    {
        var entitlements = Create(new EntitlementLimit { FeatureCode = "OTHER", ApplicationId = AppId, Quantity = 5 });

        entitlements.GetLimit("BIBILEN_MESSAGE", AppId).Should().Be(0);
        entitlements.FindLimit("BIBILEN_MESSAGE", AppId).Should().BeNull();
        entitlements.FindLimit("OTHER", Guid.NewGuid()).Should().BeNull();
    }

    [Fact]
    public void HasPackage_matches_holder_wide_and_application_packages()
    {
        var holderWide = Guid.NewGuid();
        var appScoped = Guid.NewGuid();
        var entitlements = new HolderEntitlements
        {
            PackageIds = [holderWide],
            ApplicationPackages = [new EntitlementPackage { PackageId = appScoped, ApplicationId = AppId }]
        };

        entitlements.HasPackage(holderWide, null).Should().BeTrue();
        entitlements.HasPackage(holderWide, Guid.NewGuid()).Should().BeTrue();
        entitlements.HasPackage(appScoped, AppId).Should().BeTrue();
        entitlements.HasPackage(appScoped, Guid.NewGuid()).Should().BeFalse();
        entitlements.HasPackage(appScoped, null).Should().BeFalse();
        entitlements.HasPackage(Guid.NewGuid(), AppId).Should().BeFalse();
    }

    [Fact]
    public void Effective_quota_scope_comes_from_the_matched_entry()
    {
        var entitlements = Create(
            new EntitlementLimit { FeatureCode = "F", Quantity = 1, Scope = LicenseScope.Holder },
            new EntitlementLimit { FeatureCode = "F", ApplicationId = AppId, Quantity = 1 });

        entitlements.GetEffectiveQuotaScope("F", Guid.NewGuid(), LicenseScope.User).Should().Be(LicenseScope.Holder);
        entitlements.GetEffectiveQuotaScope("F", AppId, LicenseScope.User).Should().Be(LicenseScope.User);
        entitlements.GetEffectiveQuotaScope("G", AppId, LicenseScope.UserApplication).Should().Be(LicenseScope.UserApplication);
    }

    [Fact]
    public void New_fields_round_trip_and_old_json_still_deserializes()
    {
        var original = new HolderEntitlements
        {
            HolderId = Guid.NewGuid(),
            Status = LicenseStatus.Active,
            Limits = [new EntitlementLimit { FeatureCode = "F", ApplicationId = AppId, Quantity = 5, Scope = LicenseScope.UserApplication, Period = LicenseQuotaPeriod.Daily }],
            ApplicationPackages = [new EntitlementPackage { PackageId = Guid.NewGuid(), ApplicationId = AppId }]
        };

        var copy = JsonSerializer.Deserialize<HolderEntitlements>(JsonSerializer.Serialize(original))!;

        copy.Limits.Single().Scope.Should().Be(LicenseScope.UserApplication);
        copy.Limits.Single().Period.Should().Be(LicenseQuotaPeriod.Daily);
        copy.ApplicationPackages.Should().BeEquivalentTo(original.ApplicationPackages);

        var oldJson = $"{{\"HolderId\":\"{original.HolderId}\",\"Status\":1,\"PackageIds\":[],\"FlagFeatures\":[],\"Limits\":[{{\"FeatureCode\":\"F\",\"ApplicationId\":null,\"Quantity\":3}}]}}";

        var old = JsonSerializer.Deserialize<HolderEntitlements>(oldJson)!;

        old.ApplicationPackages.Should().BeEmpty();
        old.Limits.Single().Scope.Should().BeNull();
        old.Limits.Single().Period.Should().BeNull();
        (old.Limits.Single().Period ?? LicenseQuotaPeriod.Monthly).Should().Be(LicenseQuotaPeriod.Monthly);
        old.Limits.Single().Quantity.Should().Be(3);
    }

    [Fact]
    public void Effective_status_moves_to_next_status_after_valid_until()
    {
        var now = new DateTime(2026, 12, 11, 10, 0, 0, DateTimeKind.Utc);

        var withNext = new HolderEntitlements { Status = LicenseStatus.Active, StatusValidUntil = now.AddMinutes(-1), NextStatus = LicenseStatus.Suspended };
        var withoutNext = new HolderEntitlements { Status = LicenseStatus.ReadOnly, StatusValidUntil = now.AddMinutes(-1) };
        var notYet = new HolderEntitlements { Status = LicenseStatus.Active, StatusValidUntil = now.AddMinutes(1), NextStatus = LicenseStatus.ReadOnly };

        withNext.GetEffectiveStatus(now).Should().Be(LicenseStatus.Suspended);
        withoutNext.GetEffectiveStatus(now).Should().Be(LicenseStatus.Suspended);
        notYet.GetEffectiveStatus(now).Should().Be(LicenseStatus.Active);
    }

    [Theory]
    [InlineData(LicenseStatus.Active, true, null)]
    [InlineData(LicenseStatus.None, true, null)]
    [InlineData(LicenseStatus.ReadOnly, false, null)]
    [InlineData(LicenseStatus.ReadOnly, true, LicenseMessageCodes.ReadOnly)]
    [InlineData(LicenseStatus.Suspended, false, LicenseMessageCodes.Suspended)]
    [InlineData(LicenseStatus.Passive, false, LicenseMessageCodes.Passive)]
    public void Status_gating_returns_the_expected_message_code(LicenseStatus status, bool write, string? expected)
    {
        var result = LicenseLimitEvaluator.EvaluateStatus("F", status, write);

        result.Allowed.Should().Be(expected is null);
        result.MessageCode.Should().Be(expected);
    }

    [Fact]
    public void Evaluate_handles_limits_unlimited_and_missing_features()
    {
        LicenseLimitEvaluator.Evaluate("F", 5, 4, 1).Allowed.Should().BeTrue();
        LicenseLimitEvaluator.Evaluate("F", 5, 5, 1).MessageCode.Should().Be(LicenseMessageCodes.LimitExceeded);
        LicenseLimitEvaluator.Evaluate("F", -1, 1000, 1).Allowed.Should().BeTrue();
        LicenseLimitEvaluator.Evaluate("F", null, 0, 1).MessageCode.Should().Be(LicenseMessageCodes.FeatureRequired);
    }
}