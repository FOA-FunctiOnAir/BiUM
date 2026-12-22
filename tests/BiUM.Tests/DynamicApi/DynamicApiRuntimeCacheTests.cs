using BiUM.Core.Common.Configs;
using BiUM.Specialized.Services.DynamicApi;
using FluentAssertions;
using Microsoft.Extensions.Options;
using Xunit;

namespace BiUM.Tests.DynamicApi;

public class DynamicApiRuntimeCacheTests
{
    private static readonly DynamicApiCompileResult Compiled = DynamicApiCompiler.Compile("return new ApiResponse();", "runtime-cache");

    [Fact]
    public void Cache_respects_max_loaded_assemblies()
    {
        using var cache = new DynamicApiRuntimeCache(Options.Create(new DynamicApiOptions { MaxLoadedAssemblies = 2 }));

        for (var i = 0; i < 6; i++)
        {
            cache.GetOrLoad($"dynamic-api:{i}", Compiled.AssemblyBytes!, Compiled.EntryPointTypeName!);
        }

        cache.Count.Should().BeLessThanOrEqualTo(2);
    }

    [Fact]
    public void Invalidate_by_prefix_removes_only_matching_keys()
    {
        using var cache = new DynamicApiRuntimeCache();
        cache.GetOrLoad("dynamic-api:a:1:x", Compiled.AssemblyBytes!, Compiled.EntryPointTypeName!);
        cache.GetOrLoad("dynamic-api:a:2:y", Compiled.AssemblyBytes!, Compiled.EntryPointTypeName!);
        cache.GetOrLoad("dynamic-api:b:1:z", Compiled.AssemblyBytes!, Compiled.EntryPointTypeName!);

        cache.InvalidateByPrefix("dynamic-api:a:");

        cache.TryGet("dynamic-api:a:1:x", out _).Should().BeFalse();
        cache.TryGet("dynamic-api:a:2:y", out _).Should().BeFalse();
        cache.TryGet("dynamic-api:b:1:z", out _).Should().BeTrue();
    }

    [Fact]
    public async Task Bytes_factory_is_called_only_on_miss()
    {
        using var cache = new DynamicApiRuntimeCache();
        var calls = 0;

        Task<byte[]?> Factory(CancellationToken _)
        {
            calls++;

            return Task.FromResult<byte[]?>(Compiled.AssemblyBytes);
        }

        await cache.GetOrLoadAsync("k", Factory, Compiled.EntryPointTypeName!, CancellationToken.None);
        await cache.GetOrLoadAsync("k", Factory, Compiled.EntryPointTypeName!, CancellationToken.None);

        calls.Should().Be(1);
    }

    [Fact]
    public async Task Missing_bytes_throw_not_published()
    {
        using var cache = new DynamicApiRuntimeCache();

        var act = () => cache.GetOrLoadAsync("k", _ => Task.FromResult<byte[]?>(null), "X", CancellationToken.None);

        (await act.Should().ThrowAsync<Exception>()).Which.Message.Should().Contain("dynamic_api_not_published");
    }
}