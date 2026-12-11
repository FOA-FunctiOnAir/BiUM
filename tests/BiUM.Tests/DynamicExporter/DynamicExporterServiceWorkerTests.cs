using BiUM.Contract.Enums;
using BiUM.Contract.Models.Api;
using BiUM.Core.Common.Configs;
using BiUM.Core.Constants;
using BiUM.Core.HttpClients;
using BiUM.Infrastructure.Common.Models;
using BiUM.Specialized.Database;
using BiUM.Specialized.Services.DynamicExporter;
using BiUM.Tests.Helpers;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace BiUM.Tests.DynamicExporter;

public sealed class DynamicExporterServiceWorkerTests : IDisposable
{
    private static readonly Guid Pending = Ids.Parameter.DynamicExportRequestStatus.Values.Pending;
    private static readonly Guid Processing = Ids.Parameter.DynamicExportRequestStatus.Values.Processing;
    private static readonly Guid Ready = Ids.Parameter.DynamicExportRequestStatus.Values.Ready;
    private static readonly Guid Failed = Ids.Parameter.DynamicExportRequestStatus.Values.Failed;
    private static readonly Guid Expired = Ids.Parameter.DynamicExportRequestStatus.Values.Expired;

    private readonly string _sqlitePath = Path.Combine(Path.GetTempPath(), $"bium-export-{Guid.NewGuid():N}.db");
    private readonly Mock<IHttpClientsService> _http = new();
    private readonly List<(string Url, Dictionary<string, object?> Parameters, bool External, string? Q, int? PageStart, int? PageSize)> _calls = [];
    private readonly TestCorrelationContextProvider _correlation = new()
    {
        Context = CorrelationTestHelper.CreateBpmnLike(Guid.NewGuid(), Guid.NewGuid())
    };

    public void Dispose()
    {
        try
        {
            File.Delete(_sqlitePath);
        }
        catch (IOException)
        {
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TryClaimAsync_ShouldClaimOnlyPendingRequestsOnce(bool sqlite)
    {
        await using var sp = await BuildAsync(sqlite);

        var pending = NewRequest(Pending, attemptCount: 1);
        var ready = NewRequest(Ready);

        await SeedAsync(sp, pending, ready);

        using (var scope = sp.CreateScope())
        {
            var service = CreateService(scope.ServiceProvider);
            var before = DateTime.UtcNow.AddSeconds(-1);

            var claimed = await service.TryClaimAsync(pending.Id, CancellationToken.None);

            Assert.NotNull(claimed);
            Assert.Equal(Processing, claimed!.Status);
            Assert.Equal(DynamicExporterService.InstanceName, claimed.ClaimedBy);
            Assert.Equal(2, claimed.AttemptCount);
            Assert.True(claimed.ClaimedAt >= before);
        }

        using (var scope = sp.CreateScope())
        {
            var service = CreateService(scope.ServiceProvider);

            Assert.Null(await service.TryClaimAsync(pending.Id, CancellationToken.None));
            Assert.Null(await service.TryClaimAsync(ready.Id, CancellationToken.None));
            Assert.Null(await service.TryClaimAsync(Guid.NewGuid(), CancellationToken.None));
        }

        var stored = await LoadAsync(sp, pending.Id);

        Assert.Equal(Processing, stored.Status);
        Assert.Equal(2, stored.AttemptCount);
        Assert.Equal(Ready, (await LoadAsync(sp, ready.Id)).Status);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RequeueStaleExportsAsync_ShouldRequeueOrFailStaleClaimsAndKeepFreshOnes(bool sqlite)
    {
        await using var sp = await BuildAsync(sqlite);

        var staleRetry = NewRequest(Processing, claimedAt: DateTime.UtcNow.AddMinutes(-30), claimedBy: "pod-a", attemptCount: 1);
        var staleExhausted = NewRequest(Processing, claimedAt: DateTime.UtcNow.AddMinutes(-30), claimedBy: "pod-a", attemptCount: 3);
        var unclaimedRetry = NewRequest(Processing, claimedAt: null, claimedBy: null, attemptCount: 0);
        var unclaimedExhausted = NewRequest(Processing, claimedAt: null, claimedBy: "pod-b", attemptCount: 5);
        var fresh = NewRequest(Processing, claimedAt: DateTime.UtcNow.AddMinutes(-1), claimedBy: "pod-c", attemptCount: 3);
        var pending = NewRequest(Pending);

        await SeedAsync(sp, staleRetry, staleExhausted, unclaimedRetry, unclaimedExhausted, fresh, pending);

        using (var scope = sp.CreateScope())
        {
            await CreateService(scope.ServiceProvider).RequeueStaleExportsAsync(CancellationToken.None);
        }

        var retried = await LoadAsync(sp, staleRetry.Id);

        Assert.Equal(Pending, retried.Status);
        Assert.Null(retried.ClaimedAt);
        Assert.Null(retried.ClaimedBy);
        Assert.Equal(1, retried.AttemptCount);
        Assert.Null(retried.ErrorMessage);

        var exhausted = await LoadAsync(sp, staleExhausted.Id);

        Assert.Equal(Failed, exhausted.Status);
        Assert.Equal(DynamicExporterService.ExportTimeoutMessage, exhausted.ErrorMessage);
        Assert.Equal("export_timeout", exhausted.ErrorMessage);

        Assert.Equal(Pending, (await LoadAsync(sp, unclaimedRetry.Id)).Status);
        Assert.Equal(Failed, (await LoadAsync(sp, unclaimedExhausted.Id)).Status);

        var stillFresh = await LoadAsync(sp, fresh.Id);

        Assert.Equal(Processing, stillFresh.Status);
        Assert.Equal("pod-c", stillFresh.ClaimedBy);
        Assert.NotNull(stillFresh.ClaimedAt);
        Assert.Equal(Pending, (await LoadAsync(sp, pending.Id)).Status);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ProcessPendingExportsAsync_ShouldFetchRowsAndStoreReadyFile(bool sqlite)
    {
        SetupContent("""{"success":true,"value":[{"a":1},{"a":2,"b":"x"}],"totalCount":2}""");

        await using var sp = await BuildAsync(sqlite);

        var request = NewRequest(Pending, name: "Orders/2026", sourceParameters: """{"status":"open","pageSize":50,"q":"abc","empty":"","microserviceId":"x"}""");

        await SeedAsync(sp, request);

        using (var scope = sp.CreateScope())
        {
            await CreateService(scope.ServiceProvider).ProcessPendingExportsAsync(CancellationToken.None);
        }

        var stored = await LoadAsync(sp, request.Id);

        Assert.Equal(Ready, stored.Status);
        Assert.Equal("Orders_2026.xlsx", stored.FileName);
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", stored.MimeType);
        Assert.Equal(2, stored.RowCount);
        Assert.Equal(2, stored.SourceTotalCount);
        Assert.False(stored.Truncated);
        Assert.Null(stored.ErrorMessage);
        Assert.Equal(1, stored.AttemptCount);

        using (var scope = sp.CreateScope())
        {
            var file = await scope.ServiceProvider.GetRequiredService<TestBiDbContext>().DomainDynamicExportFiles.AsNoTracking().SingleAsync(f => f.ExportRequestId == request.Id);

            Assert.NotNull(file.Content);
            Assert.Equal(2, ReadDataRowCount(file.Content!));
        }

        var call = Assert.Single(_calls);

        Assert.Equal("/api/test/orders", call.Url);
        Assert.Equal(["status"], call.Parameters.Keys);
        Assert.Equal("open", call.Parameters["status"]);
        Assert.False(call.External);
        Assert.Equal("abc", call.Q);
        Assert.Equal(0, call.PageStart);
        Assert.Equal(100, call.PageSize);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ProcessPendingExportsAsync_ShouldMarkRequestFailedWhenSourceFails(bool sqlite)
    {
        var failed = new ApiResponse<string>();

        failed.AddMessage(new ResponseMessage { Code = "source_down", Message = "source down", Severity = MessageSeverity.Error });

        _http.Setup(x => x.GetContent(It.IsAny<string>(), It.IsAny<Dictionary<string, dynamic>?>(), It.IsAny<bool>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(failed);

        await using var sp = await BuildAsync(sqlite);

        var request = NewRequest(Pending);

        await SeedAsync(sp, request);

        using (var scope = sp.CreateScope())
        {
            await CreateService(scope.ServiceProvider).ProcessPendingExportsAsync(CancellationToken.None);
        }

        var stored = await LoadAsync(sp, request.Id);

        Assert.Equal(Failed, stored.Status);
        Assert.Equal("source down", stored.ErrorMessage);
    }

    [Fact]
    public async Task ProcessPendingExportsAsync_ShouldPageWithoutTotalCountUntilShortPage()
    {
        _http.SetupSequence(x => x.GetContent(It.IsAny<string>(), It.IsAny<Dictionary<string, dynamic>?>(), It.IsAny<bool>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ApiResponse<string>("""{"value":[{"a":1},{"a":2}]}"""))
            .ReturnsAsync(new ApiResponse<string>("""{"value":[{"a":3}]}"""));

        await using var sp = await BuildAsync(sqlite: true);

        var request = NewRequest(Pending);

        await SeedAsync(sp, request);

        using (var scope = sp.CreateScope())
        {
            await CreateService(scope.ServiceProvider, new DynamicExporterOptions { FetchPageSize = 2 }).ProcessPendingExportsAsync(CancellationToken.None);
        }

        var stored = await LoadAsync(sp, request.Id);

        Assert.Equal(Ready, stored.Status);
        Assert.Equal(3, stored.RowCount);
        Assert.Null(stored.SourceTotalCount);
        _http.Verify(x => x.GetContent(It.IsAny<string>(), It.IsAny<Dictionary<string, dynamic>?>(), false, null, 0, 2, It.IsAny<CancellationToken>()), Times.Once);
        _http.Verify(x => x.GetContent(It.IsAny<string>(), It.IsAny<Dictionary<string, dynamic>?>(), false, null, 2, 2, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ProcessPendingExportsAsync_ShouldTruncateAtMaxExportRows()
    {
        SetupContent("""{"value":[{"a":1},{"a":2},{"a":3}],"totalCount":3}""");

        await using var sp = await BuildAsync(sqlite: true);

        var request = NewRequest(Pending);

        await SeedAsync(sp, request);

        using (var scope = sp.CreateScope())
        {
            await CreateService(scope.ServiceProvider, new DynamicExporterOptions { MaxExportRows = 2 }).ProcessPendingExportsAsync(CancellationToken.None);
        }

        var stored = await LoadAsync(sp, request.Id);

        Assert.Equal(Ready, stored.Status);
        Assert.Equal(2, stored.RowCount);
        Assert.Equal(3, stored.SourceTotalCount);
        Assert.True(stored.Truncated);
    }

    [Fact]
    public async Task ProcessPendingExportsAsync_ShouldNotProcessRequestsThatAreNotPending()
    {
        SetupContent("""{"value":[{"a":1}],"totalCount":1}""");

        await using var sp = await BuildAsync(sqlite: true);

        var processing = NewRequest(Processing, claimedAt: DateTime.UtcNow, claimedBy: "other-pod", attemptCount: 1);

        await SeedAsync(sp, processing);

        using (var scope = sp.CreateScope())
        {
            await CreateService(scope.ServiceProvider).ProcessPendingExportsAsync(CancellationToken.None);
        }

        Assert.Equal(Processing, (await LoadAsync(sp, processing.Id)).Status);
        _http.Verify(x => x.GetContent(It.IsAny<string>(), It.IsAny<Dictionary<string, dynamic>?>(), It.IsAny<bool>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExpireOldExportsAsync_ShouldExpireRequestsAndRemoveFiles(bool sqlite)
    {
        await using var sp = await BuildAsync(sqlite);

        var expired = NewRequest(Ready, expiresAt: DateTime.UtcNow.AddDays(-1));
        var valid = NewRequest(Ready, expiresAt: DateTime.UtcNow.AddDays(1));

        expired.ErrorMessage = "stale";

        await SeedAsync(sp, expired, valid);

        using (var scope = sp.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TestBiDbContext>();

            db.DomainDynamicExportFiles.Add(new DomainDynamicExportFile { Id = Guid.NewGuid(), ExportRequestId = expired.Id, Content = [1] });
            db.DomainDynamicExportFiles.Add(new DomainDynamicExportFile { Id = Guid.NewGuid(), ExportRequestId = valid.Id, Content = [2] });

            await CommitAsync(db);
        }

        using (var scope = sp.CreateScope())
        {
            await CreateService(scope.ServiceProvider).ExpireOldExportsAsync(CancellationToken.None);
        }

        var stored = await LoadAsync(sp, expired.Id);

        Assert.Equal(Expired, stored.Status);
        Assert.Null(stored.ErrorMessage);
        Assert.Equal(Ready, (await LoadAsync(sp, valid.Id)).Status);

        using var verify = sp.CreateScope();

        var files = await verify.ServiceProvider.GetRequiredService<TestBiDbContext>().DomainDynamicExportFiles.AsNoTracking().ToListAsync();

        Assert.Single(files);
        Assert.Equal(valid.Id, files[0].ExportRequestId);
    }

    private void SetupContent(string json)
    {
        _http.Setup(x => x.GetContent(It.IsAny<string>(), It.IsAny<Dictionary<string, dynamic>?>(), It.IsAny<bool>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>()))
            .Callback<string, Dictionary<string, dynamic>?, bool, string?, int?, int?, CancellationToken>((url, parameters, external, q, pageStart, pageSize, _) =>
                _calls.Add((url, (parameters ?? []).ToDictionary(p => p.Key, p => (object?)p.Value), external, q, pageStart, pageSize)))
            .ReturnsAsync(new ApiResponse<string>(json));
    }

    private async Task<ServiceProvider> BuildAsync(bool sqlite)
    {
        void Configure(IServiceCollection services)
        {
            services.AddSingleton(_http.Object);
        }

        var sp = sqlite
            ? BiUMServiceFactory.BuildSqlite(_correlation, _sqlitePath, Configure)
            : BiUMServiceFactory.BuildInMemory(_correlation, Guid.NewGuid().ToString("N"), Configure);

        if (sqlite)
        {
            using var scope = sp.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<TestBiDbContext>();

            await db.Database.EnsureDeletedAsync();
            await db.Database.EnsureCreatedAsync();
        }

        return sp;
    }

    private static DynamicExporterService CreateService(IServiceProvider serviceProvider, DynamicExporterOptions? options = null)
    {
        var db = serviceProvider.GetRequiredService<TestBiDbContext>();

        return new DynamicExporterService(
            serviceProvider,
            db,
            new TransactionalUnitOfWorkRunner(db),
            Options.Create(options ?? new DynamicExporterOptions { FetchPageSize = 100 }));
    }

    private static async Task SeedAsync(IServiceProvider sp, params DomainDynamicExportRequest[] requests)
    {
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TestBiDbContext>();

        db.DomainDynamicExportRequests.AddRange(requests);

        await CommitAsync(db);
    }

    private static Task CommitAsync(TestBiDbContext db)
    {
        return new TransactionalUnitOfWorkRunner(db).RunAsync(() => db.SaveChangesAsync());
    }

    private static async Task<DomainDynamicExportRequest> LoadAsync(IServiceProvider sp, Guid id)
    {
        using var scope = sp.CreateScope();

        return await scope.ServiceProvider.GetRequiredService<TestBiDbContext>().DomainDynamicExportRequests.AsNoTracking().SingleAsync(r => r.Id == id);
    }

    private DomainDynamicExportRequest NewRequest(
        Guid status,
        DateTime? claimedAt = null,
        string? claimedBy = null,
        int attemptCount = 0,
        string name = "Export",
        string? sourceParameters = null,
        DateTime? expiresAt = null) => new()
        {
            Id = Guid.NewGuid(),
            TenantId = _correlation.Context.TenantId!.Value,
            ApplicationId = _correlation.Context.ApplicationId,
            Name = name,
            Status = status,
            SourceUrl = "/api/test/orders",
            SourceParameters = sourceParameters,
            Format = "xlsx",
            ClaimedAt = claimedAt,
            ClaimedBy = claimedBy,
            AttemptCount = attemptCount,
            ExpiresAt = expiresAt
        };

    private static int ReadDataRowCount(byte[] content)
    {
        using var stream = new MemoryStream(content);
        using var document = SpreadsheetDocument.Open(stream, false);

        var rows = document.WorkbookPart!.WorksheetParts.Single().Worksheet.Descendants<Row>().Count();

        return rows - 1;
    }
}