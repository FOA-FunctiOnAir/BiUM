using BiUM.Bolt.Services;
using BiUM.Contract.Models.Api;
using BiUM.Core.Constants;
using BiUM.Infrastructure.Common.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;

namespace BiUM.Tests.Bolt;

public sealed class BoltBaseTablesServiceTests
{
    private static readonly Guid SystemTenant = Ids.Customer.System.Id;

    [Fact]
    public async Task GetIdsAsync_ShouldReturnTranslationsAndOnlySystemCrudsAndDynamicApis()
    {
        await using var sp = BoltSyncServicesTests.BuildProvider(BoltSyncServicesTests.WriterOptions());
        using var scope = sp.CreateScope();

        var main = scope.ServiceProvider.GetRequiredService<BoltEntityServiceTests.EntityTestContext>();
        var translations = new[] { NewTranslation(), NewTranslation() };
        var systemCrud = NewCrud(SystemTenant);
        var tenantCrud = NewCrud(Guid.NewGuid());
        var systemApi = NewDynamicApi(SystemTenant);
        var tenantApi = NewDynamicApi(Guid.NewGuid());

        main.DomainTranslations.AddRange(translations);
        main.DomainCruds.AddRange(systemCrud, tenantCrud);
        main.DomainDynamicApis.AddRange(systemApi, tenantApi);

        await main.SaveChangesAsync();

        var service = scope.ServiceProvider.GetRequiredService<IBoltBaseTablesService>();

        Assert.Equal(translations.Select(t => t.Id).Order(), await service.GetDomainTranslationIdsAsync(CancellationToken.None));
        Assert.Equal([systemCrud.Id], await service.GetDomainCrudIdsAsync(CancellationToken.None));
        Assert.Equal([systemApi.Id], await service.GetDomainDynamicApiIdsAsync(CancellationToken.None));
    }

    [Fact]
    public async Task UpdateBoltDomainTranslation_ShouldBeDeniedOutsideTheWriter()
    {
        await using var sp = BoltSyncServicesTests.BuildProvider(BoltSyncServicesTests.ReaderOptions());
        using var scope = sp.CreateScope();

        var service = scope.ServiceProvider.GetRequiredService<IBoltBaseTablesService>();

        BoltSyncServicesTests.AssertMessage(await service.UpdateBoltDomainTranslation(Guid.NewGuid(), CancellationToken.None), BoltPermissions.WriteNotAllowedMessageCode);
        BoltSyncServicesTests.AssertMessage(await service.UpdateBoltDomainCrud(Guid.NewGuid(), CancellationToken.None), BoltPermissions.WriteNotAllowedMessageCode);
        BoltSyncServicesTests.AssertMessage(await service.UpdateBoltDomainDynamicApi(Guid.NewGuid(), CancellationToken.None), BoltPermissions.WriteNotAllowedMessageCode);
    }

    [Fact]
    public async Task UpdateBoltDomainTranslation_ShouldDoNothingForUnknownRecord()
    {
        await using var sp = BoltSyncServicesTests.BuildProvider(BoltSyncServicesTests.WriterOptions());
        using var scope = sp.CreateScope();

        var response = await scope.ServiceProvider.GetRequiredService<IBoltBaseTablesService>().UpdateBoltDomainTranslation(Guid.NewGuid(), CancellationToken.None);

        Assert.True(response.Success);
        Assert.False(await scope.ServiceProvider.GetRequiredService<BoltEntityServiceTests.EntityTestBoltContext>().BoltTransactions.AnyAsync());
    }

    [Fact]
    public async Task UpdateBoltDomainTranslation_ShouldWriteTranslationAndDetailsAndDeleteStaleDetails()
    {
        await using var sp = BoltSyncServicesTests.BuildProvider(BoltSyncServicesTests.WriterOptions());

        var translation = NewTranslation();
        var detail = new DomainTranslationDetail { Id = Guid.NewGuid(), TranslationId = translation.Id, LanguageId = Guid.NewGuid(), Text = "Merhaba" };
        var stale = new DomainTranslationDetail { Id = Guid.NewGuid(), TranslationId = translation.Id, LanguageId = Guid.NewGuid(), Text = "Old" };

        using (var seed = sp.CreateScope())
        {
            var main = seed.ServiceProvider.GetRequiredService<BoltEntityServiceTests.EntityTestContext>();
            var bolt = seed.ServiceProvider.GetRequiredService<BoltEntityServiceTests.EntityTestBoltContext>();

            main.DomainTranslations.Add(translation);
            main.DomainTranslationDetails.Add(detail);
            bolt.DomainTranslationDetails.Add(stale);

            await main.SaveChangesAsync();
            await bolt.SaveChangesAsync();
        }

        using (var scope = sp.CreateScope())
        {
            var response = await scope.ServiceProvider.GetRequiredService<IBoltBaseTablesService>().UpdateBoltDomainTranslation(translation.Id, CancellationToken.None);

            Assert.True(response.Success);
        }

        using var verify = sp.CreateScope();

        var boltContext = verify.ServiceProvider.GetRequiredService<BoltEntityServiceTests.EntityTestBoltContext>();
        var boltDetails = await boltContext.DomainTranslationDetails.IgnoreQueryFilters().AsNoTracking().ToListAsync();

        Assert.Equal(translation.Code, (await boltContext.DomainTranslations.AsNoTracking().SingleAsync()).Code);
        Assert.False(boltDetails.Single(d => d.Id == detail.Id).Deleted);
        Assert.True(boltDetails.Single(d => d.Id == stale.Id).Deleted);
        Assert.Contains(nameof(BoltEntityServiceTests.EntityTestContext.DomainTranslations), await boltContext.BoltTransactions.Select(t => t.TableName).ToListAsync());
    }

    [Fact]
    public async Task UpdateBoltDomainCrud_ShouldRejectNonSystemRecords()
    {
        await using var sp = BoltSyncServicesTests.BuildProvider(BoltSyncServicesTests.WriterOptions());
        using var scope = sp.CreateScope();

        var crud = NewCrud(Guid.NewGuid());
        var main = scope.ServiceProvider.GetRequiredService<BoltEntityServiceTests.EntityTestContext>();

        main.DomainCruds.Add(crud);

        await main.SaveChangesAsync();

        var response = await scope.ServiceProvider.GetRequiredService<IBoltBaseTablesService>().UpdateBoltDomainCrud(crud.Id, CancellationToken.None);

        BoltSyncServicesTests.AssertMessage(response, BoltEntityService.SystemRecordRequiredMessageCode);
        Assert.False(await scope.ServiceProvider.GetRequiredService<BoltEntityServiceTests.EntityTestBoltContext>().DomainCruds.AnyAsync());
    }

    [Fact]
    public async Task UpdateBoltDomainCrud_ShouldWriteCrudWithColumnsAndDeleteColumnsMissingInDev()
    {
        await using var sp = BoltSyncServicesTests.BuildProvider(BoltSyncServicesTests.WriterOptions());

        var crud = NewCrud(SystemTenant);
        var column = NewColumn(crud.Id, "Name");
        var removed = NewColumn(crud.Id, "Removed");

        using (var seed = sp.CreateScope())
        {
            var main = seed.ServiceProvider.GetRequiredService<BoltEntityServiceTests.EntityTestContext>();
            var bolt = seed.ServiceProvider.GetRequiredService<BoltEntityServiceTests.EntityTestBoltContext>();

            main.DomainCruds.Add(crud);
            main.DomainCrudColumns.Add(column);
            bolt.DomainCrudColumns.Add(removed);

            await main.SaveChangesAsync();
            await bolt.SaveChangesAsync();
        }

        using (var scope = sp.CreateScope())
        {
            var response = await scope.ServiceProvider.GetRequiredService<IBoltBaseTablesService>().UpdateBoltDomainCrud(crud.Id, CancellationToken.None);

            Assert.True(response.Success);
        }

        using var verify = sp.CreateScope();

        var boltContext = verify.ServiceProvider.GetRequiredService<BoltEntityServiceTests.EntityTestBoltContext>();
        var columns = await boltContext.DomainCrudColumns.IgnoreQueryFilters().AsNoTracking().ToListAsync();

        Assert.Equal(crud.Code, (await boltContext.DomainCruds.AsNoTracking().SingleAsync()).Code);
        Assert.False(columns.Single(c => c.Id == column.Id).Deleted);
        Assert.True(columns.Single(c => c.Id == removed.Id).Deleted);
    }

    [Fact]
    public async Task UpdateBoltDomainDynamicApi_ShouldRejectNonSystemRecords()
    {
        await using var sp = BoltSyncServicesTests.BuildProvider(BoltSyncServicesTests.WriterOptions());
        using var scope = sp.CreateScope();

        var api = NewDynamicApi(Guid.NewGuid());
        var main = scope.ServiceProvider.GetRequiredService<BoltEntityServiceTests.EntityTestContext>();

        main.DomainDynamicApis.Add(api);

        await main.SaveChangesAsync();

        var response = await scope.ServiceProvider.GetRequiredService<IBoltBaseTablesService>().UpdateBoltDomainDynamicApi(api.Id, CancellationToken.None);

        BoltSyncServicesTests.AssertMessage(response, BoltEntityService.SystemRecordRequiredMessageCode);
    }

    [Fact]
    public async Task UpdateBoltDomainDynamicApi_ShouldWriteApiWithChildrenAndDeleteStaleRows()
    {
        await using var sp = BoltSyncServicesTests.BuildProvider(BoltSyncServicesTests.WriterOptions());

        var api = NewDynamicApi(SystemTenant);
        var parameter = new DomainDynamicApiParameter { Id = Guid.NewGuid(), DynamicApiId = api.Id, Property = "Input" };
        var staleParameter = new DomainDynamicApiParameter { Id = Guid.NewGuid(), DynamicApiId = api.Id, Property = "Old" };
        var table = new DomainDynamicApiTable { Id = Guid.NewGuid(), DynamicApiId = api.Id, Schema = "dbo", TableName = "ORDERS" };
        var staleTable = new DomainDynamicApiTable { Id = Guid.NewGuid(), DynamicApiId = api.Id, Schema = "dbo", TableName = "OLD" };

        using (var seed = sp.CreateScope())
        {
            var main = seed.ServiceProvider.GetRequiredService<BoltEntityServiceTests.EntityTestContext>();
            var bolt = seed.ServiceProvider.GetRequiredService<BoltEntityServiceTests.EntityTestBoltContext>();

            main.DomainDynamicApis.Add(api);
            main.DomainDynamicApiParameters.Add(parameter);
            main.DomainDynamicApiTables.Add(table);
            bolt.DomainDynamicApiParameters.Add(staleParameter);
            bolt.DomainDynamicApiTables.Add(staleTable);

            await main.SaveChangesAsync();
            await bolt.SaveChangesAsync();
        }

        using (var scope = sp.CreateScope())
        {
            var response = await scope.ServiceProvider.GetRequiredService<IBoltBaseTablesService>().UpdateBoltDomainDynamicApi(api.Id, CancellationToken.None);

            Assert.True(response.Success);
        }

        using var verify = sp.CreateScope();

        var boltContext = verify.ServiceProvider.GetRequiredService<BoltEntityServiceTests.EntityTestBoltContext>();
        var parameters = await boltContext.DomainDynamicApiParameters.IgnoreQueryFilters().AsNoTracking().ToListAsync();
        var tables = await boltContext.DomainDynamicApiTables.IgnoreQueryFilters().AsNoTracking().ToListAsync();

        Assert.Equal(api.Code, (await boltContext.DomainDynamicApis.AsNoTracking().SingleAsync()).Code);
        Assert.False(parameters.Single(p => p.Id == parameter.Id).Deleted);
        Assert.True(parameters.Single(p => p.Id == staleParameter.Id).Deleted);
        Assert.False(tables.Single(t => t.Id == table.Id).Deleted);
        Assert.True(tables.Single(t => t.Id == staleTable.Id).Deleted);
    }

    [Fact]
    public async Task PushSources_ShouldDelegateToServiceWithFixedNamesAndOrder()
    {
        var service = new Mock<IBoltBaseTablesService>();
        var id = Guid.NewGuid();
        var ok = new ApiResponse();
        IReadOnlyList<Guid> ids = [id];

        service.Setup(x => x.GetDomainTranslationIdsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(ids);
        service.Setup(x => x.GetDomainCrudIdsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(ids);
        service.Setup(x => x.GetDomainDynamicApiIdsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(ids);
        service.Setup(x => x.UpdateBoltDomainTranslation(id, It.IsAny<CancellationToken>())).ReturnsAsync(ok);
        service.Setup(x => x.UpdateBoltDomainCrud(id, It.IsAny<CancellationToken>())).ReturnsAsync(ok);
        service.Setup(x => x.UpdateBoltDomainDynamicApi(id, It.IsAny<CancellationToken>())).ReturnsAsync(ok);

        IBoltPushSource[] sources =
        [
            new DomainTranslationBoltPushSource(service.Object),
            new DomainCrudBoltPushSource(service.Object),
            new DomainDynamicApiBoltPushSource(service.Object)
        ];

        Assert.Equal(["DomainTranslations", "DomainCruds", "DomainDynamicApis"], sources.Select(s => s.Name));
        Assert.Equal([1000, 1001, 1002], sources.Select(s => s.Order));

        foreach (var source in sources)
        {
            Assert.Same(ids, await source.GetIdsAsync(CancellationToken.None));
            Assert.Same(ok, await source.PushAsync(id, CancellationToken.None));
        }

        service.Verify(x => x.UpdateBoltDomainTranslation(id, It.IsAny<CancellationToken>()), Times.Once);
        service.Verify(x => x.UpdateBoltDomainCrud(id, It.IsAny<CancellationToken>()), Times.Once);
        service.Verify(x => x.UpdateBoltDomainDynamicApi(id, It.IsAny<CancellationToken>()), Times.Once);
    }

    private static DomainTranslation NewTranslation() => new()
    {
        Id = Guid.NewGuid(),
        ApplicationId = Ids.Application.BiDynamic.Id,
        Code = $"code_{Guid.NewGuid():N}"
    };

    private static DomainCrud NewCrud(Guid tenantId) => new()
    {
        Id = Guid.NewGuid(),
        TenantId = tenantId,
        ApplicationId = Ids.Application.BiDynamic.Id,
        Name = "Crud",
        Code = $"CRUD_{Guid.NewGuid():N}",
        TableName = "CRUD_TABLE"
    };

    private static DomainCrudColumn NewColumn(Guid crudId, string name) => new()
    {
        Id = Guid.NewGuid(),
        CrudId = crudId,
        PropertyName = name,
        ColumnName = name.ToUpperInvariant()
    };

    private static DomainDynamicApi NewDynamicApi(Guid tenantId) => new()
    {
        Id = Guid.NewGuid(),
        TenantId = tenantId,
        ApplicationId = Ids.Application.BiDynamic.Id,
        Code = $"API_{Guid.NewGuid():N}",
        Name = "Api",
        SourceCode = "return null;"
    };
}