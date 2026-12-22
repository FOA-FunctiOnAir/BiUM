using BiUM.Contract.Models;
using BiUM.Contract.Models.Api;
using BiUM.Core.Common.Configs;
using BiUM.Core.Constants;
using BiUM.Infrastructure.Common.Models;
using BiUM.Specialized.Common.DynamicApi;
using BiUM.Specialized.Services.DynamicApi;
using BiUM.Tests.Helpers;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace BiUM.Tests.DynamicApi;

public sealed class DynamicApiServiceRuntimeTests
{
    private static readonly Guid ApplicationId = Guid.Parse("019b4a8e-0000-7000-8000-000000000001");
    private static readonly Guid MicroserviceId = Guid.Parse("019b4a8e-0000-7000-8000-000000000002");
    private static readonly Guid FirmTenantId = Guid.Parse("019b4a8e-0000-7000-8000-000000000003");
    private static readonly Guid OtherTenantId = Guid.Parse("019b4a8e-0000-7000-8000-000000000004");

    [Fact]
    public async Task Save_rejects_code_used_by_another_definition()
    {
        await using var env = await TestEnvironment.CreateAsync(Ids.Customer.System.Id);

        var first = await env.SaveAsync(NewCommand("orders-list", "return new ApiResponse();"));
        var second = await env.SaveAsync(NewCommand("orders-list", "return new ApiResponse();"));

        first.Success.Should().BeTrue();
        second.Success.Should().BeFalse();
        second.Messages.Should().Contain(m => m.Message.Contains("dynamic_api_code_already_exists") || m.Code == "dynamic_api_code_already_exists");
    }

    [Fact]
    public async Task Save_uses_header_tenant_for_non_system_firm()
    {
        await using var env = await TestEnvironment.CreateAsync(FirmTenantId);
        var command = NewCommand("firm-api", "return new ApiResponse();") with { TenantId = OtherTenantId };

        (await env.SaveAsync(command)).Success.Should().BeTrue();

        var stored = await env.ReadDefinitionAsync(command.Id!.Value);
        stored.TenantId.Should().Be(FirmTenantId);
    }

    [Fact]
    public async Task Save_uses_body_tenant_for_system_tenant()
    {
        await using var env = await TestEnvironment.CreateAsync(Ids.Customer.System.Id);
        var command = NewCommand("system-api", "return new ApiResponse();") with { TenantId = OtherTenantId };

        (await env.SaveAsync(command)).Success.Should().BeTrue();

        var stored = await env.ReadDefinitionAsync(command.Id!.Value);
        stored.TenantId.Should().Be(OtherTenantId);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Publish_computes_compensatible_from_referenced_entities(bool isPost)
    {
        await using var env = await TestEnvironment.CreateAsync(Ids.Customer.System.Id);
        const string source = """
            var count = await ctx.Db.TestCompensatableEntities.CountAsync(cancellationToken);
            return new ApiResponse<int> { Value = count };
            """;
        var command = NewCommand(isPost ? "comp-post" : "comp-get", source, isPost ? Ids.Parameter.HttpType.Values.Post : Ids.Parameter.HttpType.Values.Get);

        (await env.SaveAsync(command)).Success.Should().BeTrue();
        var publish = await env.PublishAsync(command.Id!.Value);

        publish.Success.Should().BeTrue(string.Join("; ", publish.Messages.Select(m => m.Message)));
        (await env.ReadDefinitionAsync(command.Id.Value)).Compensatible.Should().Be(isPost);
    }

    [Fact]
    public async Task Publish_persists_compile_error_outside_request_unit_of_work()
    {
        await using var env = await TestEnvironment.CreateAsync(Ids.Customer.System.Id);
        var command = NewCommand("forbidden-api", """
            var text = System.IO.File.ReadAllText("secret.txt");
            return new ApiResponse<string> { Value = text };
            """);

        (await env.SaveAsync(command)).Success.Should().BeTrue();
        var publish = await env.PublishAsync(command.Id!.Value);

        publish.Success.Should().BeFalse();

        var stored = await env.ReadDefinitionAsync(command.Id.Value);
        stored.CompileStatusType.Should().Be(Ids.Parameter.DynamicApiCompileStatus.Values.Failed);
        stored.CompileError.Should().Contain(DynamicApiCompiler.ForbiddenApiCode).And.Contain("System.IO.File");
    }

    [Fact]
    public async Task Execute_runs_published_handler()
    {
        await using var env = await TestEnvironment.CreateAsync(Ids.Customer.System.Id);
        await env.SaveAndPublishAsync(NewCommand("answer", "return new ApiResponse<int> { Value = 42 };"));

        var result = await env.ExecuteAsync("answer", Ids.Parameter.HttpType.Values.Post);

        result.Should().BeOfType<ApiResponse<int>>().Which.Value.Should().Be(42);
    }

    [Fact]
    public async Task Execute_recompiles_stored_source_when_assembly_no_longer_binds()
    {
        await using var env = await TestEnvironment.CreateAsync(Ids.Customer.System.Id);
        var command = NewCommand("rebind", "return new ApiResponse<int> { Value = 42 };");
        await env.SaveAndPublishAsync(command);
        await env.ReplaceAssemblyWithBindingFailureAsync(command.Id!.Value, sourceCode: null);

        var result = await env.ExecuteAsync("rebind", Ids.Parameter.HttpType.Values.Post);

        result.Should().BeOfType<ApiResponse<int>>().Which.Value.Should().Be(42);
        (await env.ReadVersionAsync(command.Id.Value)).AssemblyHash.Should().NotBe("stale");
    }

    [Fact]
    public async Task Execute_requires_republish_when_stored_source_no_longer_compiles()
    {
        await using var env = await TestEnvironment.CreateAsync(Ids.Customer.System.Id);
        var command = NewCommand("broken", "return new ApiResponse<int> { Value = 42 };");
        await env.SaveAndPublishAsync(command);
        await env.ReplaceAssemblyWithBindingFailureAsync(command.Id!.Value, sourceCode: "return new ApiResponse<int> { Value = MissingSymbol };");

        var act = () => env.ExecuteAsync("broken", Ids.Parameter.HttpType.Values.Post);

        (await act.Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should().Be("dynamic_api_republish_required");

        var version = await env.ReadVersionAsync(command.Id.Value);
        version.CompiledAssembly.Should().BeNull();

        var definition = await env.ReadDefinitionAsync(command.Id.Value);
        definition.CompileStatusType.Should().Be(Ids.Parameter.DynamicApiCompileStatus.Values.Failed);
        definition.CompileError.Should().StartWith("dynamic_api_republish_required");

        var again = () => env.ExecuteAsync("broken", Ids.Parameter.HttpType.Values.Post);

        (await again.Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should().Be("dynamic_api_republish_required");
    }

    [Fact]
    public async Task Execute_times_out_with_configured_limit()
    {
        await using var env = await TestEnvironment.CreateAsync(
            Ids.Customer.System.Id,
            services => services.AddSingleton(Options.Create(new DynamicApiOptions { TimeoutSeconds = 1 })));
        await env.SaveAndPublishAsync(NewCommand("spin", """
            var i = 0;
            while (true)
            {
                i++;
            }
            """));

        var act = () => env.ExecuteAsync("spin", Ids.Parameter.HttpType.Values.Post);

        (await act.Should().ThrowAsync<TimeoutException>()).Which.Message.Should().Be("dynamic_api_timeout");
    }

    [Fact]
    public void Model_declares_unique_code_and_version_indexes()
    {
        var path = Path.Combine(Path.GetTempPath(), $"bium-dynapi-model-{Guid.NewGuid():N}.db");
        using var provider = BiUMServiceFactory.BuildSqlite(new TestCorrelationContextProvider(), path);
        using var scope = provider.CreateScope();
        var model = scope.ServiceProvider.GetRequiredService<TestBiDbContext>().GetService<IDesignTimeModel>().Model;

        var api = model.FindEntityType(typeof(DomainDynamicApi))!;
        var codeIndex = api.GetIndexes().Single(i => i.Properties.Select(p => p.Name).SequenceEqual([nameof(DomainDynamicApi.Code)]));
        codeIndex.IsUnique.Should().BeTrue();
        codeIndex.GetFilter().Should().Be("\"DELETED\" = 0");
        api.GetIndexes().Should().NotContain(i => i.Properties.Any(p => p.Name == nameof(DomainDynamicApi.TenantId)) && i.IsUnique);

        var version = model.FindEntityType(typeof(DomainDynamicApiVersion))!;
        var codeVersion = version.GetIndexes().Single(i => i.Properties.Select(p => p.Name).SequenceEqual([nameof(DomainDynamicApiVersion.Code), nameof(DomainDynamicApiVersion.Version)]));
        codeVersion.IsDescending.Should().Equal(false, true);
        version.GetIndexes().Should().Contain(i => i.Properties.Select(p => p.Name).SequenceEqual(new[] { nameof(DomainDynamicApiVersion.DynamicApiId), nameof(DomainDynamicApiVersion.Version) }));
    }

    private static SaveDomainDynamicApiCommand NewCommand(string code, string source, Guid? httpType = null) =>
        new()
        {
            Id = Guid.NewGuid(),
            ApplicationId = ApplicationId,
            MicroserviceId = MicroserviceId,
            NameTr = [],
            Code = code,
            HttpType = httpType ?? Ids.Parameter.HttpType.Values.Post,
            SourceCode = source
        };

    private sealed class TestEnvironment : IAsyncDisposable
    {
        private readonly ServiceProvider _provider;
        private readonly string _path;
        private readonly CorrelationContext _correlation;

        private TestEnvironment(ServiceProvider provider, string path, CorrelationContext correlation)
        {
            _provider = provider;
            _path = path;
            _correlation = correlation;
        }

        public static async Task<TestEnvironment> CreateAsync(Guid tenantId, Action<IServiceCollection>? configure = null)
        {
            var path = Path.Combine(Path.GetTempPath(), $"bium-dynapi-{Guid.NewGuid():N}.db");
            var correlation = new TestCorrelationContextProvider
            {
                Context = new CorrelationContext
                {
                    CorrelationId = Guid.NewGuid(),
                    TenantId = tenantId,
                    ApplicationId = ApplicationId
                }
            };
            var provider = BiUMServiceFactory.BuildSqlite(
                correlation,
                path,
                services =>
                {
                    services.AddMemoryCache();
                    services.AddSingleton<DynamicApiRuntimeCache>();
                    services.AddScoped<IDynamicApiService, TestNoOpCatalogDynamicApiService>();
                    configure?.Invoke(services);
                },
                registerRealTranslation: true);

            TestCorrelationContextBootstrap.SharedAccessorInstance.CorrelationContext = correlation.Context;

            using (var scope = provider.CreateScope())
            {
                _ = await scope.ServiceProvider.GetRequiredService<TestBiDbContext>().Database.EnsureCreatedAsync();
            }

            return new TestEnvironment(provider, path, correlation.Context);
        }

        public async Task<ApiResponse> SaveAsync(SaveDomainDynamicApiCommand command)
        {
            UseCorrelation();
            using var scope = _provider.CreateScope();

            var response = await scope.ServiceProvider.GetRequiredService<IDynamicApiService>().SaveDomainDynamicApiAsync(command, CancellationToken.None);
            await CompleteAsync(scope, response.Success);

            return response;
        }

        public async Task<ApiResponse> PublishAsync(Guid id)
        {
            UseCorrelation();
            using var scope = _provider.CreateScope();

            var response = await scope.ServiceProvider.GetRequiredService<IDynamicApiService>().PublishDomainDynamicApiAsync(id, CancellationToken.None);
            await CompleteAsync(scope, response.Success);

            return response;
        }

        public async Task SaveAndPublishAsync(SaveDomainDynamicApiCommand command)
        {
            (await SaveAsync(command)).Success.Should().BeTrue();

            var publish = await PublishAsync(command.Id!.Value);

            publish.Success.Should().BeTrue(string.Join("; ", publish.Messages.Select(m => m.Message)));
        }

        public async Task<object> ExecuteAsync(string code, Guid httpType)
        {
            UseCorrelation();
            using var scope = _provider.CreateScope();
            var service = (DynamicApiService)scope.ServiceProvider.GetRequiredService<IDynamicApiService>();

            return await service.ExecuteAsync(code, httpType, [], null, null, CancellationToken.None);
        }

        public async Task<DomainDynamicApi> ReadDefinitionAsync(Guid id)
        {
            UseCorrelation();
            using var scope = _provider.CreateScope();

            return await scope.ServiceProvider.GetRequiredService<TestBiDbContext>().DomainDynamicApis.AsNoTracking().SingleAsync(x => x.Id == id);
        }

        public async Task<DomainDynamicApiVersion> ReadVersionAsync(Guid dynamicApiId)
        {
            UseCorrelation();
            using var scope = _provider.CreateScope();

            return await scope.ServiceProvider.GetRequiredService<TestBiDbContext>().DomainDynamicApiVersions
                .AsNoTracking()
                .Where(x => x.DynamicApiId == dynamicApiId)
                .OrderByDescending(x => x.Version)
                .FirstAsync();
        }

        public async Task ReplaceAssemblyWithBindingFailureAsync(Guid dynamicApiId, string? sourceCode)
        {
            UseCorrelation();

            var failing = DynamicApiCompiler.Compile("throw new MissingMethodException(\"Gone\", \"Method\");", Guid.NewGuid().ToString("N"));
            failing.Success.Should().BeTrue(failing.Error);

            using var scope = _provider.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<TestBiDbContext>();
            var version = await db.DomainDynamicApiVersions
                .Where(x => x.DynamicApiId == dynamicApiId)
                .OrderByDescending(x => x.Version)
                .FirstAsync();

            version.CompiledAssembly = failing.AssemblyBytes;
            version.EntryPointTypeName = failing.EntryPointTypeName;
            version.AssemblyHash = "stale";

            if (sourceCode is not null)
            {
                version.SourceCode = sourceCode;
            }

            _ = await db.SaveChangesAsync();
            await CompleteAsync(scope, commit: true);
        }

        private static async Task CompleteAsync(IServiceScope scope, bool commit)
        {
            var transaction = scope.ServiceProvider.GetRequiredService<TestBiDbContext>().Database.CurrentTransaction;

            if (transaction is null)
            {
                return;
            }

            if (commit)
            {
                await transaction.CommitAsync();
            }
            else
            {
                await transaction.RollbackAsync();
            }
        }

        private void UseCorrelation()
        {
            TestCorrelationContextBootstrap.SharedAccessorInstance.CorrelationContext = _correlation;
        }

        public async ValueTask DisposeAsync()
        {
            await _provider.DisposeAsync();
            SqliteConnection.ClearAllPools();

            try
            {
                File.Delete(_path);
            }
            catch (IOException)
            {
            }
        }
    }
}