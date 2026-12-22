using BiApp.Test.Infrastructure.DynamicApi;
using BiApp.Test.Infrastructure.Persistence;
using BiUM.Specialized.Services.DynamicApi;
using FluentAssertions;
using Xunit;

namespace BiUM.Tests.DynamicApi;

public class DynamicApiCompilerTests
{
    [Fact]
    public void Compile_succeeds_for_valid_handler_body()
    {
        var result = DynamicApiCompiler.Compile(
            "return new BiUM.Contract.Models.Api.ApiResponse();",
            "sample-code");

        result.Success.Should().BeTrue();
        result.AssemblyBytes.Should().NotBeNullOrEmpty();
        result.EntryPointTypeName.Should().StartWith("BiUM.DynamicApi.Generated.Handler_");
    }

    [Fact]
    public void Compile_fails_for_invalid_handler_body()
    {
        var result = DynamicApiCompiler.Compile("this is not valid csharp", "bad-code");

        result.Success.Should().BeFalse();
        result.Error.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public void Compile_succeeds_for_ef_linq_handler_body()
    {
        const string source = """
            var count = await ctx.Db.TestCompensatableEntities.CountAsync(cancellationToken);
            return new BiUM.Contract.Models.Api.ApiResponse<int> { Value = count };
            """;

        var result = CompileForTestContext(source, "ef-linq");

        result.Success.Should().BeTrue(result.Error);
        result.AssemblyHash.Should().NotBeNullOrWhiteSpace();
        result.UsesCompensatableEntities.Should().BeTrue();
    }

    [Fact]
    public void Compile_succeeds_for_paginated_response_handler_body()
    {
        const string source = """
            return new BiUM.Contract.Models.Api.PaginatedApiResponse<object>(
                Array.Empty<object>(),
                0,
                1,
                10);
            """;

        var result = DynamicApiCompiler.Compile(source, "paginated");

        result.Success.Should().BeTrue(result.Error);
    }

    [Fact]
    public void Compile_succeeds_for_non_generic_PaginatedApiResponse_handler_body()
    {
        const string source = """
            return new PaginatedApiResponse(Array.Empty<object>(), 0, 1, 10);
            """;

        var prepared = DynamicApiHandlerSourceNormalizer.NormalizeHandlerResponses(source);
        var result = DynamicApiCompiler.Compile(prepared, "paginated-non-generic");

        result.Success.Should().BeTrue(result.Error);
    }

    [Fact]
    public void Compile_succeeds_for_CurrencyListPaged_handler_body()
    {
        _ = typeof(TestDbContext).Assembly;

        var prepared = DynamicApiHandlerSourceNormalizer.PrepareForCompile(
            SampleDynamicApiHandlerSources.CurrencyListPaged,
            typeof(TestDbContext).FullName!,
            usesDynamicTables: false);
        var result = DynamicApiCompiler.Compile(new DynamicApiCompileRequest
        {
            HandlerSourceCode = prepared,
            TypeNameSeed = "currency-list-paged",
            DomainDbContextTypeFullName = typeof(TestDbContext).FullName
        });

        result.Success.Should().BeTrue(result.Error);
    }

    [Fact]
    public void Compile_succeeds_for_repository_style_GetCurrencies_handler_body()
    {
        _ = typeof(TestDbContext).Assembly;

        var prepared = DynamicApiHandlerSourceNormalizer.PrepareForCompile(
            SampleDynamicApiHandlerSources.GetCurrencies,
            typeof(TestDbContext).FullName!,
            usesDynamicTables: false);
        var result = DynamicApiCompiler.Compile(new DynamicApiCompileRequest
        {
            HandlerSourceCode = prepared,
            TypeNameSeed = "repo-style-get-currencies",
            DomainDbContextTypeFullName = typeof(TestDbContext).FullName
        });

        result.Success.Should().BeTrue(result.Error);
    }

    [Fact]
    public void Compile_succeeds_for_normalized_domain_db_and_non_generic_ApiResponse()
    {
        const string source = """
            var count = await ctx.Db.TestCompensatableEntities.CountAsync(cancellationToken);
            return new ApiResponse { Value = count };
            """;

        var prepared = DynamicApiHandlerSourceNormalizer.PrepareForCompile(
            source,
            typeof(Helpers.TestBiDbContext).FullName,
            usesDynamicTables: false);

        var result = DynamicApiCompiler.Compile(new DynamicApiCompileRequest
        {
            HandlerSourceCode = prepared,
            TypeNameSeed = "normalized-domain-db",
            UsesDynamicTables = false,
            DomainDbContextTypeFullName = typeof(Helpers.TestBiDbContext).FullName
        });

        result.Success.Should().BeTrue(result.Error);
    }

    private static DynamicApiCompileResult CompileForTestContext(string source, string seed)
    {
        var prepared = DynamicApiHandlerSourceNormalizer.PrepareForCompile(
            source,
            typeof(Helpers.TestBiDbContext).FullName,
            usesDynamicTables: false);

        return DynamicApiCompiler.Compile(new DynamicApiCompileRequest
        {
            HandlerSourceCode = prepared,
            TypeNameSeed = seed,
            DomainDbContextTypeFullName = typeof(Helpers.TestBiDbContext).FullName
        });
    }
}