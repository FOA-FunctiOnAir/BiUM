using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System;
using System.Collections.Generic;
using System.Linq;

namespace BiUM.Specialized.Services.DynamicApi;

public sealed class DynamicApiSourceGuardResult
{
    public IReadOnlyList<string> Violations { get; init; } = [];

    public IReadOnlyList<DynamicApiDiagnostic> Diagnostics { get; init; } = [];

    public bool UsesCompensatableEntities { get; init; }
}

public static class DynamicApiSourceGuard
{
    private const string CompensatableEntityInterface = "BiUM.Core.Compensation.ICompensatableEntity";
    private const string DbContextTypeName = "Microsoft.EntityFrameworkCore.DbContext";
    private const string RegexTypeName = "System.Text.RegularExpressions.Regex";
    private const string TimeSpanTypeName = "System.TimeSpan";
    private const string EnumerableTypeName = "System.Linq.Enumerable";

    public const long MaxConstantAllocation = 10_000_000;

    private static readonly HashSet<string> _regexMembersWithoutTimeout = new(StringComparer.Ordinal)
    {
        "Escape",
        "Unescape",
        "get_CacheSize"
    };

    private static readonly string[] _forbiddenNamespaces =
    [
        "System.IO",
        "System.Reflection",
        "System.Runtime",
        "System.Net",
        "System.Linq.Expressions",
        "System.Diagnostics",
        "System.Timers",
        "System.Data",
        "System.Security.AccessControl",
        "System.Security.Principal",
        "Microsoft.Win32",
        "Microsoft.Data",
        "Microsoft.AspNetCore",
        "Microsoft.Extensions.DependencyInjection",
        "Microsoft.Extensions.Configuration",
        "Microsoft.Extensions.Hosting",
        "Microsoft.EntityFrameworkCore.Infrastructure",
        "Microsoft.EntityFrameworkCore.Storage",
        "Microsoft.EntityFrameworkCore.Diagnostics",
        "Npgsql",
        "BiUM.Specialized.Services",
        "BiUM.Specialized.Interceptors",
        "BiUM.Infrastructure.Services",
        "BiUM.Core.Locking",
        "BiUM.Core.Database"
    ];

    private static readonly HashSet<string> _allowedTypes = new(StringComparer.Ordinal)
    {
        "System.IO.MemoryStream",
        "System.IO.StringReader",
        "System.IO.StringWriter",
        "System.IO.Stream",
        "System.IO.TextReader",
        "System.IO.TextWriter",
        "System.IO.SeekOrigin",
        "System.Net.HttpStatusCode",
        "System.Net.WebUtility",
        "System.Diagnostics.Stopwatch",
        "System.Runtime.CompilerServices.ConfiguredTaskAwaitable",
        "System.Runtime.CompilerServices.ConfiguredTaskAwaitable<TResult>",
        "System.Runtime.CompilerServices.ConfiguredValueTaskAwaitable",
        "System.Runtime.CompilerServices.ConfiguredValueTaskAwaitable<TResult>",
        "System.Runtime.CompilerServices.ConfiguredCancelableAsyncEnumerable<T>",
        "System.Runtime.CompilerServices.TaskAwaiter",
        "System.Runtime.CompilerServices.TaskAwaiter<TResult>",
        "System.Runtime.CompilerServices.ValueTaskAwaiter",
        "System.Runtime.CompilerServices.ValueTaskAwaiter<TResult>",
        "BiUM.Specialized.Services.DynamicApi.IDynamicApiExecutionContext",
        "BiUM.Specialized.Services.DynamicApi.IDynamicApiHttp",
        "BiUM.Specialized.Services.DynamicApi.IDynamicApiCache",
        "BiUM.Specialized.Services.DynamicApi.IDynamicApiMemoryCache",
        "BiUM.Specialized.Services.DynamicApi.IDynamicApiEvents"
    };

    private static readonly HashSet<string> _forbiddenTypes = new(StringComparer.Ordinal)
    {
        "System.Environment",
        "System.AppDomain",
        "System.AppContext",
        "System.GC",
        "System.Console",
        "System.Activator",
        "System.IServiceProvider",
        "System.Threading.Thread",
        "System.Threading.ThreadPool",
        "System.Threading.Timer",
        "System.Threading.ExecutionContext",
        "System.Threading.SynchronizationContext",
        "System.Threading.Tasks.Parallel",
        "System.Threading.Tasks.TaskFactory",
        "System.Threading.Tasks.TaskFactory<TResult>",
        "System.Threading.Tasks.TaskScheduler",
        "Microsoft.EntityFrameworkCore.DbContextOptions",
        "Microsoft.EntityFrameworkCore.DbContextOptions<TContext>",
        "Microsoft.EntityFrameworkCore.DbContextOptionsBuilder",
        "Microsoft.EntityFrameworkCore.DbContextOptionsBuilder<TContext>"
    };

    private static readonly HashSet<string> _allowedForbiddenTypeMembers = new(StringComparer.Ordinal)
    {
        "System.Environment.NewLine"
    };

    private static readonly HashSet<string> _forbiddenMembers = new(StringComparer.Ordinal)
    {
        "System.Threading.Tasks.Task.Run",
        "System.Threading.Tasks.Task.Factory",
        "System.Threading.Tasks.Task.Start",
        "System.Threading.Tasks.Task.RunSynchronously",
        "System.Threading.Tasks.Task<TResult>.Factory",
        "System.Delegate.DynamicInvoke",
        "System.Delegate.Method",
        "System.Exception.TargetSite"
    };

    private static readonly HashSet<string> _allowedTypeMembers = new(StringComparer.Ordinal)
    {
        "Name",
        "FullName",
        "Namespace",
        "IsEnum",
        "IsValueType",
        "IsGenericType",
        "IsArray",
        "IsClass",
        "IsInterface",
        "ToString",
        "Equals",
        "GetHashCode",
        "op_Equality",
        "op_Inequality",
        "IsAssignableFrom",
        "IsInstanceOfType"
    };

    private static readonly HashSet<string> _typeInfoTypes = new(StringComparer.Ordinal)
    {
        "System.Type",
        "System.Reflection.MemberInfo",
        "System.Reflection.TypeInfo"
    };

    private static readonly HashSet<string> _forbiddenEfMethods = new(StringComparer.Ordinal)
    {
        "FromSql",
        "FromSqlRaw",
        "FromSqlInterpolated",
        "SqlQuery",
        "SqlQueryRaw",
        "ExecuteSql",
        "ExecuteSqlRaw",
        "ExecuteSqlInterpolated",
        "ExecuteSqlAsync",
        "ExecuteSqlRawAsync",
        "ExecuteSqlInterpolatedAsync",
        "IgnoreQueryFilters",
        "ExecuteUpdate",
        "ExecuteUpdateAsync",
        "ExecuteDelete",
        "ExecuteDeleteAsync",
        "GetDbConnection",
        "GetConnectionString",
        "BeginTransaction",
        "BeginTransactionAsync",
        "UseTransaction",
        "UseTransactionAsync",
        "GetService",
        "GetInfrastructure"
    };

    private static readonly SymbolDisplayFormat _displayFormat = new(
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces,
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters);

    public static DynamicApiSourceGuardResult Analyze(
        SemanticModel semanticModel,
        IReadOnlyList<SyntaxNode> userNodes,
        int userLineOffset)
    {
        var violations = new List<string>();
        var diagnostics = new List<DynamicApiDiagnostic>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var usesCompensatable = false;

        foreach (var root in userNodes)
        {
            foreach (var node in root.DescendantNodesAndSelf())
            {
                var span = node.GetLocation().GetLineSpan();
                var line = span.StartLinePosition.Line - userLineOffset + 1;

                foreach (var reason in InspectNode(semanticModel, node, ref usesCompensatable))
                {
                    var message = $"{reason} (line {line})";

                    if (!seen.Add(message))
                    {
                        continue;
                    }

                    violations.Add(message);
                    diagnostics.Add(new DynamicApiDiagnostic
                    {
                        Severity = DynamicApiDiagnostic.ErrorSeverity,
                        Code = DynamicApiCompiler.ForbiddenApiCode,
                        Message = reason,
                        StartLine = line,
                        StartColumn = span.StartLinePosition.Character + 1,
                        EndLine = Math.Max(line, span.EndLinePosition.Line - userLineOffset + 1),
                        EndColumn = span.EndLinePosition.Character + 1
                    });
                }
            }
        }

        return new DynamicApiSourceGuardResult
        {
            Violations = violations,
            Diagnostics = diagnostics,
            UsesCompensatableEntities = usesCompensatable
        };
    }

    private static IEnumerable<string> InspectNode(SemanticModel semanticModel, SyntaxNode node, ref bool usesCompensatable)
    {
        var reasons = new List<string>();

        switch (node)
        {
            case SimpleNameSyntax or ImplicitObjectCreationExpressionSyntax or ObjectCreationExpressionSyntax:
                {
                    var symbolInfo = semanticModel.GetSymbolInfo(node);
                    var symbol = symbolInfo.Symbol ?? symbolInfo.CandidateSymbols.FirstOrDefault();

                    if (symbol is not null && !IsReceiverOfCheckedMemberAccess(node, symbol))
                    {
                        CheckSymbol(symbol, reasons, ref usesCompensatable);
                    }

                    break;
                }

            case CastExpressionSyntax cast:
                CheckDbContextConversion(semanticModel.GetTypeInfo(cast.Type).Type, reasons);
                break;

            case BinaryExpressionSyntax binary when binary.IsKind(SyntaxKind.AsExpression) || binary.IsKind(SyntaxKind.IsExpression):
                CheckDbContextConversion(semanticModel.GetTypeInfo(binary.Right).Type, reasons);
                break;

            case DeclarationPatternSyntax pattern:
                CheckDbContextConversion(semanticModel.GetTypeInfo(pattern.Type).Type, reasons);
                break;

            case TypePatternSyntax typePattern:
                CheckDbContextConversion(semanticModel.GetTypeInfo(typePattern.Type).Type, reasons);
                break;

            case PointerTypeSyntax or FunctionPointerTypeSyntax or StackAllocArrayCreationExpressionSyntax or FixedStatementSyntax or UnsafeStatementSyntax:
                reasons.Add("unsafe code");
                break;

            case ArrayCreationExpressionSyntax arrayCreation:
                foreach (var size in arrayCreation.Type.RankSpecifiers.SelectMany(r => r.Sizes))
                {
                    CheckAllocationSize(semanticModel, size, reasons);
                }

                break;
        }

        if (node is BaseObjectCreationExpressionSyntax { ArgumentList: { } creationArguments })
        {
            foreach (var argument in creationArguments.Arguments)
            {
                CheckAllocationSize(semanticModel, argument.Expression, reasons);
            }
        }

        if (node is InvocationExpressionSyntax invocation &&
            semanticModel.GetSymbolInfo(invocation).Symbol is IMethodSymbol invoked &&
            invoked.ContainingType is { } invokedType &&
            Display(invokedType.OriginalDefinition) == EnumerableTypeName &&
            invoked.Name is "Repeat" or "Range")
        {
            foreach (var argument in invocation.ArgumentList.Arguments)
            {
                CheckAllocationSize(semanticModel, argument.Expression, reasons);
            }
        }

        if (node is InvocationExpressionSyntax or MemberAccessExpressionSyntax or ElementAccessExpressionSyntax or ObjectCreationExpressionSyntax)
        {
            var operation = semanticModel.GetOperation(node);

            if (operation is not null &&
                operation.Kind is OperationKind.DynamicInvocation or OperationKind.DynamicMemberReference or OperationKind.DynamicIndexerAccess or OperationKind.DynamicObjectCreation)
            {
                reasons.Add("dynamic member access");
            }
        }

        return reasons;
    }

    private static void CheckAllocationSize(SemanticModel semanticModel, ExpressionSyntax expression, List<string> reasons)
    {
        var constant = semanticModel.GetConstantValue(expression);

        if (!constant.HasValue || constant.Value is null)
        {
            return;
        }

        var size = constant.Value switch
        {
            int value => value,
            long value => value,
            uint value => value,
            short value => value,
            _ => (long?)null
        };

        if (size > MaxConstantAllocation)
        {
            reasons.Add($"allocation larger than {MaxConstantAllocation}");
        }
    }

    private static void CheckDbContextConversion(ITypeSymbol? type, List<string> reasons)
    {
        for (var current = type; current is not null; current = current.BaseType)
        {
            if (Display(current.OriginalDefinition) == DbContextTypeName)
            {
                reasons.Add($"cast to {Display(type!)}");

                return;
            }
        }
    }

    private static bool IsReceiverOfCheckedMemberAccess(SyntaxNode node, ISymbol symbol) =>
        symbol is ITypeSymbol &&
        node.Parent is MemberAccessExpressionSyntax memberAccess &&
        memberAccess.Expression == node;

    private static bool IsAllowedTypeInfoMember(ISymbol member) =>
        member.ContainingType is { } containingType &&
        _typeInfoTypes.Contains(Display(containingType.OriginalDefinition)) &&
        _allowedTypeMembers.Contains(member.Name);

    private static void CheckSymbol(ISymbol symbol, List<string> reasons, ref bool usesCompensatable)
    {
        if (symbol is not ITypeSymbol && IsAllowedTypeInfoMember(symbol.OriginalDefinition))
        {
            return;
        }

        switch (symbol)
        {
            case ITypeSymbol type:
                CheckType(type, reasons, ref usesCompensatable);
                break;

            case IMethodSymbol method:
                {
                    var original = (method.ReducedFrom ?? method).OriginalDefinition;

                    CheckMember(original, reasons);
                    CheckRegexTimeout(original, reasons);
                    CheckType(method.ContainingType, reasons, ref usesCompensatable, original.Name);
                    CheckType(method.ReturnType, reasons, ref usesCompensatable);

                    foreach (var typeArgument in method.TypeArguments)
                    {
                        CheckType(typeArgument, reasons, ref usesCompensatable);
                    }

                    break;
                }

            case IPropertySymbol property:
                CheckMember(property.OriginalDefinition, reasons);
                CheckType(property.ContainingType, reasons, ref usesCompensatable, property.Name);
                CheckType(property.Type, reasons, ref usesCompensatable);
                break;

            case IFieldSymbol field:
                CheckMember(field.OriginalDefinition, reasons);
                CheckType(field.ContainingType, reasons, ref usesCompensatable, field.Name);
                CheckType(field.Type, reasons, ref usesCompensatable);
                break;

            case IEventSymbol eventSymbol:
                CheckType(eventSymbol.ContainingType, reasons, ref usesCompensatable, eventSymbol.Name);
                break;
        }
    }

    private static void CheckRegexTimeout(IMethodSymbol method, List<string> reasons)
    {
        if (method.ContainingType is null || Display(method.ContainingType.OriginalDefinition) != RegexTypeName)
        {
            return;
        }

        if (!method.IsStatic && method.MethodKind != MethodKind.Constructor)
        {
            return;
        }

        if (_regexMembersWithoutTimeout.Contains(method.Name))
        {
            return;
        }

        if (method.Parameters.Any(p => Display(p.Type) == TimeSpanTypeName))
        {
            return;
        }

        reasons.Add($"{RegexTypeName}.{(method.MethodKind == MethodKind.Constructor ? "ctor" : method.Name)} without a match timeout");
    }

    private static void CheckMember(ISymbol member, List<string> reasons)
    {
        var containingType = member.ContainingType;

        if (containingType is null)
        {
            return;
        }

        var memberName = $"{Display(containingType.OriginalDefinition)}.{member.Name}";

        if (_forbiddenMembers.Contains(memberName))
        {
            reasons.Add(memberName);

            return;
        }

        if (member is IMethodSymbol &&
            _forbiddenEfMethods.Contains(member.Name) &&
            IsInNamespace(containingType, "Microsoft.EntityFrameworkCore"))
        {
            reasons.Add(memberName);

            return;
        }

        if (Display(containingType.OriginalDefinition) == "System.Type" && !_allowedTypeMembers.Contains(member.Name))
        {
            reasons.Add(memberName);
        }
    }

    private static void CheckType(ITypeSymbol? type, List<string> reasons, ref bool usesCompensatable, string? memberName = null)
    {
        if (type is null)
        {
            return;
        }

        switch (type)
        {
            case IArrayTypeSymbol array:
                CheckType(array.ElementType, reasons, ref usesCompensatable);
                return;

            case IPointerTypeSymbol or IFunctionPointerTypeSymbol:
                reasons.Add("unsafe code");
                return;

            case ITypeParameterSymbol or IDynamicTypeSymbol or IErrorTypeSymbol:
                return;
        }

        if (type is not INamedTypeSymbol named)
        {
            return;
        }

        foreach (var typeArgument in named.TypeArguments)
        {
            CheckType(typeArgument, reasons, ref usesCompensatable);
        }

        if (named.IsTupleType)
        {
            return;
        }

        if (named.AllInterfaces.Any(i => Display(i) == CompensatableEntityInterface))
        {
            usesCompensatable = true;
        }

        var name = Display(named.OriginalDefinition);

        if (_allowedTypes.Contains(name))
        {
            return;
        }

        if (_forbiddenTypes.Contains(name))
        {
            if (memberName is not null && _allowedForbiddenTypeMembers.Contains($"{name}.{memberName}"))
            {
                return;
            }

            reasons.Add(name);

            return;
        }

        if (IsPlatformTable(named))
        {
            reasons.Add(name);

            return;
        }

        foreach (var forbiddenNamespace in _forbiddenNamespaces)
        {
            if (IsInNamespace(named, forbiddenNamespace))
            {
                reasons.Add(name);

                return;
            }
        }
    }

    private static bool IsPlatformTable(INamedTypeSymbol type) =>
        IsInNamespace(type, "BiUM.Infrastructure.Common.Models") &&
        type.Name.StartsWith("Domain", StringComparison.Ordinal);

    private static bool IsInNamespace(ITypeSymbol type, string namespaceName)
    {
        var containingNamespace = type.ContainingNamespace?.ToDisplayString() ?? string.Empty;

        return containingNamespace == namespaceName ||
               containingNamespace.StartsWith(namespaceName + ".", StringComparison.Ordinal);
    }

    private static string Display(ISymbol symbol) => symbol.ToDisplayString(_displayFormat);
}