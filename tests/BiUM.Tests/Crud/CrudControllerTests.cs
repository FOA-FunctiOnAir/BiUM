using BiUM.Contract.Models.Api;
using BiUM.Specialized.Common.API;
using BiUM.Specialized.Common.Crud;
using BiUM.Specialized.Services.Crud;
using Moq;
using System.Text.Json;
using Xunit;

namespace BiUM.Tests.Crud;

public sealed class CrudControllerTests
{
    private readonly Mock<ICrudService> _crud = new(MockBehavior.Strict);

    [Fact]
    public async Task SaveAsync_ShouldPassBodyAsCaseInsensitiveDictionary()
    {
        Dictionary<string, object?>? captured = null;
        var expected = new ApiResponse();

        _crud.Setup(x => x.SaveAsync("ORDER", It.IsAny<Dictionary<string, object?>>(), It.IsAny<CancellationToken>()))
            .Callback<string, Dictionary<string, object?>, CancellationToken>((_, data, _) => captured = data)
            .ReturnsAsync(expected);

        var response = await CreateController().SaveAsync("ORDER", Json("""{"Name":"A","Count":2,"Lines":[1],"Child":{"X":true}}"""), CancellationToken.None);

        Assert.Same(expected, response);
        Assert.Equal("A", captured!["name"]);
        Assert.Equal(2L, captured["COUNT"]);
        Assert.IsType<List<object?>>(captured["Lines"]);
        Assert.Equal(true, ((Dictionary<string, object?>)captured["Child"]!)["x"]);
    }

    [Fact]
    public async Task SaveAsync_ShouldRejectNonObjectBody()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => CreateController().SaveAsync("ORDER", Json("[1,2]"), CancellationToken.None));
    }

    [Theory]
    [InlineData("""{"Name":"A"}""")]
    [InlineData("""{"Id":null,"Name":"A"}""")]
    public async Task SavePartialAsync_ShouldRequireId(string body)
    {
        var response = await CreateController().SavePartialAsync("ORDER", "STATUS", Json(body), CancellationToken.None);

        Assert.False(response.Success);
        Assert.Equal("id_required", Assert.Single(response.Messages).Code);
    }

    [Theory]
    [InlineData("""{"Id":"not-a-guid"}""")]
    [InlineData("""{"Id":"00000000-0000-0000-0000-000000000000"}""")]
    [InlineData("""{"Id":42}""")]
    public async Task SavePartialAsync_ShouldRejectInvalidId(string body)
    {
        var response = await CreateController().SavePartialAsync("ORDER", "STATUS", Json(body), CancellationToken.None);

        Assert.False(response.Success);
        Assert.Equal("id_invalid", Assert.Single(response.Messages).Code);
    }

    [Theory]
    [InlineData("Id")]
    [InlineData("id")]
    public async Task SavePartialAsync_ShouldParseIdAndRemoveItFromData(string idKey)
    {
        var id = Guid.NewGuid();
        Dictionary<string, object?>? captured = null;
        var expected = new ApiResponse();

        _crud.Setup(x => x.SavePartialAsync("ORDER", "STATUS", id, It.IsAny<Dictionary<string, object?>>(), It.IsAny<CancellationToken>()))
            .Callback<string, string, Guid, Dictionary<string, object?>, CancellationToken>((_, _, _, data, _) => captured = data)
            .ReturnsAsync(expected);

        var response = await CreateController().SavePartialAsync("ORDER", "STATUS", Json($$"""{"{{idKey}}":"{{id}}","Status":"Closed"}"""), CancellationToken.None);

        Assert.Same(expected, response);
        Assert.Equal(["Status"], captured!.Keys);
        Assert.Equal("Closed", captured["Status"]);
    }

    [Fact]
    public async Task DeleteAsync_ShouldSoftDeleteById()
    {
        var id = Guid.NewGuid();
        var expected = new ApiResponse();

        _crud.Setup(x => x.DeleteAsync("ORDER", id, false, It.IsAny<CancellationToken>())).ReturnsAsync(expected);

        var response = await CreateController().DeleteAsync("ORDER", new DeleteCrudCommand { Id = id }, CancellationToken.None);

        Assert.Same(expected, response);
    }

    [Fact]
    public async Task GetAsync_ShouldReturnSingleRecordWhenIdIsGiven()
    {
        var id = Guid.NewGuid();
        IDictionary<string, object?> record = new Dictionary<string, object?> { ["Id"] = id };

        _crud.Setup(x => x.GetAsync("ORDER", id, It.IsAny<CancellationToken>())).ReturnsAsync(record);

        var response = await CreateController().GetAsync("ORDER", new Dictionary<string, string> { ["id"] = id.ToString() }, CancellationToken.None);

        var typed = Assert.IsType<ApiResponse<IDictionary<string, object?>>>(response);

        Assert.Same(record, typed.Value);
    }

    [Fact]
    public async Task GetAsync_ShouldPassEmptyGuidForInvalidId()
    {
        IDictionary<string, object?> record = new Dictionary<string, object?>();

        _crud.Setup(x => x.GetAsync("ORDER", Guid.Empty, It.IsAny<CancellationToken>())).ReturnsAsync(record);

        var response = await CreateController().GetAsync("ORDER", new Dictionary<string, string> { ["id"] = "abc" }, CancellationToken.None);

        Assert.Same(record, Assert.IsType<ApiResponse<IDictionary<string, object?>>>(response).Value);
    }

    [Fact]
    public async Task GetAsync_ShouldReturnListWhenIdIsMissingOrEmpty()
    {
        var expected = new PaginatedApiResponse<IDictionary<string, object?>>();
        var queries = new List<Dictionary<string, string>>();

        _crud.Setup(x => x.GetListAsync("ORDER", It.IsAny<Dictionary<string, string>>(), It.IsAny<CancellationToken>()))
            .Callback<string, Dictionary<string, string>, CancellationToken>((_, query, _) => queries.Add(query))
            .ReturnsAsync(expected);

        var controller = CreateController();

        Assert.Same(expected, await controller.GetAsync("ORDER", new Dictionary<string, string> { ["pageSize"] = "5" }, CancellationToken.None));
        Assert.Same(expected, await controller.GetAsync("ORDER", new Dictionary<string, string> { ["id"] = string.Empty }, CancellationToken.None));
        Assert.Same(expected, await controller.GetAsync("ORDER", null, CancellationToken.None));

        Assert.Equal(3, queries.Count);
        Assert.Equal("5", queries[0]["pageSize"]);
        Assert.Empty(queries[2]);
    }

    private CrudController CreateController() => new(_crud.Object);

    private static JsonElement Json(string json)
    {
        using var document = JsonDocument.Parse(json);

        return document.RootElement.Clone();
    }
}