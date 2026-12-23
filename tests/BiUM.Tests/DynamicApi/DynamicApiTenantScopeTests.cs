using BiUM.Core.Constants;
using BiUM.Infrastructure.Common.Models;
using BiUM.Tests.Helpers;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using System.Collections.Concurrent;
using System.Diagnostics;
using Xunit;

namespace BiUM.Tests.DynamicApi;

public sealed class DynamicApiTenantScopeTests : IDisposable
{
    private static readonly Guid _tenantA = Guid.Parse("01a2a2d2-0000-7000-8000-00000000000a");
    private static readonly Guid _tenantB = Guid.Parse("01a2a2d2-0000-7000-8000-00000000000b");

    private readonly string _databasePath = Path.Combine(Path.GetTempPath(), $"dynamic-api-tenant-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;

    public DynamicApiTenantScopeTests()
    {
        _provider = BiUMServiceFactory.BuildSqlite(new TestCorrelationContextProvider(), _databasePath);

        using var scope = _provider.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<TestBiDbContext>();
        context.Database.EnsureCreated();
        context.DomainDynamicApis.AddRange(
            Api("a", _tenantA),
            Api("b", _tenantB),
            Api("system", Ids.Customer.System.Id),
            Api("shared", Guid.Empty));
        context.SaveChanges();
        context.Database.CurrentTransaction?.Commit();
    }

    [Fact]
    public async Task Outside_dynamic_api_scope_all_tenants_are_visible()
    {
        using var scope = _provider.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<TestBiDbContext>();

        var codes = await context.DomainDynamicApis.Select(x => x.Code).OrderBy(x => x).ToListAsync();

        codes.Should().Equal("a", "b", "shared", "system");
    }

    [Fact]
    public async Task Inside_dynamic_api_scope_own_system_and_shared_rows_are_visible()
    {
        using var scope = _provider.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<TestBiDbContext>();

        List<string> codes;

        using (context.BeginDynamicApiScope(_tenantA, writeBlocked: true))
        {
            codes = await context.DomainDynamicApis.Select(x => x.Code).OrderBy(x => x).ToListAsync();
        }

        codes.Should().Equal("a", "shared", "system");

        var afterScope = await context.DomainDynamicApis.CountAsync();

        afterScope.Should().Be(4);
    }

    [Fact]
    public async Task Same_context_switches_between_tenants()
    {
        using var scope = _provider.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<TestBiDbContext>();

        using (context.BeginDynamicApiScope(_tenantB, writeBlocked: false))
        {
            var codes = await context.DomainDynamicApis.Select(x => x.Code).ToListAsync();

            codes.Should().Contain("b").And.NotContain("a");
        }

        using (context.BeginDynamicApiScope(_tenantA, writeBlocked: false))
        {
            var codes = await context.DomainDynamicApis.Select(x => x.Code).ToListAsync();

            codes.Should().Contain("a").And.NotContain("b");
        }
    }

    [Fact]
    public void Sql_of_normal_queries_has_no_tenant_condition()
    {
        using var scope = _provider.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<TestBiDbContext>();

        var sql = context.DomainDynamicApis.Where(x => x.Code == "a").ToQueryString();
        var where = sql[sql.IndexOf("WHERE", StringComparison.Ordinal)..];

        where.Should().NotContain("TENANT_ID");

        using (context.BeginDynamicApiScope(_tenantA, writeBlocked: false))
        {
            var scopedSql = context.DomainDynamicApis.Where(x => x.Code == "a").ToQueryString();
            var scopedWhere = scopedSql[scopedSql.IndexOf("WHERE", StringComparison.Ordinal)..];

            scopedWhere.Should().Contain("TENANT_ID");
        }
    }

    [Fact]
    public void Scoped_sql_sends_the_tenant_as_a_parameter()
    {
        using var scope = _provider.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<TestBiDbContext>();

        using (context.BeginDynamicApiScope(_tenantA, writeBlocked: false))
        {
            var sql = context.DomainDynamicApis.Where(x => x.Code == "a").ToQueryString();
            var where = sql[sql.IndexOf("WHERE", StringComparison.Ordinal)..];

            where.Should().NotContainEquivalentOf(_tenantA.ToString());
            where.Should().MatchRegex("TENANT_ID\" = @");
        }
    }

    [Fact]
    public async Task All_tenants_share_one_sql_command()
    {
        using var scope = _provider.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<TestBiDbContext>();
        using var recorder = new CommandTextRecorder(context);

        for (var i = 0; i < 20; i++)
        {
            using (context.BeginDynamicApiScope(Guid.NewGuid(), writeBlocked: true))
            {
                await context.DomainDynamicApis.Where(x => x.Code != "compile-count").CountAsync();
            }
        }

        recorder.CommandTexts.Where(x => x.Contains("compile-count", StringComparison.Ordinal)).Distinct().Should().HaveCount(1);
    }

    [Fact]
    public async Task Writes_are_rejected_while_write_blocked()
    {
        using var scope = _provider.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<TestBiDbContext>();

        using (context.BeginDynamicApiScope(_tenantA, writeBlocked: true))
        {
            context.DomainDynamicApis.Add(Api("blocked", _tenantA));

            var act = () => context.SaveChangesAsync();

            await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("dynamic_api_db_write_not_allowed");
        }

        context.ChangeTracker.Clear();
        context.DomainDynamicApis.Add(Api("allowed", _tenantA));

        var saved = await context.SaveChangesAsync();

        saved.Should().BeGreaterThan(0);
    }

    private sealed class CommandTextRecorder : IObserver<DiagnosticListener>, IObserver<KeyValuePair<string, object?>>, IDisposable
    {
        private readonly DbContext _context;
        private readonly IDisposable _allListeners;
        private readonly List<IDisposable> _subscriptions = [];
        private readonly ConcurrentQueue<string> _commandTexts = new();

        public CommandTextRecorder(DbContext context)
        {
            _context = context;
            _allListeners = DiagnosticListener.AllListeners.Subscribe(this);
        }

        public IReadOnlyList<string> CommandTexts => [.. _commandTexts];

        public void OnNext(DiagnosticListener value)
        {
            if (value.Name == DbLoggerCategory.Name)
            {
                lock (_subscriptions)
                {
                    _subscriptions.Add(value.Subscribe(this));
                }
            }
        }

        public void OnNext(KeyValuePair<string, object?> value)
        {
            if (value.Key == RelationalEventId.CommandExecuting.Name && value.Value is CommandEventData data && ReferenceEquals(data.Context, _context))
            {
                _commandTexts.Enqueue(data.Command.CommandText);
            }
        }

        public void OnCompleted()
        {
        }

        public void OnError(Exception error)
        {
        }

        public void Dispose()
        {
            _allListeners.Dispose();

            lock (_subscriptions)
            {
                foreach (var subscription in _subscriptions)
                {
                    subscription.Dispose();
                }
            }
        }
    }

    public void Dispose()
    {
        _provider.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

        if (File.Exists(_databasePath))
        {
            File.Delete(_databasePath);
        }
    }

    private static DomainDynamicApi Api(string code, Guid tenantId) =>
        new()
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ApplicationId = Guid.NewGuid(),
            MicroserviceId = Guid.NewGuid(),
            Code = code,
            Name = code,
            SourceCode = "return new ApiResponse();"
        };
}