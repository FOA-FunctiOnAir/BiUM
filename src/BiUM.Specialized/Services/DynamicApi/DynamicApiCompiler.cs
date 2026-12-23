using BiUM.Infrastructure.Common.Models;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace BiUM.Specialized.Services.DynamicApi;

public sealed class DynamicApiCompileResult
{
    public bool Success { get; init; }
    public byte[]? AssemblyBytes { get; init; }
    public string? EntryPointTypeName { get; init; }
    public string? AssemblyHash { get; init; }
    public string? Error { get; init; }
    public IReadOnlyList<DynamicApiDiagnostic> Diagnostics { get; init; } = [];
    public bool UsesCompensatableEntities { get; init; }
}

public sealed class DynamicApiCompileRequest
{
    public required string HandlerSourceCode { get; init; }

    public required string TypeNameSeed { get; init; }

    public bool UsesDynamicTables { get; init; }

    public string? DomainDbContextTypeFullName { get; init; }

    public IReadOnlyList<string> AdditionalSourceFiles { get; init; } = [];
}

public static class DynamicApiCompiler
{
    public static DynamicApiCompileResult Compile(string sourceCode, string typeNameSeed) =>
        Compile(new DynamicApiCompileRequest
        {
            HandlerSourceCode = sourceCode,
            TypeNameSeed = typeNameSeed,
            UsesDynamicTables = false
        });

    private static readonly string[] _generatedIdentifiers = ["__db", "__dynamicTables"];

    public static DynamicApiCompileResult Compile(DynamicApiCompileRequest request)
    {
        var structureErrors = DynamicApiSourcePreValidator.Validate(request.HandlerSourceCode, _generatedIdentifiers);

        if (structureErrors.Count > 0)
        {
            return Failed(structureErrors);
        }

        var className = $"Handler_{SanitizeTypeSeed(request.TypeNameSeed)}";
        var entryPointTypeName = $"BiUM.DynamicApi.Generated.{className}";
        var (handlerSource, userLineOffset, generatedStatementCount) = BuildHandlerSource(
            className,
            request.HandlerSourceCode,
            request.UsesDynamicTables,
            request.DomainDbContextTypeFullName);
        var handlerTree = CSharpSyntaxTree.ParseText(handlerSource);
        var syntaxTrees = new List<SyntaxTree> { handlerTree };

        foreach (var additionalSource in request.AdditionalSourceFiles)
        {
            syntaxTrees.Add(CSharpSyntaxTree.ParseText(additionalSource));
        }

        var references = CollectReferences(request);
        var compilation = CSharpCompilation.Create(
            assemblyName: $"DynamicApi_{Guid.NewGuid():N}",
            syntaxTrees: syntaxTrees,
            references: references,
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
                .WithOptimizationLevel(OptimizationLevel.Release)
                .WithAllowUnsafe(false));

        var errors = compilation.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .Select(d => ToDiagnostic(d, handlerTree, userLineOffset))
            .ToList();

        if (errors.Count > 0)
        {
            return Failed(errors);
        }

        if (!HasExpectedShape(handlerTree, className))
        {
            return Failed(
            [
                new DynamicApiDiagnostic
                {
                    Severity = DynamicApiDiagnostic.ErrorSeverity,
                    Code = DynamicApiSourcePreValidator.StructureCode,
                    Message = "The source must be a method body; declaring members or types is not allowed."
                }
            ]);
        }

        var semanticModel = compilation.GetSemanticModel(handlerTree);
        var userStatements = GetUserStatements(handlerTree, generatedStatementCount);
        var guard = DynamicApiSourceGuard.Analyze(semanticModel, userStatements, userLineOffset);

        if (guard.Violations.Count > 0)
        {
            return new DynamicApiCompileResult
            {
                Success = false,
                Error = $"{ForbiddenApiCode}: {string.Join("; ", guard.Violations)}",
                Diagnostics = guard.Diagnostics
            };
        }

        var rewrittenTree = RewriteForCancellation(handlerTree, generatedStatementCount, semanticModel);
        var finalCompilation = compilation.ReplaceSyntaxTree(handlerTree, rewrittenTree);

        using var ms = new MemoryStream();
        var emitResult = finalCompilation.Emit(ms);

        if (!emitResult.Success)
        {
            var emitErrors = emitResult.Diagnostics
                .Where(d => d.Severity == DiagnosticSeverity.Error)
                .Select(d => ToDiagnostic(d, null, userLineOffset))
                .ToList();

            return Failed(emitErrors);
        }

        var bytes = ms.ToArray();

        return new DynamicApiCompileResult
        {
            Success = true,
            AssemblyBytes = bytes,
            EntryPointTypeName = entryPointTypeName,
            AssemblyHash = Convert.ToHexString(SHA256.HashData(bytes)),
            UsesCompensatableEntities = guard.UsesCompensatableEntities
        };
    }

    public const string ForbiddenApiCode = "dynamic_api_forbidden_api";

    private static DynamicApiCompileResult Failed(IReadOnlyList<DynamicApiDiagnostic> diagnostics) =>
        new()
        {
            Success = false,
            Error = string.Join(Environment.NewLine, diagnostics.Select(d => d.ToString())),
            Diagnostics = diagnostics
        };

    private static DynamicApiDiagnostic ToDiagnostic(Diagnostic diagnostic, SyntaxTree? handlerTree, int userLineOffset)
    {
        var location = diagnostic.Location;
        var inUserSource = handlerTree is not null && location.IsInSource && location.SourceTree == handlerTree;
        var span = location.GetLineSpan();
        var startLine = span.StartLinePosition.Line - userLineOffset + 1;
        var endLine = span.EndLinePosition.Line - userLineOffset + 1;

        if (!inUserSource || startLine < 1)
        {
            return new DynamicApiDiagnostic
            {
                Severity = DynamicApiDiagnostic.ErrorSeverity,
                Code = diagnostic.Id,
                Message = diagnostic.GetMessage()
            };
        }

        return new DynamicApiDiagnostic
        {
            Severity = DynamicApiDiagnostic.ErrorSeverity,
            Code = diagnostic.Id,
            Message = diagnostic.GetMessage(),
            StartLine = startLine,
            StartColumn = span.StartLinePosition.Character + 1,
            EndLine = Math.Max(startLine, endLine),
            EndColumn = span.EndLinePosition.Character + 1
        };
    }

    private static bool HasExpectedShape(SyntaxTree handlerTree, string className)
    {
        var root = (CompilationUnitSyntax)handlerTree.GetRoot();

        if (root.Members.Count != 1 || root.Members[0] is not FileScopedNamespaceDeclarationSyntax ns || ns.Members.Count != 1)
        {
            return false;
        }

        return ns.Members[0] is ClassDeclarationSyntax handlerClass &&
               handlerClass.Identifier.Text == className &&
               handlerClass.Members.Count == 1 &&
               handlerClass.Members[0] is MethodDeclarationSyntax { Identifier.Text: nameof(IDynamicApiHandler.ExecuteAsync) };
    }

    private static List<SyntaxNode> GetUserStatements(SyntaxTree handlerTree, int generatedStatementCount)
    {
        var body = GetHandlerBody(handlerTree);

        return body.Statements.Skip(generatedStatementCount).Cast<SyntaxNode>().ToList();
    }

    private static BlockSyntax GetHandlerBody(SyntaxTree handlerTree) =>
        handlerTree.GetRoot()
            .DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .First(m => m.Identifier.Text == nameof(IDynamicApiHandler.ExecuteAsync))
            .Body!;

    private static SyntaxTree RewriteForCancellation(SyntaxTree handlerTree, int generatedStatementCount, SemanticModel semanticModel)
    {
        var root = handlerTree.GetRoot();
        var body = GetHandlerBody(handlerTree);
        var rewriter = new DynamicApiCancellationRewriter(semanticModel);
        var statements = body.Statements
            .Select((statement, index) => index < generatedStatementCount ? statement : (StatementSyntax)rewriter.Visit(statement))
            .ToList();
        var newBody = body.WithStatements(SyntaxFactory.List(statements));

        return handlerTree.WithRootAndOptions(root.ReplaceNode(body, newBody), handlerTree.Options);
    }

    private static string SanitizeTypeSeed(string seed)
    {
        var sb = new StringBuilder(seed.Length);

        foreach (var ch in seed)
        {
            if (char.IsLetterOrDigit(ch))
            {
                sb.Append(ch);
            }
            else
            {
                sb.Append('_');
            }
        }

        return sb.Length > 0 ? sb.ToString() : "Handler";
    }

    private static (string Source, int UserLineOffset, int GeneratedStatementCount) BuildHandlerSource(
        string className,
        string userSource,
        bool usesDynamicTables,
        string? domainDbContextTypeFullName)
    {
        var generatedStatements = new List<string>
        {
            $"var cancellationToken = {DynamicApiCancellationRewriter.TokenName};"
        };

        if (usesDynamicTables)
        {
            generatedStatements.Add("await using var __dynamicTables = DynamicTableDbContextFactory.Create(ctx);");
        }
        else if (!string.IsNullOrWhiteSpace(domainDbContextTypeFullName))
        {
            generatedStatements.Add($"var __db = ({domainDbContextTypeFullName})ctx.Db;");
        }

        var prefix = new StringBuilder();
        prefix.AppendLine("using System;");
        prefix.AppendLine("using System.Collections.Generic;");
        prefix.AppendLine("using System.Linq;");
        prefix.AppendLine("using System.Threading;");
        prefix.AppendLine("using System.Threading.Tasks;");
        prefix.AppendLine("using BiUM.Contract.Models.Api;");
        prefix.AppendLine("using BiUM.Specialized.Database;");
        prefix.AppendLine("using BiUM.Specialized.Services.DynamicApi;");
        prefix.AppendLine("using Microsoft.EntityFrameworkCore;");
        prefix.AppendLine();
        prefix.AppendLine("namespace BiUM.DynamicApi.Generated;");
        prefix.AppendLine();
        prefix.AppendLine($"public sealed class {className} : IDynamicApiHandler");
        prefix.AppendLine("{");
        prefix.AppendLine($"    public async Task<object> ExecuteAsync(IDynamicApiExecutionContext ctx, CancellationToken {DynamicApiCancellationRewriter.TokenName})");
        prefix.AppendLine("    {");

        foreach (var statement in generatedStatements)
        {
            prefix.AppendLine($"        {statement}");
        }

        var prefixText = prefix.ToString();
        var userLineOffset = prefixText.Count(c => c == '\n');
        var source = new StringBuilder(prefixText);
        source.AppendLine(userSource);
        source.AppendLine("    }");
        source.AppendLine("}");

        return (source.ToString(), userLineOffset, generatedStatements.Count);
    }

    private static readonly string[] _frameworkAssemblies =
    [
        "System.Private.CoreLib",
        "System.Runtime",
        "netstandard",
        "System.Collections",
        "System.Collections.Concurrent",
        "System.ComponentModel",
        "System.ComponentModel.Annotations",
        "System.ComponentModel.Primitives",
        "System.Globalization",
        "System.Linq",
        "System.Linq.AsyncEnumerable",
        "System.Linq.Expressions",
        "System.Linq.Queryable",
        "System.Memory",
        "System.ObjectModel",
        "System.Runtime.Extensions",
        "System.Runtime.Numerics",
        "System.Security.Cryptography",
        "System.Text.Encoding.Extensions",
        "System.Text.Encodings.Web",
        "System.Text.Json",
        "System.Text.RegularExpressions",
        "System.Threading",
        "System.Threading.Tasks"
    ];

    private static readonly HashSet<string> _deniedAssemblies = new(StringComparer.OrdinalIgnoreCase)
    {
        "System.Console",
        "System.Diagnostics.EventLog",
        "System.Diagnostics.Process",
        "System.IO.FileSystem.Watcher",
        "System.IO.IsolatedStorage",
        "System.IO.MemoryMappedFiles",
        "System.IO.Pipes",
        "System.Net.NameResolution",
        "System.Net.Ping",
        "System.Net.Requests",
        "System.Net.Sockets",
        "System.Net.WebClient",
        "System.Reflection.Emit",
        "System.Reflection.Emit.ILGeneration",
        "System.Reflection.Emit.Lightweight",
        "System.Runtime.Loader",
        "Microsoft.Win32.Registry"
    };

    private static IEnumerable<MetadataReference> CollectReferences(DynamicApiCompileRequest request)
    {
        var referencePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") is string trustedPlatformAssemblies)
        {
            var platformPaths = trustedPlatformAssemblies
                .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
                .GroupBy(Path.GetFileNameWithoutExtension, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key!, g => g.First(), StringComparer.OrdinalIgnoreCase);

            foreach (var name in _frameworkAssemblies)
            {
                if (platformPaths.TryGetValue(name, out var path))
                {
                    referencePaths.Add(path);
                }
            }
        }

        var assemblies = new HashSet<Assembly>();
        AddAssemblyGraph(typeof(IDynamicApiHandler).Assembly, assemblies);
        AddAssemblyGraph(typeof(DomainDynamicApi).Assembly, assemblies);

        if (!string.IsNullOrWhiteSpace(request.DomainDbContextTypeFullName))
        {
            var domainDbContextType = ResolveType(request.DomainDbContextTypeFullName);

            if (domainDbContextType is not null)
            {
                AddAssemblyGraph(domainDbContextType.Assembly, assemblies);
                AddDbSetEntityAssemblies(domainDbContextType, assemblies);
            }
        }

        foreach (var assembly in assemblies)
        {
            if (assembly.IsDynamic || string.IsNullOrEmpty(assembly.Location))
            {
                continue;
            }

            if (_deniedAssemblies.Contains(assembly.GetName().Name ?? string.Empty))
            {
                continue;
            }

            referencePaths.Add(assembly.Location);
        }

        foreach (var path in referencePaths)
        {
            yield return MetadataReference.CreateFromFile(path);
        }
    }

    private static void AddDbSetEntityAssemblies(Type domainDbContextType, HashSet<Assembly> assemblies)
    {
        foreach (var property in domainDbContextType.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!property.PropertyType.IsGenericType ||
                property.PropertyType.GetGenericTypeDefinition() != typeof(Microsoft.EntityFrameworkCore.DbSet<>))
            {
                continue;
            }

            var entityType = property.PropertyType.GetGenericArguments()[0];
            AddAssemblyGraph(entityType.Assembly, assemblies);
        }
    }

    private static void AddAssemblyGraph(Assembly assembly, HashSet<Assembly> assemblies)
    {
        if (assembly.IsDynamic || string.IsNullOrEmpty(assembly.Location) || !assemblies.Add(assembly))
        {
            return;
        }

        foreach (var reference in assembly.GetReferencedAssemblies())
        {
            try
            {
                AddAssemblyGraph(Assembly.Load(reference), assemblies);
            }
            catch (FileNotFoundException)
            {
            }
            catch (FileLoadException)
            {
            }
        }
    }

    private static Type? ResolveType(string fullName)
    {
        var type = Type.GetType(fullName);

        if (type is not null)
        {
            return type;
        }

        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            type = assembly.GetType(fullName, throwOnError: false);

            if (type is not null)
            {
                return type;
            }
        }

        return null;
    }
}