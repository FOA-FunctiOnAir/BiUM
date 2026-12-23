using BiUM.Contract.Models;
using BiUM.Core.HttpClients;
using BiUM.Specialized.Database;
using BiUM.Specialized.Services.DynamicApi;
using BiUM.Tests.Helpers;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BiUM.Tests.DynamicApi;

internal static class DynamicApiExecutionContextTestHelper
{
    internal static DynamicApiExecutionContext Create(
        IDbContext db,
        IReadOnlyDictionary<string, object?>? parameters = null,
        int? pageStart = null,
        int? pageSize = null,
        CorrelationContext? correlation = null,
        Guid? dynamicApiId = null,
        string databaseType = DynamicApiSchemaRules.DbTypePostgresql,
        IMemoryCache? memoryCache = null,
        bool isReadOnlyRequest = false,
        IDynamicApiEvents? events = null,
        Guid? tenantId = null,
        IDynamicApiHttp? http = null)
    {
        var apiId = dynamicApiId ?? Guid.Empty;
        memoryCache ??= new MemoryCache(new MemoryCacheOptions());

        return new DynamicApiExecutionContext(
            db,
            parameters ?? new Dictionary<string, object?>(),
            pageStart,
            pageSize,
            correlation,
            apiId,
            http ?? new DynamicApiHttp(Mock.Of<IHttpClientsService>()),
            new DynamicApiCache(apiId, tenantId, null),
            new DynamicApiMemoryCache(apiId, tenantId, memoryCache),
            events ?? new DynamicApiEvents(new NoOpDynamicApiEventPublisher()),
            databaseType,
            isReadOnlyRequest);
    }

    internal static SqliteTestDb CreateSqliteDb(string sharedMemoryName, TestCorrelationContextProvider? correlationProvider = null)
    {
        var provider = BiUMServiceFactory.BuildSqlite(
            correlationProvider ?? new TestCorrelationContextProvider(),
            $"{sharedMemoryName};Mode=Memory;Cache=Shared");
        var scope = provider.CreateScope();

        return new SqliteTestDb(provider, scope, scope.ServiceProvider.GetRequiredService<IDbContext>());
    }

    internal sealed class SqliteTestDb : IAsyncDisposable
    {
        private readonly ServiceProvider _provider;
        private readonly IServiceScope _scope;

        public SqliteTestDb(ServiceProvider provider, IServiceScope scope, IDbContext db)
        {
            _provider = provider;
            _scope = scope;
            Db = db;
        }

        public IDbContext Db { get; }

        public async ValueTask DisposeAsync()
        {
            _scope.Dispose();
            await _provider.DisposeAsync();
        }
    }
}