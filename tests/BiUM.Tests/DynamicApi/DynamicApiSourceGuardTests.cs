using BiUM.Specialized.Services.DynamicApi;
using BiUM.Tests.Helpers;
using FluentAssertions;
using Xunit;

namespace BiUM.Tests.DynamicApi;

public class DynamicApiSourceGuardTests
{
    [Theory]
    [InlineData("var text = System.IO.File.ReadAllText(\"x\");", "System.IO.File")]
    [InlineData("System.IO.Directory.Delete(\"x\");", "System.IO.Directory")]
    [InlineData("var v = Environment.GetEnvironmentVariable(\"X\");", "System.Environment")]
    [InlineData("Environment.Exit(1);", "System.Environment")]
    [InlineData("GC.Collect();", "System.GC")]
    [InlineData("var m = typeof(string).GetMethod(\"Trim\", Type.EmptyTypes);", "System.Type.GetMethod")]
    [InlineData("var t = Type.GetType(\"System.IO.File\");", "System.Type.GetType")]
    [InlineData("var o = Activator.CreateInstance(typeof(object));", "System.Activator")]
    [InlineData("var a = typeof(string).Assembly;", "System.Type.Assembly")]
    [InlineData("Func<int> f = () => 1; var r = f.DynamicInvoke();", "System.Delegate.DynamicInvoke")]
    [InlineData("var c = new System.Net.Http.HttpClient();", "System.Net.Http.HttpClient")]
    [InlineData("await Task.Run(() => 1);", "System.Threading.Tasks.Task.Run")]
    [InlineData("var th = new Thread(() => { });", "System.Threading.Thread")]
    [InlineData("Parallel.For(0, 2, i => { });", "System.Threading.Tasks.Parallel")]
    [InlineData("System.Linq.Expressions.Expression<Func<int>> e = () => 1; var d = e.Compile();", "System.Linq.Expressions")]
    [InlineData("IServiceProvider sp = null!;", "System.IServiceProvider")]
    public void Forbidden_api_is_rejected(string statement, string expected)
    {
        var result = Compile($"{statement}\nreturn new ApiResponse();");

        result.Success.Should().BeFalse();
        result.Error.Should().StartWith(DynamicApiCompiler.ForbiddenApiCode);
        result.Error.Should().Contain(expected);
    }

    [Theory]
    [InlineData("var p = System.Diagnostics.Process.Start(\"cmd\");")]
    [InlineData("Console.WriteLine(\"x\");")]
    [InlineData("var s = new System.Net.Sockets.Socket(System.Net.Sockets.SocketType.Stream, System.Net.Sockets.ProtocolType.Tcp);")]
    public void Denied_assemblies_are_not_referenced(string statement)
    {
        var result = Compile($"{statement}\nreturn new ApiResponse();");

        result.Success.Should().BeFalse();
    }

    [Theory]
    [InlineData("var db = ctx.Db.Database;")]
    [InlineData("var n = await ctx.Db.TestCompensatableEntities.IgnoreQueryFilters().CountAsync(cancellationToken);")]
    [InlineData("var n = await ctx.Db.TestCompensatableEntities.FromSqlRaw(\"select 1\").CountAsync(cancellationToken);")]
    [InlineData("await ctx.Db.TestCompensatableEntities.ExecuteDeleteAsync(cancellationToken);")]
    [InlineData("var n = await ctx.Db.DomainDynamicApiVersions.CountAsync(cancellationToken);")]
    [InlineData("var n = await ctx.Db.Set<BiUM.Infrastructure.Common.Models.DomainCrud>().CountAsync(cancellationToken);")]
    [InlineData("var raw = (Microsoft.EntityFrameworkCore.DbContext)(object)ctx.Db;")]
    [InlineData("var b = new DbContextOptionsBuilder();")]
    public void Database_escape_hatches_are_rejected(string statement)
    {
        var result = CompileForTestContext($"{statement}\nreturn new ApiResponse();");

        result.Success.Should().BeFalse();
        result.Error.Should().StartWith(DynamicApiCompiler.ForbiddenApiCode);
    }

    [Fact]
    public void Dynamic_member_access_is_rejected_but_dynamic_type_argument_is_allowed()
    {
        var rejected = Compile("""
            dynamic value = 1;
            var text = value.ToString();
            return new ApiResponse();
            """);

        rejected.Success.Should().BeFalse();
        rejected.Error.Should().Contain("dynamic member access");

        var allowed = Compile("""
            var payload = new Dictionary<string, dynamic> { ["a"] = 1 };
            return new ApiResponse<int> { Value = payload.Count };
            """);

        allowed.Success.Should().BeTrue(allowed.Error);
    }

    [Fact]
    public void Unsafe_code_does_not_compile()
    {
        var result = Compile("""
            unsafe
            {
                int x = 1;
                int* p = &x;
            }
            return new ApiResponse();
            """);

        result.Success.Should().BeFalse();
    }

    [Fact]
    public void Allowed_apis_compile()
    {
        var result = CompileForTestContext("""
            var sb = new System.Text.StringBuilder();
            sb.Append(Environment.NewLine);
            var ok = System.Text.RegularExpressions.Regex.IsMatch("abc", "b", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1));
            var json = System.Text.Json.JsonSerializer.Serialize(new { a = 1 });
            using var stream = new System.IO.MemoryStream();
            var hash = System.Security.Cryptography.SHA256.HashData(new byte[] { 1 });
            var name = typeof(string).Name;
            await Task.Delay(1, cancellationToken);
            var items = await ctx.Db.TestCompensatableEntities.Where(x => x.Name != "").ToListAsync(cancellationToken);
            await ctx.Db.SaveChangesAsync(cancellationToken);
            return new ApiResponse { Value = items.Count + json.Length + hash.Length + name.Length + (ok ? 1 : 0) + sb.Length };
            """);

        result.Success.Should().BeTrue(result.Error);
    }

    [Fact]
    public void Violation_reports_user_source_line()
    {
        var result = Compile("""
            var a = 1;
            var b = 2;
            var text = System.IO.File.ReadAllText("x");
            return new ApiResponse();
            """);

        result.Error.Should().Contain("(line 3)");
    }

    [Fact]
    public async Task Injected_cancellation_check_stops_infinite_loop()
    {
        var result = Compile("""
            var i = 0;
            while (true)
            {
                i++;
            }
            """);

        result.Success.Should().BeTrue(result.Error);

        var handler = new DynamicApiRuntimeCache().GetOrLoad("loop", result.AssemblyBytes!, result.EntryPointTypeName!);
        var ctx = DynamicApiExecutionContextTestHelper.Create(Moq.Mock.Of<BiUM.Specialized.Database.IDbContext>());
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));

        var act = () => handler.ExecuteAsync(ctx, cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task Injected_cancellation_check_stops_recursive_static_local_function()
    {
        var result = Compile("""
            static int Spin(int n) => Spin(n + 1);
            return new ApiResponse<int> { Value = Spin(0) };
            """);

        result.Success.Should().BeTrue(result.Error);

        var handler = new DynamicApiRuntimeCache().GetOrLoad("recursion", result.AssemblyBytes!, result.EntryPointTypeName!);
        var ctx = DynamicApiExecutionContextTestHelper.Create(Moq.Mock.Of<BiUM.Specialized.Database.IDbContext>());
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var act = () => handler.ExecuteAsync(ctx, cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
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