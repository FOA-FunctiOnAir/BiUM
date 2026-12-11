using BiUM.Core.Common.Exceptions;
using BiUM.Specialized.Database;
using BiUM.Tests.Helpers;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BiUM.Tests.Database;

public sealed class DbContextInitialiserTests
{
    [Fact]
    public async Task InitialiseAsync_ShouldCreateSchemaWhenNoMigrationsAssemblyExists()
    {
        var path = Path.Combine(Path.GetTempPath(), $"bium-init-{Guid.NewGuid():N}.db");
        var correlation = new TestCorrelationContextProvider();

        try
        {
            await using var sp = BiUMServiceFactory.BuildSqlite(correlation, path, services => AddLogger(services));
            using var scope = sp.CreateScope();

            var db = scope.ServiceProvider.GetRequiredService<TestBiDbContext>();
            var initialiser = new TestInitialiser(db, scope.ServiceProvider);

            await initialiser.InitialiseAsync();
            await initialiser.SeedAsync();

            Assert.Equal(0, await db.DomainDynamicExportRequests.CountAsync());
            Assert.Equal(0, await db.TestCompensatableEntities.CountAsync());
        }
        finally
        {
            SqliteCleanup(path);
        }
    }

    [Fact]
    public async Task InitialiseAsync_ShouldBeIdempotent()
    {
        var path = Path.Combine(Path.GetTempPath(), $"bium-init-{Guid.NewGuid():N}.db");
        var correlation = new TestCorrelationContextProvider();

        try
        {
            await using var sp = BiUMServiceFactory.BuildSqlite(correlation, path, services => AddLogger(services));
            using var scope = sp.CreateScope();

            var initialiser = new TestInitialiser(scope.ServiceProvider.GetRequiredService<TestBiDbContext>(), scope.ServiceProvider);

            await initialiser.InitialiseAsync();
            await initialiser.InitialiseAsync();
        }
        finally
        {
            SqliteCleanup(path);
        }
    }

    [Fact]
    public async Task InitialiseAsync_ShouldWrapFailuresInApplicationStartupExceptionAndLog()
    {
        var logger = new ListLogger<DbContextInitialiser<TestBiDbContext>>();

        await using var sp = BiUMServiceFactory.BuildInMemory(new TestCorrelationContextProvider(), Guid.NewGuid().ToString("N"), services =>
        {
            services.AddSingleton<ILogger<DbContextInitialiser<TestBiDbContext>>>(logger);
        });

        using var scope = sp.CreateScope();

        var db = scope.ServiceProvider.GetRequiredService<TestBiDbContext>();

        await db.DisposeAsync();

        var initialiser = new TestInitialiser(db, scope.ServiceProvider);

        var exception = await Assert.ThrowsAsync<ApplicationStartupException>(() => initialiser.InitialiseAsync());

        Assert.IsType<ObjectDisposedException>(exception.InnerException);
        Assert.Contains(typeof(ObjectDisposedException).FullName!, exception.Message, StringComparison.Ordinal);
        Assert.Contains(logger.Entries, e => e.Level == LogLevel.Error && e.Exception is ObjectDisposedException);
    }

    [Fact]
    public void Constructor_ShouldRequireLogger()
    {
        using var sp = new ServiceCollection().BuildServiceProvider();

        Assert.Throws<InvalidOperationException>(() => new TestInitialiser(null!, sp));
    }

    private static void AddLogger(IServiceCollection services)
    {
        services.AddSingleton<ILogger<DbContextInitialiser<TestBiDbContext>>>(NullLogger<DbContextInitialiser<TestBiDbContext>>.Instance);
    }

    private static void SqliteCleanup(string path)
    {
        SqliteConnection.ClearAllPools();

        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
        }
    }

    private sealed class TestInitialiser : DbContextInitialiser<TestBiDbContext>
    {
        public TestInitialiser(TestBiDbContext dbContext, IServiceProvider serviceProvider)
            : base(dbContext, serviceProvider)
        {
        }
    }
}