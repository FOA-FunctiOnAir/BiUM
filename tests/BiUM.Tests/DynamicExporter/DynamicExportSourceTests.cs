using BiUM.Contract.Models;
using BiUM.Core.Common.Configs;
using BiUM.Core.Common.Utils;
using BiUM.Core.Constants;
using BiUM.Core.HttpClients;
using BiUM.Infrastructure.Common.Models;
using BiUM.Specialized.Common.DynamicExporter;
using BiUM.Specialized.Database;
using BiUM.Specialized.Services;
using BiUM.Specialized.Services.DynamicExporter;
using BiUM.Tests.Helpers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Moq;
using System.Text;
using Xunit;

namespace BiUM.Tests.DynamicExporter;

public sealed class DynamicExportSourceTests
{
    private static readonly Guid Pending = Ids.Parameter.DynamicExportRequestStatus.Values.Pending;
    private static readonly Guid Ready = Ids.Parameter.DynamicExportRequestStatus.Values.Ready;
    private static readonly Guid Failed = Ids.Parameter.DynamicExportRequestStatus.Values.Failed;

    private const string Key = "dynamic-export-test-key";

    private readonly Mock<IHttpClientsService> _http = new();
    private readonly TestCorrelationContextProvider _correlation = new()
    {
        Context = new CorrelationContext
        {
            CorrelationId = Guid.NewGuid(),
            TenantId = Guid.NewGuid(),
            ApplicationId = Guid.NewGuid(),
            LanguageId = CorrelationContext.DefaultLanguageId,
            User = new UserContext { Id = Guid.NewGuid(), Identity = "1", IdentityOffice = "1", FullName = "U", Name = "U", Surname = "U" }
        }
    };

    [Fact]
    public void TryGetKey_ShouldReadOnlySourceUrls()
    {
        Assert.True(DynamicExportSources.TryGetKey("source:ai-query", out var key));
        Assert.Equal("ai-query", key);
        Assert.Equal("source:ai-report", DynamicExportSources.Url("ai-report"));
        Assert.False(DynamicExportSources.TryGetKey("/api/test/orders", out _));
        Assert.False(DynamicExportSources.TryGetKey("source:", out _));
        Assert.False(DynamicExportSources.TryGetKey(null, out _));
    }

    [Fact]
    public async Task QueueSourceExportAsync_ShouldCreatePendingRequestWithSourceUrlAndPayload()
    {
        await using var sp = Build();

        DynamicExportRequestDto queued;

        using (var scope = sp.CreateScope())
        {
            queued = await CreateService(scope.ServiceProvider).QueueSourceExportAsync(new QueueSourceExportCommand
            {
                SourceKey = "test",
                Name = " Müşteriler ",
                Format = "PDF",
                Payload = """{"plan":1}"""
            }, CancellationToken.None);
        }

        var stored = await LoadAsync(sp, queued.Id);

        Assert.Equal(Pending, stored.Status);
        Assert.Equal("source:test", stored.SourceUrl);
        Assert.Equal("pdf", stored.Format);
        Assert.Equal("Müşteriler", stored.Name);
        Assert.NotEqual("""{"plan":1}""", stored.SourceParameters);
        Assert.Equal("""{"plan":1}""", EncryptionHelper.Decrypt(stored.SourceParameters!, Key));
        Assert.Null(queued.SourceParameters);
        Assert.Equal(_correlation.Context.TenantId, stored.TenantId);
        Assert.Equal(_correlation.Context.ApplicationId, stored.ApplicationId);
        Assert.Equal(_correlation.Context.User!.Id, stored.CreatedBy);
        Assert.NotNull(stored.ExpiresAt);
    }

    [Fact]
    public async Task QueueSourceExportAsync_ShouldNeedAnEncryptionKey()
    {
        await using var sp = Build(string.Empty);

        using var scope = sp.CreateScope();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => CreateService(scope.ServiceProvider).QueueSourceExportAsync(new QueueSourceExportCommand
        {
            SourceKey = "test",
            Name = "x",
            Format = "xlsx",
            Payload = "{}"
        }, CancellationToken.None));

        Assert.Equal("export_encryption_key_required", error.Message);
    }

    [Fact]
    public async Task ProcessPendingExportsAsync_ShouldGiveNoPayloadWhenItCannotBeDecrypted()
    {
        await using var sp = Build();

        var request = NewRequest("source:test", "csv", null);

        request.SourceParameters = "not-encrypted";

        await SeedAsync(sp, request);

        using (var scope = sp.CreateScope())
        {
            await CreateService(scope.ServiceProvider).ProcessPendingExportsAsync(CancellationToken.None);
        }

        Assert.Equal(request.Id, TestSource.LastContext!.RequestId);
        Assert.Null(TestSource.LastContext.Payload);
    }

    [Fact]
    public async Task GetExportRequestsAsync_ShouldHideSourcePayloadsAndTranslateErrorCodes()
    {
        var translation = new Mock<ITranslationService>();

        translation.Setup(item => item.GetValueAsync("export_timeout", It.IsAny<CancellationToken>())).ReturnsAsync("Süre doldu");

        await using var sp = Build(Key, translation.Object);

        var source = NewRequest("source:test", "pdf", """{"plan":1}""");
        var http = NewRequest("/api/test/orders", "xlsx", null);

        source.Status = Failed;
        source.ErrorMessage = "export_timeout";
        source.CreatedBy = _correlation.Context.User!.Id;
        http.SourceParameters = """{"q":"a"}""";
        http.Status = Failed;
        http.ErrorMessage = "Remote server said: no";
        http.CreatedBy = _correlation.Context.User!.Id;

        await SeedAsync(sp, source);
        await SeedAsync(sp, http);

        using var scope = sp.CreateScope();

        var response = await CreateService(scope.ServiceProvider).GetExportRequestsAsync(new GetExportRequestsQuery(), CancellationToken.None);
        var sourceRow = Assert.Single(response.Value!, item => item.Id == source.Id);
        var httpRow = Assert.Single(response.Value!, item => item.Id == http.Id);

        Assert.Null(sourceRow.SourceParameters);
        Assert.Equal("Süre doldu", sourceRow.ErrorMessage);
        Assert.Equal("""{"q":"a"}""", httpRow.SourceParameters);
        Assert.Equal("Remote server said: no", httpRow.ErrorMessage);
    }

    [Fact]
    public async Task SaveExportRequestAsync_ShouldRejectSourceUrls()
    {
        await using var sp = Build();

        using var scope = sp.CreateScope();

        var response = await CreateService(scope.ServiceProvider).SaveExportRequestAsync(new SaveExportRequestCommand
        {
            Name = "x",
            SourceUrl = "source:test"
        }, CancellationToken.None);

        Assert.Null(response.Value);
        Assert.Empty(await scope.ServiceProvider.GetRequiredService<TestBiDbContext>().DomainDynamicExportRequests.ToListAsync());
    }

    [Fact]
    public async Task ProcessPendingExportsAsync_ShouldBuildSourceDocumentAndWriteRequestedFormat()
    {
        await using var sp = Build();

        var request = NewRequest("source:test", "csv", """{"rows":3}""");

        await SeedAsync(sp, request);

        using (var scope = sp.CreateScope())
        {
            await CreateService(scope.ServiceProvider).ProcessPendingExportsAsync(CancellationToken.None);
        }

        var stored = await LoadAsync(sp, request.Id);

        Assert.Equal(Ready, stored.Status);
        Assert.Equal("Rapor.csv", stored.FileName);
        Assert.Equal("text/csv", stored.MimeType);
        Assert.Equal(3, stored.RowCount);
        Assert.Equal(7, stored.SourceTotalCount);
        Assert.True(stored.Truncated);

        var text = Encoding.UTF8.GetString(await LoadFileAsync(sp, request.Id)).TrimStart('\uFEFF');

        Assert.StartsWith("Ad;Tutar\r\nKayıt 0;0\r\nKayıt 1;1,5\r\n", text, StringComparison.Ordinal);
        Assert.Equal(request.Id, TestSource.LastContext!.RequestId);
        Assert.Equal("""{"rows":3}""", TestSource.LastContext.Payload);
        Assert.Equal(_correlation.Context.User!.Id, TestSource.LastContext.UserId);
        Assert.Equal(new DynamicExporterOptions().MaxExportRows, TestSource.LastContext.MaxRows);
        Assert.Equal((true, (string?)null), TestSource.Completion);
    }

    [Fact]
    public async Task ProcessPendingExportsAsync_ShouldLimitRowsForDocumentFormats()
    {
        await using var sp = Build();

        var request = NewRequest("source:test", "docx", """{"rows":2}""");

        await SeedAsync(sp, request);

        using (var scope = sp.CreateScope())
        {
            await CreateService(scope.ServiceProvider, new DynamicExporterOptions { MaxDocumentRows = 25 }).ProcessPendingExportsAsync(CancellationToken.None);
        }

        var stored = await LoadAsync(sp, request.Id);

        Assert.Equal(Ready, stored.Status);
        Assert.Equal("Rapor.docx", stored.FileName);
        Assert.Equal(25, TestSource.LastContext!.MaxRows);
    }

    [Theory]
    [InlineData("source:missing", "xlsx", "export_source_not_found")]
    [InlineData("source:test", "odt", "export_format_not_supported")]
    [InlineData("source:test", "pdf", "export_format_not_supported")]
    public async Task ProcessPendingExportsAsync_ShouldFailUnknownSourcesAndFormats(string sourceUrl, string format, string message)
    {
        await using var sp = Build();

        var request = NewRequest(sourceUrl, format, null);

        await SeedAsync(sp, request);

        using (var scope = sp.CreateScope())
        {
            await CreateService(scope.ServiceProvider).ProcessPendingExportsAsync(CancellationToken.None);
        }

        var stored = await LoadAsync(sp, request.Id);

        Assert.Equal(Failed, stored.Status);
        Assert.Equal(message, stored.ErrorMessage);
    }

    [Fact]
    public async Task ProcessPendingExportsAsync_ShouldStoreSourceFailureCode()
    {
        await using var sp = Build();

        var request = NewRequest("source:test", "xlsx", """{"fail":"export_no_permission"}""");

        await SeedAsync(sp, request);

        using (var scope = sp.CreateScope())
        {
            await CreateService(scope.ServiceProvider).ProcessPendingExportsAsync(CancellationToken.None);
        }

        var stored = await LoadAsync(sp, request.Id);

        Assert.Equal(Failed, stored.Status);
        Assert.Equal("export_no_permission", stored.ErrorMessage);
        Assert.Equal((false, (string?)"export_no_permission"), TestSource.Completion);
    }

    [Fact]
    public async Task ProcessPendingExportsAsync_ShouldWriteHttpRowsAsCsvWhenRequested()
    {
        _http.Setup(x => x.GetContent(It.IsAny<string>(), It.IsAny<Dictionary<string, dynamic>?>(), It.IsAny<bool>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new BiUM.Contract.Models.Api.ApiResponse<string>("""{"success":true,"value":[{"name":"a;b","count":2}],"totalCount":1}"""));

        await using var sp = Build();

        var request = NewRequest("/api/test/orders", "csv", null);

        await SeedAsync(sp, request);

        using (var scope = sp.CreateScope())
        {
            await CreateService(scope.ServiceProvider).ProcessPendingExportsAsync(CancellationToken.None);
        }

        var stored = await LoadAsync(sp, request.Id);

        Assert.Equal(Ready, stored.Status);
        Assert.Equal("Rapor.csv", stored.FileName);
        Assert.Equal("name;count\r\n\"a;b\";2\r\n", Encoding.UTF8.GetString(await LoadFileAsync(sp, request.Id)).TrimStart('\uFEFF'));
    }

    private ServiceProvider Build(string key = Key, ITranslationService? translation = null)
    {
        return BiUMServiceFactory.BuildInMemory(_correlation, Guid.NewGuid().ToString("N"), services =>
        {
            services.AddSingleton(Options.Create(new BiAppOptions { Environment = "Test", Domain = "BiUM.Tests", Port = 0, EncryptionKey = key }));

            if (translation is not null)
            {
                services.AddSingleton(translation);
            }

            services.AddSingleton(_http.Object);
            services.AddDynamicExportSource<TestSource>();
        });
    }

    private static DynamicExporterService CreateService(IServiceProvider serviceProvider, DynamicExporterOptions? options = null)
    {
        var db = serviceProvider.GetRequiredService<TestBiDbContext>();

        return new DynamicExporterService(serviceProvider, db, new TransactionalUnitOfWorkRunner(db), Options.Create(options ?? new DynamicExporterOptions { FetchPageSize = 100 }));
    }

    private DomainDynamicExportRequest NewRequest(string sourceUrl, string format, string? payload) => new()
    {
        Id = Guid.NewGuid(),
        TenantId = _correlation.Context.TenantId!.Value,
        ApplicationId = _correlation.Context.ApplicationId,
        Name = "Rapor",
        Status = Pending,
        SourceUrl = sourceUrl,
        SourceParameters = payload is null ? null : EncryptionHelper.Encrypt(payload, Key),
        Format = format
    };

    private static async Task SeedAsync(IServiceProvider sp, DomainDynamicExportRequest request)
    {
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TestBiDbContext>();

        db.DomainDynamicExportRequests.Add(request);

        await new TransactionalUnitOfWorkRunner(db).RunAsync(() => db.SaveChangesAsync());
    }

    private static async Task<DomainDynamicExportRequest> LoadAsync(IServiceProvider sp, Guid id)
    {
        using var scope = sp.CreateScope();

        return await scope.ServiceProvider.GetRequiredService<TestBiDbContext>().DomainDynamicExportRequests.AsNoTracking().SingleAsync(r => r.Id == id);
    }

    private static async Task<byte[]> LoadFileAsync(IServiceProvider sp, Guid id)
    {
        using var scope = sp.CreateScope();

        var file = await scope.ServiceProvider.GetRequiredService<TestBiDbContext>().DomainDynamicExportFiles.AsNoTracking().SingleAsync(f => f.ExportRequestId == id);

        return file.Content!;
    }

    private sealed class TestSource : IDynamicExportSource
    {
        public static DynamicExportSourceContext? LastContext { get; private set; }

        public static (bool Succeeded, string? Error)? Completion { get; private set; }

        public string Key => "test";

        public Task CompletedAsync(DynamicExportSourceContext context, bool succeeded, string? error, CancellationToken cancellationToken)
        {
            Completion = (succeeded, error);

            return Task.CompletedTask;
        }

        public async Task<DynamicExportDocument> BuildAsync(DynamicExportSourceContext context, CancellationToken cancellationToken)
        {
            LastContext = context;

            await context.KeepAliveAsync(cancellationToken);

            if (context.Payload?.Contains("fail", StringComparison.Ordinal) == true)
            {
                throw new DynamicExportSourceException("export_no_permission");
            }

            var count = context.Payload?.Contains("\"rows\":2", StringComparison.Ordinal) == true ? 2 : 3;
            var table = new DynamicExportTable
            {
                Columns =
                [
                    new DynamicExportColumn { Label = "Ad" },
                    new DynamicExportColumn { Label = "Tutar", Kind = DynamicExportValueKind.Decimal }
                ],
                Rows = Enumerable.Range(0, count).Select(index => (IReadOnlyList<object?>)[$"Kayıt {index}", index * 1.5m]).ToList()
            };

            return new DynamicExportDocument
            {
                Title = context.Name,
                Blocks = [DynamicExportBlock.Data(table)],
                RowCount = count,
                SourceTotalCount = 7,
                Truncated = true
            };
        }
    }
}