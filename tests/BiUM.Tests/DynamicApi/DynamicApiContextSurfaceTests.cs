using BiUM.Specialized.Services.DynamicApi;
using FluentAssertions;
using Microsoft.Extensions.Caching.Memory;
using Moq;
using Xunit;

namespace BiUM.Tests.DynamicApi;

public class DynamicApiContextSurfaceTests
{
    [Fact]
    public void Execution_context_does_not_expose_connection_string()
    {
        var ctx = DynamicApiExecutionContextTestHelper.Create(Mock.Of<BiUM.Specialized.Database.IDbContext>());

        ctx.Should().BeAssignableTo<IDynamicApiExecutionContext>();
        typeof(IDynamicApiExecutionContext).GetProperty("ConnectionString").Should().BeNull();
        typeof(DynamicApiExecutionContext).GetProperty("ConnectionString").Should().BeNull();
        typeof(IDynamicApiExecutionContext).GetProperty(nameof(DynamicApiExecutionContext.DatabaseType)).Should().BeNull();
    }

    [Fact]
    public async Task Memory_cache_uses_dynamic_api_id_key_prefix()
    {
        var apiId = Guid.Parse("11111111-2222-3333-4444-555555555555");
        var memoryCache = new MemoryCache(new MemoryCacheOptions());
        var ctx = DynamicApiExecutionContextTestHelper.Create(
            Mock.Of<BiUM.Specialized.Database.IDbContext>(),
            dynamicApiId: apiId,
            memoryCache: memoryCache);

        await ctx.MemoryCache.SetAsync("result", 42);

        memoryCache.TryGetValue($"{apiId}-{Guid.Empty}-result", out int value).Should().BeTrue();
        value.Should().Be(42);
    }

    [Fact]
    public async Task Memory_cache_is_isolated_per_tenant()
    {
        var apiId = Guid.Parse("11111111-2222-3333-4444-555555555555");
        var memoryCache = new MemoryCache(new MemoryCacheOptions());
        var tenantA = DynamicApiExecutionContextTestHelper.Create(
            Mock.Of<BiUM.Specialized.Database.IDbContext>(),
            dynamicApiId: apiId,
            memoryCache: memoryCache,
            tenantId: Guid.NewGuid());
        var tenantB = DynamicApiExecutionContextTestHelper.Create(
            Mock.Of<BiUM.Specialized.Database.IDbContext>(),
            dynamicApiId: apiId,
            memoryCache: memoryCache,
            tenantId: Guid.NewGuid());

        await tenantA.MemoryCache.SetAsync("result", 42);

        (await tenantA.MemoryCache.ExistsAsync("result")).Should().BeTrue();
        (await tenantB.MemoryCache.ExistsAsync("result")).Should().BeFalse();
        (await tenantB.MemoryCache.GetAsync<int>("result")).Should().Be(0);
    }

    [Fact]
    public void Cache_ttl_normalizes_to_one_day_max()
    {
        DynamicApiCacheTtl.Normalize(null).Should().Be(TimeSpan.FromDays(1));
        DynamicApiCacheTtl.Normalize(TimeSpan.FromHours(2)).Should().Be(TimeSpan.FromHours(2));
        DynamicApiCacheTtl.Normalize(TimeSpan.FromDays(3)).Should().Be(TimeSpan.FromDays(1));
    }
}