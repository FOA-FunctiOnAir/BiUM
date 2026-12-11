using BiUM.Contract.Models;
using BiUM.Core.Constants;
using BiUM.Specialized.Services.Licensing;
using FluentAssertions;
using Xunit;

namespace BiUM.Tests.Licensing;

public sealed class LicenseUsageAccessTests
{
    private static CorrelationContext Context(Guid? tenantId, Guid? clientId = null)
    {
        return new CorrelationContext
        {
            CorrelationId = Guid.NewGuid(),
            TenantId = tenantId,
            ClientId = clientId,
            LanguageId = CorrelationContext.DefaultLanguageId
        };
    }

    [Fact]
    public void Usage_is_readable_by_system_tenant_own_holder_or_application_client_only()
    {
        var holderId = Guid.NewGuid();

        LicenseUsageService.CanReadUsage(Context(Ids.Customer.System.Id), holderId).Should().BeTrue();
        LicenseUsageService.CanReadUsage(Context(holderId), holderId).Should().BeTrue();
        LicenseUsageService.CanReadUsage(Context(null, Guid.NewGuid()), holderId).Should().BeTrue();
        LicenseUsageService.CanReadUsage(Context(Guid.NewGuid()), holderId).Should().BeFalse();
        LicenseUsageService.CanReadUsage(Context(null), holderId).Should().BeFalse();
    }
}