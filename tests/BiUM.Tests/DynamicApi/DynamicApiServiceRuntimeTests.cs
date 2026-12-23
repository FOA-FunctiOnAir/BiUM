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

    [Fact]
    public async Task Republish_and_unpublish_follow_the_published_version()
    {
        await using var env = await TestEnvironment.CreateAsync(Ids.Customer.System.Id);
        var command = NewCommand("lifecycle", "return new ApiResponse<int> { Value = 1 };");
        await env.SaveAndPublishAsync(command);

        command.SourceCode = "return new ApiResponse<int> { Value = 2 };";
        (await env.SaveAsync(command)).Success.Should().BeTrue();

        (await env.GetAsync(command.Id!.Value)).HasUnpublishedChanges.Should().BeTrue();
        (await env.ExecuteAsync("lifecycle", Ids.Parameter.HttpType.Values.Post)).Should().BeOfType<ApiResponse<int>>().Which.Value.Should().Be(1);

        (await env.PublishAsync(command.Id.Value)).Success.Should().BeTrue();

        var published = await env.GetAsync(command.Id.Value);
        published.PublishedVersion.Should().Be(2);
        published.HasUnpublishedChanges.Should().BeFalse();
        (await env.ExecuteAsync("lifecycle", Ids.Parameter.HttpType.Values.Post)).Should().BeOfType<ApiResponse<int>>().Which.Value.Should().Be(2);

        var versions = await env.GetVersionsAsync(command.Id.Value);
        versions.Select(v => v.Version).Should().Equal(2, 1);
        versions.Single(v => v.Version == 2).IsPublished.Should().BeTrue();

        (await env.RunAsync(service => service.RepublishDomainDynamicApiVersionAsync(versions.Single(v => v.Version == 1).Id, CancellationToken.None))).Success.Should().BeTrue();

        (await env.ExecuteAsync("lifecycle", Ids.Parameter.HttpType.Values.Post)).Should().BeOfType<ApiResponse<int>>().Which.Value.Should().Be(1);
        (await env.GetVersionsAsync(command.Id.Value)).Should().HaveCount(2);
        (await env.GetAsync(command.Id.Value)).HasUnpublishedChanges.Should().BeTrue();

        var deletePublished = await env.RunAsync(service => service.DeleteDomainDynamicApiAsync(command.Id.Value, CancellationToken.None));
        deletePublished.Success.Should().BeFalse();

        (await env.RunAsync(service => service.UnpublishDomainDynamicApiAsync(command.Id.Value, CancellationToken.None))).Success.Should().BeTrue();

        var notPublished = () => env.ExecuteAsync("lifecycle", Ids.Parameter.HttpType.Values.Post);
        (await notPublished.Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should().Be("dynamic_api_not_published");

        (await env.RunAsync(service => service.DeleteDomainDynamicApiAsync(command.Id.Value, CancellationToken.None))).Success.Should().BeTrue();

        var notFound = () => env.ExecuteAsync("lifecycle", Ids.Parameter.HttpType.Values.Post);
        (await notFound.Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should().Be("dynamic_api_not_found");
    }

    [Fact]
    public async Task Inactive_definition_is_not_executed_and_save_keeps_compile_status()
    {
        await using var env = await TestEnvironment.CreateAsync(Ids.Customer.System.Id);
        var command = NewCommand("toggle", "return new ApiResponse<int> { Value = 5 };");
        await env.SaveAndPublishAsync(command);

        command.Active = false;
        var saved = await env.SaveAsync(command);
        saved.Success.Should().BeTrue();

        var definition = await env.ReadDefinitionAsync(command.Id!.Value);
        definition.Active.Should().BeFalse();
        definition.CompileStatusType.Should().Be(Ids.Parameter.DynamicApiCompileStatus.Values.Success);

        var inactive = () => env.ExecuteAsync("toggle", Ids.Parameter.HttpType.Values.Post);
        (await inactive.Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should().Be("dynamic_api_inactive");

        command.Active = null;
        (await env.SaveAsync(command)).Success.Should().BeTrue();
        (await env.ReadDefinitionAsync(command.Id.Value)).Active.Should().BeFalse();

        command.Active = true;
        (await env.SaveAsync(command)).Success.Should().BeTrue();
        (await env.ExecuteAsync("toggle", Ids.Parameter.HttpType.Values.Post)).Should().BeOfType<ApiResponse<int>>().Which.Value.Should().Be(5);
    }

    [Fact]
    public async Task New_definition_is_active_and_save_returns_its_id()
    {
        await using var env = await TestEnvironment.CreateAsync(Ids.Customer.System.Id);
        var command = NewCommand("created", "return new ApiResponse();");
        command.Id = null;
        command.Active = false;
        command.Description = "desc";

        var saved = await env.SaveAsync(command);

        saved.Success.Should().BeTrue();
        var id = saved.Should().BeOfType<ApiResponse<Guid>>().Which.Value;
        id.Should().NotBe(Guid.Empty);

        var definition = await env.ReadDefinitionAsync(id);
        definition.Active.Should().BeTrue();
        definition.Description.Should().Be("desc");
        definition.PublishedVersion.Should().BeNull();
    }

    [Fact]
    public async Task Firm_tenant_handler_sees_own_system_and_shared_rows_only()
    {
        await using var env = await TestEnvironment.CreateAsync(FirmTenantId);
        await env.SeedTenantRowsAsync(FirmTenantId, OtherTenantId);
        await env.SaveAndPublishAsync(NewCommand("count", "return new ApiResponse<int> { Value = await ctx.Db.TestTenantEntities.CountAsync(cancellationToken) };", Ids.Parameter.HttpType.Values.Get));

        var result = await env.ExecuteAsync("count", Ids.Parameter.HttpType.Values.Get);

        result.Should().BeOfType<ApiResponse<int>>().Which.Value.Should().Be(3);
        (await env.CountTenantRowsAsync()).Should().Be(4);
    }

    [Fact]
    public async Task System_tenant_handler_sees_all_rows()
    {
        await using var env = await TestEnvironment.CreateAsync(Ids.Customer.System.Id);
        await env.SeedTenantRowsAsync(FirmTenantId, OtherTenantId);
        await env.SaveAndPublishAsync(NewCommand("count", "return new ApiResponse<int> { Value = await ctx.Db.TestTenantEntities.CountAsync(cancellationToken) };", Ids.Parameter.HttpType.Values.Get));

        var result = await env.ExecuteAsync("count", Ids.Parameter.HttpType.Values.Get);

        result.Should().BeOfType<ApiResponse<int>>().Which.Value.Should().Be(4);
    }

    [Fact]
    public async Task Firm_tenant_handler_cannot_write_through_db()
    {
        await using var env = await TestEnvironment.CreateAsync(FirmTenantId);
        await env.SaveAndPublishAsync(NewCommand("write", """
            ctx.Db.TestTenantEntities.Add(new BiUM.Tests.Helpers.TestTenantEntity { Name = "x" });
            await ctx.Db.SaveChangesAsync(cancellationToken);
            return new ApiResponse();
            """));

        var act = () => env.ExecuteAsync("write", Ids.Parameter.HttpType.Values.Post);

        (await act.Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should().Be("dynamic_api_db_write_not_allowed");
        (await env.CountTenantRowsAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Firm_tenant_handler_cannot_leave_unsaved_changes()
    {
        await using var env = await TestEnvironment.CreateAsync(FirmTenantId);
        await env.SaveAndPublishAsync(NewCommand("track", """
            ctx.Db.TestTenantEntities.Add(new BiUM.Tests.Helpers.TestTenantEntity { Name = "x" });
            return new ApiResponse();
            """));

        var act = () => env.ExecuteAsync("track", Ids.Parameter.HttpType.Values.Post);

        (await act.Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should().Be("dynamic_api_db_write_not_allowed");
    }

    [Fact]
    public async Task System_tenant_handler_can_write_through_db()
    {
        await using var env = await TestEnvironment.CreateAsync(Ids.Customer.System.Id);
        await env.SaveAndPublishAsync(NewCommand("write", """
            ctx.Db.TestTenantEntities.Add(new BiUM.Tests.Helpers.TestTenantEntity { Name = "x" });
            await ctx.Db.SaveChangesAsync(cancellationToken);
            return new ApiResponse();
            """));

        await env.ExecuteAndCommitAsync("write", Ids.Parameter.HttpType.Values.Post);

        (await env.CountTenantRowsAsync()).Should().Be(1);
    }

    [Fact]
    public async Task Validate_returns_diagnostics_without_saving()
    {
        await using var env = await TestEnvironment.CreateAsync(Ids.Customer.System.Id);

        var invalid = await env.RunAsync(service => service.ValidateDomainDynamicApiAsync(new ValidateDomainDynamicApiCommand
        {
            ApplicationId = ApplicationId,
            MicroserviceId = MicroserviceId,
            HttpType = Ids.Parameter.HttpType.Values.Post,
            SourceCode = "var a = 1;\nint b = \"x\";\nreturn new ApiResponse();"
        }, CancellationToken.None));

        invalid.Success.Should().BeTrue();
        invalid.Value!.Success.Should().BeFalse();
        invalid.Value.Diagnostics.Should().Contain(d => d.StartLine == 2);

        var valid = await env.RunAsync(service => service.ValidateDomainDynamicApiAsync(new ValidateDomainDynamicApiCommand
        {
            ApplicationId = ApplicationId,
            MicroserviceId = MicroserviceId,
            HttpType = Ids.Parameter.HttpType.Values.Post,
            SourceCode = "return new ApiResponse<int> { Value = 1 };"
        }, CancellationToken.None));

        valid.Value!.Success.Should().BeTrue();
        valid.Value.Diagnostics.Should().BeEmpty();
    }

    [Fact]
    public async Task Test_runs_source_and_always_rolls_back()
    {
        await using var env = await TestEnvironment.CreateAsync(Ids.Customer.System.Id);
        var serviceId = Guid.NewGuid();

        var result = await env.RunTestAsync(new TestDomainDynamicApiCommand
        {
            ApplicationId = ApplicationId,
            MicroserviceId = MicroserviceId,
            HttpType = Ids.Parameter.HttpType.Values.Post,
            Parameters = new Dictionary<string, object?> { ["name"] = "x" },
            HttpMocks = [new DynamicApiTestHttpMock { ServiceId = serviceId, Response = System.Text.Json.JsonDocument.Parse("41").RootElement }],
            SourceCode = $$"""
                ctx.Db.TestTenantEntities.Add(new BiUM.Tests.Helpers.TestTenantEntity { Name = "x" });
                await ctx.Db.SaveChangesAsync(cancellationToken);
                var mocked = await ctx.Http.CallService<int>(Guid.Parse("{{serviceId}}"), cancellationToken: cancellationToken);
                var missing = await ctx.Http.Get<int>("/api/other", cancellationToken: cancellationToken);
                await ctx.Events.PublishAsync("code", cancellationToken);
                await ctx.Cache.SetAsync("k", 1, cancellationToken: cancellationToken);
                return new ApiResponse<int> { Value = mocked.Value + 1 + (missing.Success ? 100 : 0) };
                """
        });

        result.Success.Should().BeTrue(result.Error);
        result.Result.Should().BeOfType<System.Text.Json.JsonElement>().Which.GetProperty("value").GetInt32().Should().Be(42);
        result.HttpCalls.Should().HaveCount(2);
        result.HttpCalls.Should().Contain(c => c.Mocked && c.Target == serviceId.ToString());
        result.HttpCalls.Should().Contain(c => !c.Mocked && c.Target == "/api/other");
        result.Events.Should().ContainSingle(e => e.EventCode == "code");
        (await env.CountTenantRowsAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Test_of_get_api_blocks_writes_and_reports_compile_errors()
    {
        await using var env = await TestEnvironment.CreateAsync(Ids.Customer.System.Id);

        var write = await env.RunTestAsync(new TestDomainDynamicApiCommand
        {
            ApplicationId = ApplicationId,
            MicroserviceId = MicroserviceId,
            HttpType = Ids.Parameter.HttpType.Values.Get,
            SourceCode = """
                ctx.Db.TestTenantEntities.Add(new BiUM.Tests.Helpers.TestTenantEntity { Name = "x" });
                await ctx.Db.SaveChangesAsync(cancellationToken);
                return new ApiResponse();
                """
        });

        write.Success.Should().BeFalse();
        write.Error.Should().Contain("dynamic_api_db_write_not_allowed");
        (await env.CountTenantRowsAsync()).Should().Be(0);

        var broken = await env.RunTestAsync(new TestDomainDynamicApiCommand
        {
            ApplicationId = ApplicationId,
            MicroserviceId = MicroserviceId,
            HttpType = Ids.Parameter.HttpType.Values.Post,
            SourceCode = "return new ApiResponse<int> { Value = MissingSymbol };"
        });

        broken.Success.Should().BeFalse();
        broken.Diagnostics.Should().Contain(d => d.Code == "CS0103" && d.StartLine == 1);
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

        public async Task<ApiResponse<Guid>> SaveAsync(SaveDomainDynamicApiCommand command)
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

        public async Task<TResponse> RunAsync<TResponse>(Func<DynamicApiService, Task<TResponse>> action)
            where TResponse : ApiResponse
        {
            UseCorrelation();
            using var scope = _provider.CreateScope();
            var service = (DynamicApiService)scope.ServiceProvider.GetRequiredService<IDynamicApiService>();

            var response = await action(service);
            await CompleteAsync(scope, response.Success);

            return response;
        }

        public async Task<DomainDynamicApiDto> GetAsync(Guid id) =>
            (await RunAsync(service => service.GetDomainDynamicApiAsync(id, CancellationToken.None))).Value!;

        public async Task<IReadOnlyList<DomainDynamicApiVersionsDto>> GetVersionsAsync(Guid id) =>
            (await RunAsync(service => service.GetDomainDynamicApiVersionsAsync(id, CancellationToken.None))).Value!;

        public async Task<DynamicApiTestResultDto> RunTestAsync(TestDomainDynamicApiCommand command)
        {
            var response = await RunAsync(service => service.TestDomainDynamicApiAsync(command, CancellationToken.None));

            response.Success.Should().BeTrue(string.Join("; ", response.Messages.Select(m => m.Message)));

            return response.Value!;
        }

        public async Task ExecuteAndCommitAsync(string code, Guid httpType)
        {
            UseCorrelation();
            using var scope = _provider.CreateScope();
            var service = (DynamicApiService)scope.ServiceProvider.GetRequiredService<IDynamicApiService>();

            _ = await service.ExecuteAsync(code, httpType, [], null, null, CancellationToken.None);
            await CompleteAsync(scope, commit: true);
        }

        public async Task SeedTenantRowsAsync(Guid ownTenantId, Guid otherTenantId)
        {
            UseCorrelation();
            using var scope = _provider.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<TestBiDbContext>();
            var shared = new TestTenantEntity { Id = Guid.NewGuid(), TenantId = ownTenantId, Name = "shared" };

            db.TestTenantEntities.AddRange(
                new TestTenantEntity { Id = Guid.NewGuid(), TenantId = ownTenantId, Name = "own" },
                new TestTenantEntity { Id = Guid.NewGuid(), TenantId = otherTenantId, Name = "other" },
                new TestTenantEntity { Id = Guid.NewGuid(), TenantId = Ids.Customer.System.Id, Name = "system" },
                shared);
            _ = await db.SaveChangesAsync();
            _ = await db.TestTenantEntities.Where(x => x.Id == shared.Id).ExecuteUpdateAsync(u => u.SetProperty(x => x.TenantId, Guid.Empty));
            await CompleteAsync(scope, commit: true);
        }

        public async Task<int> CountTenantRowsAsync()
        {
            UseCorrelation();
            using var scope = _provider.CreateScope();

            return await scope.ServiceProvider.GetRequiredService<TestBiDbContext>().TestTenantEntities.CountAsync();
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