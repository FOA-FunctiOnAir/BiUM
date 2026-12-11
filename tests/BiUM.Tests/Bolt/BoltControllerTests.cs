using BiUM.Bolt.Controllers;
using BiUM.Bolt.Services;
using BiUM.Contract.Models.Api;
using BiUM.Core.Observability;
using BiUM.Specialized.Common.API;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using System.Reflection;
using Xunit;

namespace BiUM.Tests.Bolt;

public sealed class BoltControllerTests
{
    private readonly Mock<IBoltBulkPushService> _bulkPush = new(MockBehavior.Strict);
    private readonly Mock<IBoltCompareService> _compare = new(MockBehavior.Strict);
    private readonly Mock<IBoltEqualizeService> _equalize = new(MockBehavior.Strict);
    private readonly Mock<IBoltBaseTablesService> _baseTables = new(MockBehavior.Strict);

    [Fact]
    public void Controller_ShouldUseBaseRouteAndSkipServiceCallMetrics()
    {
        var type = typeof(BoltController);

        Assert.NotNull(type.GetCustomAttribute<ApiControllerAttribute>());
        Assert.NotNull(type.GetCustomAttribute<BiUMBaseRouteAttribute>());
        Assert.False(type.GetCustomAttribute<ServiceCallMetricAttribute>()!.Enabled);
    }

    [Theory]
    [InlineData(nameof(BoltController.UpdateBoltAll), typeof(HttpPostAttribute))]
    [InlineData(nameof(BoltController.GetBoltAllJob), typeof(HttpGetAttribute))]
    [InlineData(nameof(BoltController.StartBoltCompare), typeof(HttpPostAttribute))]
    [InlineData(nameof(BoltController.PushBoltCompareItem), typeof(HttpPostAttribute))]
    [InlineData(nameof(BoltController.DeleteBoltCompareItem), typeof(HttpPostAttribute))]
    [InlineData(nameof(BoltController.Equalize), typeof(HttpPostAttribute))]
    [InlineData(nameof(BoltController.GetEqualizeStatus), typeof(HttpGetAttribute))]
    [InlineData(nameof(BoltController.UpdateBoltDomainTranslation), typeof(HttpPostAttribute))]
    [InlineData(nameof(BoltController.UpdateBoltDomainCrud), typeof(HttpPostAttribute))]
    [InlineData(nameof(BoltController.UpdateBoltDomainDynamicApi), typeof(HttpPostAttribute))]
    public void Actions_ShouldUseExpectedHttpVerb(string action, Type verb)
    {
        var method = typeof(BoltController).GetMethod(action)!;

        Assert.NotNull(method.GetCustomAttribute(verb));
    }

    [Fact]
    public async Task UpdateBoltAllAndGetBoltAllJob_ShouldDelegateToBulkPushService()
    {
        var jobId = Guid.NewGuid();
        var started = new ApiResponse<BoltBulkPushJobDto>();
        var read = new ApiResponse<BoltBulkPushJobDto>();

        _bulkPush.Setup(x => x.StartAsync(It.IsAny<CancellationToken>())).ReturnsAsync(started);
        _bulkPush.Setup(x => x.GetAsync(jobId, It.IsAny<CancellationToken>())).ReturnsAsync(read);

        var controller = CreateController();

        Assert.Same(started, await controller.UpdateBoltAll(CancellationToken.None));
        Assert.Same(read, await controller.GetBoltAllJob(jobId, CancellationToken.None));
    }

    [Fact]
    public async Task CompareActions_ShouldDelegateToCompareService()
    {
        var started = new ApiResponse<BoltCompareJobDto>();
        var pushed = new ApiResponse();
        var deleted = new ApiResponse();

        _compare.Setup(x => x.StartAsync(It.IsAny<CancellationToken>())).ReturnsAsync(started);
        _compare.Setup(x => x.PushItemAsync("push-key", It.IsAny<CancellationToken>())).ReturnsAsync(pushed);
        _compare.Setup(x => x.DeleteItemAsync("delete-key", It.IsAny<CancellationToken>())).ReturnsAsync(deleted);

        var controller = CreateController();

        Assert.Same(started, await controller.StartBoltCompare(CancellationToken.None));
        Assert.Same(pushed, await controller.PushBoltCompareItem(new BoltCompareItemRequest { Key = "push-key" }, CancellationToken.None));
        Assert.Same(deleted, await controller.DeleteBoltCompareItem(new BoltCompareItemRequest { Key = "delete-key" }, CancellationToken.None));
    }

    [Fact]
    public async Task EqualizeActions_ShouldDelegateToEqualizeService()
    {
        var started = new ApiResponse<BoltEqualizeRunDto>();
        var status = new ApiResponse<BoltEqualizeStatusDto>();

        _equalize.Setup(x => x.StartAsync(It.IsAny<CancellationToken>())).ReturnsAsync(started);
        _equalize.Setup(x => x.GetStatusAsync(It.IsAny<CancellationToken>())).ReturnsAsync(status);

        var controller = CreateController();

        Assert.Same(started, await controller.Equalize(CancellationToken.None));
        Assert.Same(status, await controller.GetEqualizeStatus(CancellationToken.None));
    }

    [Fact]
    public async Task BaseTableActions_ShouldDelegateToBaseTablesService()
    {
        var id = Guid.NewGuid();
        var translation = new ApiResponse();
        var crud = new ApiResponse();
        var dynamicApi = new ApiResponse();

        _baseTables.Setup(x => x.UpdateBoltDomainTranslation(id, It.IsAny<CancellationToken>())).ReturnsAsync(translation);
        _baseTables.Setup(x => x.UpdateBoltDomainCrud(id, It.IsAny<CancellationToken>())).ReturnsAsync(crud);
        _baseTables.Setup(x => x.UpdateBoltDomainDynamicApi(id, It.IsAny<CancellationToken>())).ReturnsAsync(dynamicApi);

        var controller = CreateController();
        var request = new BoltIdRequest { Id = id };

        Assert.Same(translation, await controller.UpdateBoltDomainTranslation(request, CancellationToken.None));
        Assert.Same(crud, await controller.UpdateBoltDomainCrud(request, CancellationToken.None));
        Assert.Same(dynamicApi, await controller.UpdateBoltDomainDynamicApi(request, CancellationToken.None));
    }

    [Fact]
    public async Task Controller_ShouldResolveOptionalServicesOnlyWhenUsed()
    {
        var started = new ApiResponse<BoltBulkPushJobDto>();

        _bulkPush.Setup(x => x.StartAsync(It.IsAny<CancellationToken>())).ReturnsAsync(started);

        var controller = new BoltController(_bulkPush.Object, new ServiceCollection().BuildServiceProvider());

        Assert.Same(started, await controller.UpdateBoltAll(CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(() => controller.StartBoltCompare(CancellationToken.None));
    }

    private BoltController CreateController()
    {
        var services = new ServiceCollection();

        services.AddSingleton(_compare.Object);
        services.AddSingleton(_equalize.Object);
        services.AddSingleton(_baseTables.Object);

        return new BoltController(_bulkPush.Object, services.BuildServiceProvider());
    }
}