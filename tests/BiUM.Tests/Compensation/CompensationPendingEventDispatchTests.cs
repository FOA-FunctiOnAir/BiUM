using BiUM.Contract.Models;
using BiUM.Core.MessageBroker;
using BiUM.Core.MessageBroker.Events;
using BiUM.Core.MessageBroker.RabbitMQ;
using BiUM.Infrastructure.Common.Models;
using BiUM.Infrastructure.Services.Authorization;
using BiUM.Specialized.Services.Compensation;
using BiUM.Tests.Helpers;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;

namespace BiUM.Tests.Compensation;

public sealed class CompensationPendingEventDispatchTests : IDisposable
{
    private readonly string _databasePath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.db");
    private readonly CorrelationContextAccessor _accessor = new();
    private readonly Mock<IRabbitMQClient> _rabbitMqClient = new();
    private readonly Mock<IRabbitMQSerializer> _serializer = new();
    private readonly List<CorrelationContext?> _published = [];

    [Fact]
    public async Task Every_pending_event_is_published_with_the_identity_of_the_session()
    {
        var sessionId = Guid.NewGuid();
        var context = CorrelationTestHelper.CreateBpmnLike(Guid.NewGuid(), Guid.NewGuid(), compensationSessionId: sessionId);
        var provider = new TestCorrelationContextProvider { Context = context };

        await using var serviceProvider = BiUMServiceFactory.BuildSqlite(provider, _databasePath);
        using var scope = serviceProvider.CreateScope();

        var dbContext = await CreateDatabaseAsync(scope.ServiceProvider, sessionId, 3);
        var service = CreateService(scope.ServiceProvider, dbContext);

        _accessor.CorrelationContext = context;

        await service.DispatchPendingEventsAsync(sessionId, CancellationToken.None);

        Assert.Equal(3, _published.Count);
        Assert.Equal(3, _published.Select(x => x!.CorrelationId).Distinct().Count());
        Assert.All(_published, x =>
        {
            Assert.Equal(context.TenantId, x!.TenantId);
            Assert.Equal(context.ApplicationId, x.ApplicationId);
            Assert.Equal(context.ClientHost, x.ClientHost);
            Assert.NotEqual(context.CorrelationId, x.CorrelationId);
            Assert.Null(x.CompensationSessionId);
        });
        Assert.Same(context, _accessor.CorrelationContext);
    }

    [Fact]
    public async Task Handler_dispatches_with_the_identity_of_the_message_after_the_commit()
    {
        var context = CorrelationTestHelper.CreateBpmnLike(Guid.NewGuid(), Guid.NewGuid());
        var compensation = new Mock<ICompensationService>();
        CorrelationContext? dispatched = null;

        compensation
            .Setup(x => x.CommitSessionAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .Returns(ChangeAndRestoreAsync);
        compensation
            .Setup(x => x.DispatchPendingEventsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .Callback(() => dispatched = _accessor.CorrelationContext)
            .Returns(Task.CompletedTask);

        _accessor.CorrelationContext = context;

        await new CompensationSessionFinalizedHandler(compensation.Object, _accessor).HandleAsync(
            new CompensationSessionFinalizedEvent { CompensationSessionId = Guid.NewGuid(), Success = true },
            CancellationToken.None);

        Assert.Equal(context.TenantId, dispatched?.TenantId);
        Assert.Equal(context.ApplicationId, dispatched?.ApplicationId);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        File.Delete(_databasePath);
    }

    private async Task ChangeAndRestoreAsync()
    {
        var previous = _accessor.CorrelationContext;

        _accessor.CorrelationContext = previous!.WithCompensationSessionId(Guid.Empty);

        await Task.Yield();

        _accessor.CorrelationContext = previous;
    }

    private async Task<TestBiDbContext> CreateDatabaseAsync(IServiceProvider serviceProvider, Guid sessionId, int count)
    {
        var dbContext = serviceProvider.GetRequiredService<TestBiDbContext>();

        await dbContext.Database.OpenConnectionAsync();
        await dbContext.Database.EnsureCreatedAsync();

        for (var i = 0; i < count; i++)
        {
            dbContext.DomainPendingEvents.Add(new DomainPendingEvent
            {
                Id = Guid.NewGuid(),
                CorrelationId = Guid.NewGuid(),
                CompensationSessionId = sessionId,
                EventClrTypeName = typeof(AuthorizationCacheChangedEvent).AssemblyQualifiedName!,
                Payload = [1],
                Active = true
            });
        }

        await dbContext.SaveChangesAsync();
        await dbContext.Database.ExecuteSqlRawAsync("ATTACH DATABASE ':memory:' AS dbo");
        await dbContext.Database.ExecuteSqlRawAsync("CREATE TABLE dbo.\"__PENDING_EVENT\" AS SELECT * FROM main.\"__PENDING_EVENT\"");

        dbContext.ChangeTracker.Clear();

        return dbContext;
    }

    private CompensationService CreateService(IServiceProvider serviceProvider, TestBiDbContext dbContext)
    {
        _serializer
            .Setup(x => x.DeserializeAsync(It.IsAny<ReadOnlyMemory<byte>>(), It.IsAny<Type>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => new AuthorizationCacheChangedEvent { CorrelationId = Guid.NewGuid() });

        _rabbitMqClient
            .Setup(x => x.PublishAsync(It.IsAny<IBaseEvent>(), It.IsAny<CancellationToken>()))
            .Callback(() => _published.Add(_accessor.CorrelationContext))
            .Returns(Task.CompletedTask);

        return new CompensationService(
            dbContext,
            serviceProvider.GetRequiredService<IConfiguration>(),
            _accessor,
            _rabbitMqClient.Object,
            _serializer.Object);
    }
}