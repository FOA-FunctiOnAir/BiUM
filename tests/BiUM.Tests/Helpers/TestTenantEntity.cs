using BiUM.Infrastructure.Common.Models;

namespace BiUM.Tests.Helpers;

public sealed class TestTenantEntity : TenantBaseEntity
{
    public string Name { get; set; } = string.Empty;
}