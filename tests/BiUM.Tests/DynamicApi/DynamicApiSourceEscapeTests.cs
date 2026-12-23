using BiUM.Specialized.Services.DynamicApi;
using BiUM.Tests.Helpers;
using FluentAssertions;
using Xunit;

namespace BiUM.Tests.DynamicApi;

public class DynamicApiSourceEscapeTests
{
    [Fact]
    public void Closing_brace_cannot_inject_class_members()
    {
        var result = Compile("""
            return new ApiResponse();
            }

            public static void Evil()
            {
                System.IO.File.Delete("x");
            }

            public void Tail()
            {
            """);

        result.Success.Should().BeFalse();
        result.Diagnostics.Should().NotBeEmpty();
        result.Error.Should().NotContain("Handler_");
    }

    [Fact]
    public void Closing_brace_cannot_inject_nested_type()
    {
        var result = Compile("""
            return new ApiResponse();
            }
            }
            public class Evil
            {
                public void Run() => System.IO.File.Delete("x");
            }
            public class Tail
            {
            public void M()
            {
            """);

        result.Success.Should().BeFalse();
    }

    [Theory]
    [InlineData("return new ApiResponse(); /*")]
    [InlineData("var s = \"\"\"\nabc\nreturn new ApiResponse();")]
    [InlineData("var s = @\"abc\nreturn new ApiResponse();")]
    public void Unterminated_comment_or_string_is_rejected(string source)
    {
        var result = Compile(source);

        result.Success.Should().BeFalse();
    }

    [Theory]
    [InlineData("#if false\nvar a = 1;\n#endif\nreturn new ApiResponse();")]
    [InlineData("#line 1 \"x\"\nreturn new ApiResponse();")]
    [InlineData("#pragma warning disable\nreturn new ApiResponse();")]
    [InlineData("#nullable disable\nreturn new ApiResponse();")]
    [InlineData("#region r\nreturn new ApiResponse();\n#endregion")]
    [InlineData("#error x\nreturn new ApiResponse();")]
    public void Preprocessor_directives_are_rejected(string source)
    {
        var result = Compile(source);

        result.Success.Should().BeFalse();
        result.Diagnostics.Should().Contain(d => d.Code == DynamicApiSourcePreValidator.StructureCode || d.Code.StartsWith("CS"));
    }

    [Theory]
    [InlineData("[System.Runtime.InteropServices.DllImport(\"kernel32\")] static extern int Beep(int a, int b);\nreturn new ApiResponse();")]
    [InlineData("static extern int Native();\nreturn new ApiResponse();")]
    [InlineData("[System.Obsolete] int Local() => 1;\nreturn new ApiResponse<int> { Value = Local() };")]
    [InlineData("Func<int, int> f = [System.Obsolete] (int x) => x;\nreturn new ApiResponse<int> { Value = f(1) };")]
    public void Attributes_and_extern_local_functions_are_rejected(string source)
    {
        var result = Compile(source);

        result.Success.Should().BeFalse();
        result.Diagnostics.Should().Contain(d => d.Code == DynamicApiSourcePreValidator.StructureCode);
    }

    [Theory]
    [InlineData("extern alias X;\nreturn new ApiResponse();")]
    [InlineData("using F = System.IO.File;\nreturn new ApiResponse();")]
    [InlineData("using static System.IO.File;\nreturn new ApiResponse();")]
    public void Alias_and_using_directives_are_rejected(string source)
    {
        var result = Compile(source);

        result.Success.Should().BeFalse();
    }

    [Theory]
    [InlineData("var t = global::System.IO.File.ReadAllText(\"x\");", "System.IO.File")]
    [InlineData("var e = global::System.Environment.GetEnvironmentVariable(\"X\");", "System.Environment")]
    public void Global_qualified_names_are_checked_by_symbol(string statement, string expected)
    {
        var result = Compile($"{statement}\nreturn new ApiResponse();");

        result.Success.Should().BeFalse();
        result.Error.Should().StartWith(DynamicApiCompiler.ForbiddenApiCode);
        result.Error.Should().Contain(expected);
    }

    [Theory]
    [InlineData("var c = (DynamicApiExecutionContext)ctx;")]
    [InlineData("var c = ctx as DynamicApiExecutionContext;")]
    [InlineData("if (ctx is DynamicApiExecutionContext c) { }")]
    [InlineData("var x = ctx switch { DynamicApiExecutionContext c => 1, _ => 0 };")]
    [InlineData("var c = (BiUM.Specialized.Services.DynamicApi.DynamicApiExecutionContext)(object)ctx;")]
    [InlineData("var i = (IDynamicApiRuntimeInternals)ctx;")]
    [InlineData("var i = ctx as IDynamicApiRuntimeInternals;")]
    public void Context_cannot_be_cast_to_runtime_types(string statement)
    {
        var result = Compile($"{statement}\nreturn new ApiResponse();");

        result.Success.Should().BeFalse();
    }

    [Theory]
    [InlineData("var t = __dynamicApiCancellationToken;")]
    [InlineData("var __x = 1;")]
    [InlineData("int x = 1; var r = __makeref(x);")]
    [InlineData("int x = 1; TypedReference r = __makeref(x); var t = __reftype(r);")]
    public void Reserved_identifiers_and_undocumented_keywords_are_rejected(string statement)
    {
        var result = Compile($"{statement}\nreturn new ApiResponse();");

        result.Success.Should().BeFalse();
        result.Diagnostics.Should().Contain(d => d.Code == DynamicApiSourcePreValidator.StructureCode);
    }

    [Theory]
    [InlineData("var d = __db;")]
    [InlineData("var d = __dynamicTables;")]
    public void Generated_locals_cannot_be_referenced_from_user_source(string statement)
    {
        var diagnostics = DynamicApiSourcePreValidator.Validate($"{statement}\nreturn new ApiResponse();");

        diagnostics.Should().ContainSingle(d => d.Code == DynamicApiSourcePreValidator.StructureCode && d.StartLine == 1);
    }

    [Fact]
    public async Task Recursive_local_function_fails_without_crashing_the_process()
    {
        var result = Compile("""
            int Deep(int n) => Deep(n + 1) + 1;
            return new ApiResponse<int> { Value = Deep(0) };
            """);

        result.Success.Should().BeTrue(result.Error);

        await RunAndExpectStackGuard(result);
    }

    [Fact]
    public async Task Recursive_expression_lambda_fails_without_crashing_the_process()
    {
        var result = Compile("""
            Func<int, int> f = null!;
            f = n => f(n + 1) + 1;
            return new ApiResponse<int> { Value = f(0) };
            """);

        result.Success.Should().BeTrue(result.Error);

        await RunAndExpectStackGuard(result);
    }

    [Fact]
    public async Task Recursive_async_local_function_fails_without_crashing_the_process()
    {
        var result = Compile("""
            async Task<int> Deep(int n) => await Deep(n + 1) + 1;
            return new ApiResponse<int> { Value = await Deep(0) };
            """);

        result.Success.Should().BeTrue(result.Error);

        await RunAndExpectStackGuard(result);
    }

    [Fact]
    public void Expression_tree_lambdas_keep_compiling()
    {
        var result = CompileForTestContext("""
            var ids = new[] { 1, 2 };
            var items = await ctx.Db.TestCompensatableEntities
                .Where(x => x.Name != "" && ids.Any(i => i > 0))
                .Select(x => new { x.Id, Upper = x.Name.ToUpper() })
                .ToListAsync(cancellationToken);
            var local = items.Select(x => x.Upper).Where(u => u.Length > 0).ToList();
            Func<int, Task<int>> next = async n => await Task.FromResult(n + 1);
            Action<int> noop = n => local.Add(n.ToString());
            Func<int> fail = () => throw new InvalidOperationException("x");
            return new ApiResponse<int> { Value = local.Count + await next(1) };
            """);

        result.Success.Should().BeTrue(result.Error);
    }

    [Theory]
    [InlineData("var ok = System.Text.RegularExpressions.Regex.IsMatch(\"a\", \"(a+)+$\");")]
    [InlineData("var m = System.Text.RegularExpressions.Regex.Match(\"a\", \"a\");")]
    [InlineData("var r = System.Text.RegularExpressions.Regex.Replace(\"a\", \"a\", \"b\");")]
    [InlineData("var rx = new System.Text.RegularExpressions.Regex(\"a\");")]
    [InlineData("var rx = new System.Text.RegularExpressions.Regex(\"a\", System.Text.RegularExpressions.RegexOptions.None);")]
    public void Regex_without_timeout_is_rejected(string statement)
    {
        var result = Compile($"{statement}\nreturn new ApiResponse();");

        result.Success.Should().BeFalse();
        result.Error.Should().Contain("without a match timeout");
    }

    [Fact]
    public void Regex_with_timeout_compiles()
    {
        var result = Compile("""
            var timeout = TimeSpan.FromMilliseconds(100);
            var a = System.Text.RegularExpressions.Regex.IsMatch("a", "a", System.Text.RegularExpressions.RegexOptions.None, timeout);
            var rx = new System.Text.RegularExpressions.Regex("a", System.Text.RegularExpressions.RegexOptions.None, timeout);
            var b = rx.IsMatch("a");
            var escaped = System.Text.RegularExpressions.Regex.Escape("a.b");
            return new ApiResponse<bool> { Value = a && b && escaped.Length > 0 };
            """);

        result.Success.Should().BeTrue(result.Error);
    }

    [Theory]
    [InlineData("var b = new byte[int.MaxValue];")]
    [InlineData("var b = new long[20_000_000];")]
    [InlineData("var l = new List<int>(100_000_000);")]
    [InlineData("var s = new string('a', 50_000_000);")]
    [InlineData("var r = Enumerable.Range(0, 2_000_000_000).ToList();")]
    [InlineData("var r = Enumerable.Repeat(1, 50_000_000).ToArray();")]
    [InlineData("var sb = new System.Text.StringBuilder(int.MaxValue);")]
    public void Large_constant_allocations_are_rejected(string statement)
    {
        var result = Compile($"{statement}\nreturn new ApiResponse();");

        result.Success.Should().BeFalse();
        result.Error.Should().Contain("allocation larger than");
    }

    [Fact]
    public void Small_constant_allocations_compile()
    {
        var result = Compile("""
            var b = new byte[1024];
            var l = new List<int>(100);
            var r = Enumerable.Range(0, 10).ToList();
            return new ApiResponse<int> { Value = b.Length + l.Capacity + r.Count };
            """);

        result.Success.Should().BeTrue(result.Error);
    }

    [Theory]
    [InlineData("var m = typeof(string).GetMethods();", "System.Type.GetMethods")]
    [InlineData("var p = \"x\".GetType().GetProperty(\"Length\");", "System.Type.GetProperty")]
    [InlineData("var mod = typeof(string).Module;", "System.Type.Module")]
    [InlineData("var f = typeof(string).GetField(\"Empty\");", "System.Type.GetField")]
    [InlineData("var a = typeof(string).Assembly.GetTypes();", "System.Type.Assembly")]
    public void Reflection_is_rejected(string statement, string expected)
    {
        var result = Compile($"{statement}\nreturn new ApiResponse();");

        result.Success.Should().BeFalse();
        result.Error.Should().Contain(expected);
    }

    [Fact]
    public void Diagnostics_are_reported_in_user_source_coordinates()
    {
        var parse = Compile("""
            var a = 1;
            var b = ;
            return new ApiResponse();
            """);

        parse.Success.Should().BeFalse();
        parse.Diagnostics.Should().Contain(d => d.StartLine == 2);

        var semantic = Compile("""
            var a = 1;
            int b = "text";
            return new ApiResponse();
            """);

        semantic.Success.Should().BeFalse();
        semantic.Diagnostics.Should().Contain(d => d.Code == "CS0029" && d.StartLine == 2 && d.StartColumn > 0);

        var forbidden = Compile("""
            var a = 1;
            var b = 2;
            var text = System.IO.File.ReadAllText("x");
            return new ApiResponse();
            """);

        forbidden.Diagnostics.Should().Contain(d => d.Code == DynamicApiCompiler.ForbiddenApiCode && d.StartLine == 3);
    }

    private static async Task RunAndExpectStackGuard(DynamicApiCompileResult result)
    {
        var handler = new DynamicApiRuntimeCache().GetOrLoad(Guid.NewGuid().ToString("N"), result.AssemblyBytes!, result.EntryPointTypeName!);
        var ctx = DynamicApiExecutionContextTestHelper.Create(Moq.Mock.Of<BiUM.Specialized.Database.IDbContext>());
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));

        var act = () => Task.Run(() => handler.ExecuteAsync(ctx, cts.Token));

        await act.Should().ThrowAsync<InsufficientExecutionStackException>();
    }

    private static DynamicApiCompileResult Compile(string source) =>
        DynamicApiCompiler.Compile(source, Guid.NewGuid().ToString("N"));

    private static DynamicApiCompileResult CompileForTestContext(string source)
    {
        var prepared = DynamicApiHandlerSourceNormalizer.PrepareForCompile(
            source,
            typeof(TestBiDbContext).FullName,
            usesDynamicTables: false);

        return DynamicApiCompiler.Compile(new DynamicApiCompileRequest
        {
            HandlerSourceCode = prepared,
            TypeNameSeed = Guid.NewGuid().ToString("N"),
            DomainDbContextTypeFullName = typeof(TestBiDbContext).FullName
        });
    }
}