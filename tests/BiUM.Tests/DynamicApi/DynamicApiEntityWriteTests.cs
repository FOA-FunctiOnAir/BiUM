using BiUM.Contract.Models;
using BiUM.Contract.Models.Api;
using BiUM.Core.MessageBroker;
using BiUM.Specialized.Services.DynamicApi;
using BiUM.Tests.Helpers;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;

namespace BiUM.Tests.DynamicApi;

public sealed class DynamicApiEntityWriteTests
{
    private const string TableName = "SAMPLE_NOTES";

    private static readonly Guid TenantId = Guid.Parse("019b4a8e-0000-7000-8000-000000000010");

    [Fact]
    public async Task Entity_insert_is_stamped_and_committed_with_main_transaction()
    {
        await using var env = await EntityEnvironment.CreateAsync();
        var correlation = NewCorrelation();

        await env.RunInsertAsync(correlation, readOnly: false);
        await env.Db.Database.CurrentTransaction!.CommitAsync();

        var rows = await env.ReadRowsAsync();
        rows.Should().ContainSingle();
        rows[0].TenantId.Should().Be(TenantId.ToString());
        rows[0].CorrelationId.Should().Be(correlation.CorrelationId.ToString());
        rows[0].Created.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task Entity_insert_is_rolled_back_with_main_transaction()
    {
        await using var env = await EntityEnvironment.CreateAsync();

        await env.RunInsertAsync(NewCorrelation(), readOnly: false);
        env.Db.Database.CurrentTransaction.Should().NotBeNull();
        await env.Db.Database.CurrentTransaction!.RollbackAsync();

        (await env.ReadRowsAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task Entity_write_is_rejected_on_get_request()
    {
        await using var env = await EntityEnvironment.CreateAsync();

        var act = () => env.RunInsertAsync(NewCorrelation(), readOnly: true);

        (await act.Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should().Be("dynamic_api_write_not_allowed_on_get");
        (await env.ReadRowsAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task Events_are_published_after_commit_when_scope_is_active()
    {
        var publisher = new Mock<IDynamicApiEventPublisher>();
        publisher.Setup(p => p.PublishAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ApiResponse());
        var events = new DynamicApiEvents(publisher.Object);
        var scope = AfterCommitEventScope.BeginOwned();
        scope.Should().NotBeNull();

        try
        {
            var response = await events.PublishAsync("ORDER_CREATED");

            response.Success.Should().BeTrue();
            publisher.Verify(p => p.PublishAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);

            foreach (var action in scope!.DrainActions())
            {
                await action();
            }

            publisher.Verify(p => p.PublishAsync("ORDER_CREATED", It.IsAny<CancellationToken>()), Times.Once);
        }
        finally
        {
            scope!.End();
        }
    }

    [Fact]
    public async Task Events_are_published_immediately_without_scope()
    {
        var publisher = new Mock<IDynamicApiEventPublisher>();
        publisher.Setup(p => p.PublishAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ApiResponse());

        _ = await new DynamicApiEvents(publisher.Object).PublishAsync("ORDER_CREATED");

        publisher.Verify(p => p.PublishAsync("ORDER_CREATED", It.IsAny<CancellationToken>()), Times.Once);
    }

    private static CorrelationContext NewCorrelation() =>
        new()
        {
            CorrelationId = Guid.NewGuid(),
            TenantId = TenantId,
            ApplicationId = Guid.NewGuid()
        };

    private sealed record NoteRow(string Id, string TenantId, string CorrelationId, string? Created);

    private sealed class EntityEnvironment : IAsyncDisposable
    {
        private readonly ServiceProvider _provider;
        private readonly IServiceScope _scope;
        private readonly string _path;
        private readonly DynamicApiCompileResult _compile;

        private EntityEnvironment(ServiceProvider provider, IServiceScope scope, string path, DynamicApiCompileResult compile)
        {
            _provider = provider;
            _scope = scope;
            _path = path;
            _compile = compile;
            Db = scope.ServiceProvider.GetRequiredService<TestBiDbContext>();
        }

        public TestBiDbContext Db { get; }

        public static async Task<EntityEnvironment> CreateAsync()
        {
            var path = Path.Combine(Path.GetTempPath(), $"bium-dynapi-entity-{Guid.NewGuid():N}.db");

            await using (var connection = new SqliteConnection($"Data Source={path}"))
            {
                await connection.OpenAsync();
                await using var cmd = connection.CreateCommand();
                cmd.CommandText = $$"""
                    CREATE TABLE "{{TableName}}" (
                        "ID" TEXT NOT NULL PRIMARY KEY,
                        "CORRELATION_ID" TEXT NULL,
                        "TENANT_ID" TEXT NULL,
                        "ACTIVE" INTEGER NOT NULL DEFAULT 1,
                        "DELETED" INTEGER NOT NULL DEFAULT 0,
                        "CREATED" TEXT NULL,
                        "CREATED_TIME" TEXT NULL,
                        "TITLE" TEXT NULL
                    );
                    """;
                _ = await cmd.ExecuteNonQueryAsync();

                var compile = await CompileInsertHandlerAsync(connection);
                var provider = BiUMServiceFactory.BuildSqlite(new TestCorrelationContextProvider(), path);

                return new EntityEnvironment(provider, provider.CreateScope(), path, compile);
            }
        }

        public async Task RunInsertAsync(CorrelationContext correlation, bool readOnly)
        {
            var handler = new DynamicApiRuntimeCache().GetOrLoad(Guid.NewGuid().ToString(), _compile.AssemblyBytes!, _compile.EntryPointTypeName!);
            var ctx = DynamicApiExecutionContextTestHelper.Create(
                Db,
                correlation: correlation,
                databaseType: DynamicApiSchemaRules.DbTypeSqlite,
                isReadOnlyRequest: readOnly);

            _ = await handler.ExecuteAsync(ctx, CancellationToken.None);
        }

        public async Task<List<NoteRow>> ReadRowsAsync()
        {
            var rows = new List<NoteRow>();

            await using var connection = new SqliteConnection($"Data Source={_path};Pooling=False");
            await connection.OpenAsync();
            await using var cmd = connection.CreateCommand();
            cmd.CommandText = $"SELECT \"ID\", \"TENANT_ID\", \"CORRELATION_ID\", \"CREATED\" FROM \"{TableName}\"";
            await using var reader = await cmd.ExecuteReaderAsync();

            while (await reader.ReadAsync())
            {
                rows.Add(new NoteRow(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.IsDBNull(3) ? null : reader.GetString(3)));
            }

            return rows;
        }

        public async ValueTask DisposeAsync()
        {
            _scope.Dispose();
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

        private static async Task<DynamicApiCompileResult> CompileInsertHandlerAsync(SqliteConnection connection)
        {
            var entityType = DynamicApiEntityCodegen.ToEntityTypeName("main", TableName);
            var source = $$"""
                var notes = ctx.Entity("main", "{{TableName}}");
                notes.Add(new {{entityType}} { Id = Guid.NewGuid().ToString(), Title = "Created by dynamic api" });
                await __dynamicTables.SaveChangesAsync(cancellationToken);
                return new ApiResponse();
                """;

            var references = DynamicApiEntityParser.Parse(source).TableReferences;
            var introspector = DynamicApiTableIntrospectorFactory.Create(DynamicApiSchemaRules.DbTypeSqlite, connection);
            var columns = await introspector.GetColumnsAsync("main", TableName, CancellationToken.None);
            var compile = DynamicApiCompiler.Compile(new DynamicApiCompileRequest
            {
                HandlerSourceCode = DynamicApiSourceTransformer.Transform(
                    DynamicApiHandlerSourceNormalizer.PrepareForCompile(source, null, usesDynamicTables: true),
                    references),
                TypeNameSeed = Guid.NewGuid().ToString("N"),
                UsesDynamicTables = true,
                AdditionalSourceFiles =
                [
                    DynamicApiEntityCodegen.GenerateEntitySource(references[0], columns),
                    DynamicApiEntityCodegen.GenerateDbContextSource([(references[0], columns)]),
                    DynamicApiEntityCodegen.GenerateDbContextFactorySource()
                ]
            });

            compile.Success.Should().BeTrue(compile.Error);

            return compile;
        }
    }
}