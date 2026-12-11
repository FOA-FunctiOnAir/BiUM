using BiUM.Bolt.Database;
using BiUM.Bolt.Interceptors;
using BiUM.Bolt.Services;
using BiUM.Contract.Models.Api;
using BiUM.Core.Common.Configs;
using BiUM.Core.Constants;
using BiUM.Core.Locking;
using BiUM.Infrastructure.Services.Locking;
using BiUM.Specialized.Database;
using BiUM.Specialized.Interceptors;
using BiUM.Specialized.Services;
using BiUM.Tests.Helpers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace BiUM.Tests.Bolt;

public sealed class BoltSyncServicesTests
{
    [Fact]
    public async Task CompareStartAsync_ShouldBeDeniedOutsideTheWriter()
    {
        await using var sp = BuildProvider(ReaderOptions());
        using var scope = sp.CreateScope();

        var response = await scope.ServiceProvider.GetRequiredService<IBoltCompareService>().StartAsync(CancellationToken.None);

        AssertMessage(response, BoltPermissions.WriteNotAllowedMessageCode);
        Assert.Null(response.Value);
    }

    [Fact]
    public async Task CompareStartAsync_ShouldRequireSystemApplication()
    {
        await using var sp = BuildProvider(WriterOptions(), tenantId: Guid.NewGuid());
        using var scope = sp.CreateScope();

        var response = await scope.ServiceProvider.GetRequiredService<IBoltCompareService>().StartAsync(CancellationToken.None);

        AssertMessage(response, BoltPermissions.SystemApplicationRequiredMessageCode);
    }

    [Fact]
    public async Task CompareStartAsync_ShouldBeDeniedWithoutBoltContext()
    {
        await using var sp = BuildProvider(WriterOptions(), withBoltContext: false);
        using var scope = sp.CreateScope();

        var response = await scope.ServiceProvider.GetRequiredService<IBoltCompareService>().StartAsync(CancellationToken.None);

        AssertMessage(response, BoltPermissions.WriteNotAllowedMessageCode);
    }

    [Fact]
    public async Task CompareStartAsync_ShouldStartJobAndRejectSecondStartWhileRunning()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        await using var sp = BuildProvider(WriterOptions(), configure: services =>
        {
            services.AddScoped<IBoltPushSource>(_ => new GatedSource(gate.Task));
        });

        using var scope = sp.CreateScope();

        var service = scope.ServiceProvider.GetRequiredService<IBoltCompareService>();
        var first = await service.StartAsync(CancellationToken.None);

        Assert.True(first.Success);
        Assert.Equal(BoltJobStatuses.Running, first.Value!.Status);

        var second = await service.StartAsync(CancellationToken.None);

        AssertMessage(second, BoltCompareService.AlreadyRunningMessageCode);

        gate.SetResult();
    }

    [Fact]
    public async Task PushItemAsync_ShouldReportUnknownKey()
    {
        await using var sp = BuildProvider(WriterOptions());
        using var scope = sp.CreateScope();

        var response = await scope.ServiceProvider.GetRequiredService<IBoltCompareService>().PushItemAsync("missing", CancellationToken.None);

        AssertMessage(response, BoltCompareService.ItemNotFoundMessageCode);
    }

    [Fact]
    public async Task PushItemAsync_ShouldBeRejectedWhileCompareIsRunning()
    {
        await using var sp = BuildProvider(WriterOptions());
        using var scope = sp.CreateScope();

        var store = sp.GetRequiredService<BoltStatusStore>();

        await store.SaveCompareAsync(new BoltCompareJobDto { Id = Guid.NewGuid(), Status = BoltJobStatuses.Running });
        await store.SaveCompareItemsAsync([NewItem("Source", Guid.NewGuid(), BoltCompareKinds.Changed)]);

        var key = (await store.GetCompareItemsAsync(store.ServiceKey))[0].Key;
        var response = await scope.ServiceProvider.GetRequiredService<IBoltCompareService>().PushItemAsync(key, CancellationToken.None);

        AssertMessage(response, BoltCompareService.AlreadyRunningMessageCode);
    }

    [Fact]
    public async Task PushItemAsync_ShouldRejectBoltOnlyItems()
    {
        await using var sp = BuildProvider(WriterOptions());
        using var scope = sp.CreateScope();

        var item = NewItem("Source", Guid.NewGuid(), BoltCompareKinds.BoltOnly);

        await sp.GetRequiredService<BoltStatusStore>().SaveCompareItemsAsync([item]);

        var response = await scope.ServiceProvider.GetRequiredService<IBoltCompareService>().PushItemAsync(item.Key, CancellationToken.None);

        AssertMessage(response, BoltCompareService.ItemBoltOnlyMessageCode);
    }

    [Fact]
    public async Task PushItemAsync_ShouldReportMissingSource()
    {
        await using var sp = BuildProvider(WriterOptions());
        using var scope = sp.CreateScope();

        var item = NewItem("Unregistered", Guid.NewGuid(), BoltCompareKinds.Changed);

        await sp.GetRequiredService<BoltStatusStore>().SaveCompareItemsAsync([item]);

        var response = await scope.ServiceProvider.GetRequiredService<IBoltCompareService>().PushItemAsync(item.Key, CancellationToken.None);

        AssertMessage(response, BoltCompareService.ItemNotFoundMessageCode);
    }

    [Fact]
    public async Task PushItemAsync_ShouldReturnPushFailureAndKeepItem()
    {
        var rootId = Guid.NewGuid();

        await using var sp = BuildProvider(WriterOptions(), configure: services =>
        {
            services.AddScoped<IBoltPushSource>(_ => new BoltBulkPushJobRunnerTests.FakePushSource("Source", 0, [rootId], null) { FailIds = [rootId] });
        });

        using var scope = sp.CreateScope();

        var store = sp.GetRequiredService<BoltStatusStore>();
        var item = NewItem("Source", rootId, BoltCompareKinds.Changed);

        await store.SaveCompareItemsAsync([item]);

        var response = await scope.ServiceProvider.GetRequiredService<IBoltCompareService>().PushItemAsync(item.Key, CancellationToken.None);

        Assert.False(response.Success);
        Assert.Contains(response.Messages, m => m.Message == "push failed");
        Assert.Single(await store.GetCompareItemsAsync(store.ServiceKey));
    }

    [Fact]
    public async Task PushItemAsync_ShouldRemoveItemWhenNoDifferenceRemainsAndUpdateCounts()
    {
        var rootId = Guid.NewGuid();

        await using var sp = BuildProvider(WriterOptions(), configure: services =>
        {
            services.AddScoped<IBoltPushSource>(_ => new BoltBulkPushJobRunnerTests.FakePushSource("Source", 0, [rootId], null));
        });

        using var scope = sp.CreateScope();

        var store = sp.GetRequiredService<BoltStatusStore>();
        var item = NewItem("Source", rootId, BoltCompareKinds.Changed);
        var error = NewItem("Other", Guid.NewGuid(), BoltCompareKinds.Error);

        await store.SaveCompareItemsAsync([item, error]);
        await store.SaveCompareAsync(new BoltCompareJobDto { Id = Guid.NewGuid(), Status = BoltJobStatuses.CompletedWithErrors, DifferenceCount = 1, ErrorCount = 1 });

        var response = await scope.ServiceProvider.GetRequiredService<IBoltCompareService>().PushItemAsync(item.Key, CancellationToken.None);

        Assert.True(response.Success);

        var items = await store.GetCompareItemsAsync(store.ServiceKey);
        var job = await store.GetCompareAsync();

        Assert.Single(items);
        Assert.Equal(error.Key, items[0].Key);
        Assert.Equal(0, job!.DifferenceCount);
        Assert.Equal(1, job.ErrorCount);
    }

    [Fact]
    public async Task DeleteItemAsync_ShouldRejectItemsThatAreNotBoltOnly()
    {
        await using var sp = BuildProvider(WriterOptions());
        using var scope = sp.CreateScope();

        var item = NewItem("Source", Guid.NewGuid(), BoltCompareKinds.Changed);

        await sp.GetRequiredService<BoltStatusStore>().SaveCompareItemsAsync([item]);

        var response = await scope.ServiceProvider.GetRequiredService<IBoltCompareService>().DeleteItemAsync(item.Key, CancellationToken.None);

        AssertMessage(response, BoltCompareService.ItemNotBoltOnlyMessageCode);
    }

    [Fact]
    public async Task DeleteItemAsync_ShouldDeleteBoltSubtreeAndRemoveItem()
    {
        await using var sp = BuildProvider(WriterOptions());

        var root = new BoltEntityServiceTests.TestNode { Id = Guid.NewGuid(), TenantId = Ids.Customer.System.Id };
        var child = new BoltEntityServiceTests.TestNode { Id = Guid.NewGuid(), TenantId = Ids.Customer.System.Id, ParentId = root.Id };
        var grandChild = new BoltEntityServiceTests.TestNode { Id = Guid.NewGuid(), TenantId = Ids.Customer.System.Id, ParentId = child.Id };
        var other = new BoltEntityServiceTests.TestNode { Id = Guid.NewGuid(), TenantId = Ids.Customer.System.Id };

        using (var seedScope = sp.CreateScope())
        {
            var bolt = seedScope.ServiceProvider.GetRequiredService<BoltEntityServiceTests.EntityTestBoltContext>();

            bolt.Nodes.AddRange(root, child, grandChild, other);

            await bolt.SaveChangesAsync();
        }

        var store = sp.GetRequiredService<BoltStatusStore>();
        var item = new BoltCompareItemDto
        {
            Key = BoltCompareEngine.BuildKey("Nodes", root.Id),
            Source = "Nodes",
            RootId = root.Id,
            RootTable = nameof(BoltEntityServiceTests.EntityTestContext.Nodes),
            Kind = BoltCompareKinds.BoltOnly
        };

        await store.SaveCompareItemsAsync([item]);

        using (var scope = sp.CreateScope())
        {
            var response = await scope.ServiceProvider.GetRequiredService<IBoltCompareService>().DeleteItemAsync(item.Key, CancellationToken.None);

            Assert.True(response.Success);
        }

        using (var verifyScope = sp.CreateScope())
        {
            var nodes = await verifyScope.ServiceProvider.GetRequiredService<BoltEntityServiceTests.EntityTestBoltContext>().Nodes.IgnoreQueryFilters().AsNoTracking().ToListAsync();

            Assert.True(nodes.Single(n => n.Id == root.Id).Deleted);
            Assert.True(nodes.Single(n => n.Id == child.Id).Deleted);
            Assert.True(nodes.Single(n => n.Id == grandChild.Id).Deleted);
            Assert.False(nodes.Single(n => n.Id == other.Id).Deleted);
        }

        Assert.Empty(await store.GetCompareItemsAsync(store.ServiceKey));
    }

    [Fact]
    public async Task EqualizeStartAsync_ShouldBeDeniedOnTheWriter()
    {
        await using var sp = BuildProvider(WriterOptions(), initialiser: Mock.Of<IBoltDbContextInitialiser>());
        using var scope = sp.CreateScope();

        var response = await scope.ServiceProvider.GetRequiredService<IBoltEqualizeService>().StartAsync(CancellationToken.None);

        AssertMessage(response, BoltPermissions.ReadNotAllowedMessageCode);
    }

    [Fact]
    public async Task EqualizeStartAsync_ShouldBeDeniedWithoutInitialiser()
    {
        await using var sp = BuildProvider(ReaderOptions());
        using var scope = sp.CreateScope();

        var response = await scope.ServiceProvider.GetRequiredService<IBoltEqualizeService>().GetStatusAsync(CancellationToken.None);

        AssertMessage(response, BoltPermissions.ReadNotAllowedMessageCode);
        Assert.Null(response.Value);
    }

    [Fact]
    public async Task EqualizeStartAsync_ShouldRequireSystemApplication()
    {
        await using var sp = BuildProvider(ReaderOptions(), tenantId: Guid.NewGuid(), initialiser: Mock.Of<IBoltDbContextInitialiser>());
        using var scope = sp.CreateScope();

        var response = await scope.ServiceProvider.GetRequiredService<IBoltEqualizeService>().StartAsync(CancellationToken.None);

        AssertMessage(response, BoltPermissions.SystemApplicationRequiredMessageCode);
    }

    [Fact]
    public async Task EqualizeStartAsync_ShouldStartManualRunAndReportStatus()
    {
        var gate = new TaskCompletionSource<BoltEqualizeResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var initialiser = new Mock<IBoltDbContextInitialiser>();
        var lastApplied = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);

        initialiser.Setup(x => x.EqualizeAsync(It.IsAny<CancellationToken>())).Returns(() => gate.Task);
        initialiser.Setup(x => x.GetPendingAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new BoltPendingInfo { PendingGroups = 2, PendingTransactions = 5, LastAppliedTransactionAt = lastApplied, LastError = "old" });

        await using var sp = BuildProvider(ReaderOptions(), initialiser: initialiser.Object);
        using var scope = sp.CreateScope();

        var service = scope.ServiceProvider.GetRequiredService<IBoltEqualizeService>();
        var started = await service.StartAsync(CancellationToken.None);

        Assert.True(started.Success);
        Assert.Equal(BoltEqualizeTriggers.Manual, started.Value!.Trigger);

        AssertMessage(await service.StartAsync(CancellationToken.None), BoltEqualizeService.AlreadyRunningMessageCode);

        var status = await service.GetStatusAsync(CancellationToken.None);

        Assert.True(status.Success);
        Assert.Equal(2, status.Value!.PendingGroups);
        Assert.Equal(5, status.Value.PendingTransactions);
        Assert.Equal(lastApplied, status.Value.LastAppliedTransactionAt);
        Assert.Equal("old", status.Value.LastError);
        Assert.Equal(started.Value.Id, status.Value.LastRun!.Id);

        gate.SetResult(new BoltEqualizeResult());
    }

    [Fact]
    public async Task BulkPushStartAsync_ShouldBeDeniedOutsideTheWriter()
    {
        await using var sp = BuildProvider(ReaderOptions());
        using var scope = sp.CreateScope();

        var service = scope.ServiceProvider.GetRequiredService<IBoltBulkPushService>();

        AssertMessage(await service.StartAsync(CancellationToken.None), BoltPermissions.WriteNotAllowedMessageCode);
        AssertMessage(await service.GetAsync(Guid.NewGuid(), CancellationToken.None), BoltPermissions.WriteNotAllowedMessageCode);
    }

    [Fact]
    public async Task BulkPushStartAsync_ShouldStartJobAndReadItBack()
    {
        await using var sp = BuildProvider(WriterOptions());
        using var scope = sp.CreateScope();

        var service = scope.ServiceProvider.GetRequiredService<IBoltBulkPushService>();
        var started = await service.StartAsync(CancellationToken.None);

        Assert.True(started.Success);
        Assert.NotNull(started.Value);

        var read = await service.GetAsync(started.Value!.Id, CancellationToken.None);

        Assert.True(read.Success);
        Assert.Equal(started.Value.Id, read.Value!.Id);

        AssertMessage(await service.GetAsync(Guid.NewGuid(), CancellationToken.None), BoltBulkPushService.JobNotFoundMessageCode);
    }

    [Fact]
    public async Task BulkPushStartAsync_ShouldReportAlreadyRunningWhenLockIsHeldWithoutRunningJob()
    {
        var distributedLock = new InProcessDistributedLock(new BiAppOptions { Environment = BiAppEnvironments.Development, Domain = Guid.NewGuid().ToString("N") });

        await using var sp = BuildProvider(WriterOptions(), configure: services =>
        {
            services.AddSingleton<IDistributedLock>(distributedLock);
        });

        var held = await distributedLock.TryAcquireAsync(BoltBulkPushJobRunner.LockName);

        Assert.NotNull(held);

        using var scope = sp.CreateScope();

        var response = await scope.ServiceProvider.GetRequiredService<IBoltBulkPushService>().StartAsync(CancellationToken.None);

        AssertMessage(response, BoltBulkPushService.AlreadyRunningMessageCode);

        await held!.DisposeAsync();
    }

    internal static ServiceProvider BuildProvider(
        BoltOptions options,
        Guid? tenantId = null,
        bool withBoltContext = true,
        IBoltDbContextInitialiser? initialiser = null,
        Action<IServiceCollection>? configure = null)
    {
        var correlation = new TestCorrelationContextProvider
        {
            Context = CorrelationTestHelper.CreateBpmnLike(tenantId ?? Ids.Customer.System.Id, Ids.Application.BiDynamic.Id)
        };
        var mainName = Guid.NewGuid().ToString("N");
        var boltName = Guid.NewGuid().ToString("N");

        return BiUMServiceFactory.BuildInMemory(correlation, Guid.NewGuid().ToString("N"), services =>
        {
            var translation = new Mock<ITranslationService>();

            CrudTestHelper.WireTranslationMockToEchoCodes(translation);

            services.AddSingleton(translation.Object);
            services.AddLogging();
            services.AddSingleton(Options.Create(options));
            services.AddSingleton(BoltBulkPushJobRunnerTests.NewLifetime().Object);
            services.AddSingleton<BoltStatusStore>();
            services.AddSingleton<BoltBulkPushJobStore>();
            services.AddSingleton<BoltBulkPushJobRunner>();
            services.AddSingleton<BoltCompareJobRunner>();
            services.AddSingleton<BoltEqualizeRunner>();
            services.AddScoped<IBoltCompareService, BoltCompareService>();
            services.AddScoped<IBoltEqualizeService, BoltEqualizeService>();
            services.AddScoped<IBoltBulkPushService, BoltBulkPushService>();

            if (initialiser is not null)
            {
                services.AddScoped(_ => initialiser);
            }

            if (withBoltContext)
            {
                services.AddScoped<BoltEntitySaveChangesInterceptor>();
                services.AddScoped(sp => new BoltEntityServiceTests.EntityTestContext(sp, new DbContextOptionsBuilder<BoltEntityServiceTests.EntityTestContext>().UseInMemoryDatabase(mainName).Options, sp.GetRequiredService<EntitySaveChangesInterceptor>()));
                services.AddScoped(sp => new BoltEntityServiceTests.EntityTestBoltContext(sp, new DbContextOptionsBuilder<BoltEntityServiceTests.EntityTestBoltContext>().UseInMemoryDatabase(boltName).Options, sp.GetRequiredService<BoltEntitySaveChangesInterceptor>()));
                services.AddScoped<IDbContext>(sp => sp.GetRequiredService<BoltEntityServiceTests.EntityTestContext>());
                services.AddScoped<IBaseBoltDbContext>(sp => sp.GetRequiredService<BoltEntityServiceTests.EntityTestBoltContext>());
                services.AddScoped<IBoltBaseTablesService, BoltBaseTablesService>();
            }

            configure?.Invoke(services);
        }, registerRealTranslation: false);
    }

    internal static BoltOptions WriterOptions() => new()
    {
        Enable = true,
        Branch = BoltOptions.WriterBranch,
        Server = string.Empty,
        ConnectionString = string.Empty,
        Environment = BiAppEnvironments.Development
    };

    internal static BoltOptions ReaderOptions() => new()
    {
        Enable = true,
        Branch = "Production",
        Server = string.Empty,
        ConnectionString = string.Empty,
        Environment = BiAppEnvironments.Production
    };

    internal static void AssertMessage(ApiResponse response, string code)
    {
        Assert.False(response.Success);
        Assert.Contains(response.Messages, m => m.Code == code);
    }

    private static BoltCompareItemDto NewItem(string source, Guid rootId, string kind) => new()
    {
        Key = BoltCompareEngine.BuildKey(source, rootId),
        Source = source,
        RootId = rootId,
        Kind = kind
    };

    private sealed class GatedSource : IBoltPushSource
    {
        private readonly Task _gate;

        public GatedSource(Task gate)
        {
            _gate = gate;
        }

        public string Name => "Gated";

        public int Order => 0;

        public async Task<IReadOnlyList<Guid>> GetIdsAsync(CancellationToken cancellationToken)
        {
            await _gate;

            return [];
        }

        public Task<ApiResponse> PushAsync(Guid id, CancellationToken cancellationToken)
        {
            return Task.FromResult(new ApiResponse());
        }
    }
}