using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System;
using System.Linq;

namespace BiUM.Specialized.Services.DynamicApi;

public sealed class DynamicApiCancellationRewriter : CSharpSyntaxRewriter
{
    public const string TokenName = "__dynamicApiCancellationToken";

    private const string ExpressionTypeName = "System.Linq.Expressions.Expression<TDelegate>";

    private readonly SemanticModel? _semanticModel;

    public DynamicApiCancellationRewriter()
    {
    }

    public DynamicApiCancellationRewriter(SemanticModel semanticModel)
    {
        _semanticModel = semanticModel;
    }

    private static StatementSyntax CreateCheck() =>
        SyntaxFactory.ParseStatement($"{TokenName}.ThrowIfCancellationRequested();");

    private static StatementSyntax CreateStackCheck() =>
        SyntaxFactory.ParseStatement("global::System.Runtime.CompilerServices.RuntimeHelpers.EnsureSufficientExecutionStack();");

    public override SyntaxNode? VisitWhileStatement(WhileStatementSyntax node)
    {
        var visited = (WhileStatementSyntax)base.VisitWhileStatement(node)!;

        return visited.WithStatement(Guard(visited.Statement));
    }

    public override SyntaxNode? VisitDoStatement(DoStatementSyntax node)
    {
        var visited = (DoStatementSyntax)base.VisitDoStatement(node)!;

        return visited.WithStatement(Guard(visited.Statement));
    }

    public override SyntaxNode? VisitForStatement(ForStatementSyntax node)
    {
        var visited = (ForStatementSyntax)base.VisitForStatement(node)!;

        return visited.WithStatement(Guard(visited.Statement));
    }

    public override SyntaxNode? VisitForEachStatement(ForEachStatementSyntax node)
    {
        var visited = (ForEachStatementSyntax)base.VisitForEachStatement(node)!;

        return visited.WithStatement(Guard(visited.Statement));
    }

    public override SyntaxNode? VisitForEachVariableStatement(ForEachVariableStatementSyntax node)
    {
        var visited = (ForEachVariableStatementSyntax)base.VisitForEachVariableStatement(node)!;

        return visited.WithStatement(Guard(visited.Statement));
    }

    public override SyntaxNode? VisitLabeledStatement(LabeledStatementSyntax node)
    {
        var visited = (LabeledStatementSyntax)base.VisitLabeledStatement(node)!;

        return visited.WithStatement(SyntaxFactory.Block(CreateCheck(), visited.Statement));
    }

    public override SyntaxNode? VisitLocalFunctionStatement(LocalFunctionStatementSyntax node)
    {
        var visited = (LocalFunctionStatementSyntax)base.VisitLocalFunctionStatement(node)!;
        visited = visited.WithModifiers(RemoveStatic(visited.Modifiers));

        if (visited.Body is not null)
        {
            return visited.WithBody(visited.Body.WithStatements(visited.Body.Statements.InsertRange(0, [CreateStackCheck(), CreateCheck()])));
        }

        if (visited.ExpressionBody is not null)
        {
            var isAsync = visited.Modifiers.Any(SyntaxKind.AsyncKeyword);
            var body = ToBlock(visited.ExpressionBody.Expression, visited.ReturnType, isAsync);

            return visited
                .WithExpressionBody(null)
                .WithSemicolonToken(default)
                .WithBody(body);
        }

        return visited;
    }

    public override SyntaxNode? VisitParenthesizedLambdaExpression(ParenthesizedLambdaExpressionSyntax node)
    {
        var blockBody = CreateDelegateBlock(node, node.ExpressionBody);
        var visited = (ParenthesizedLambdaExpressionSyntax)base.VisitParenthesizedLambdaExpression(node)!;
        visited = visited.WithModifiers(RemoveStatic(visited.Modifiers));

        if (visited.Block is not null)
        {
            return visited.WithBlock(visited.Block.WithStatements(visited.Block.Statements.InsertRange(0, [CreateStackCheck(), CreateCheck()])));
        }

        return blockBody is null || visited.ExpressionBody is null
            ? visited
            : visited.WithExpressionBody(null).WithBlock(blockBody(visited.ExpressionBody));
    }

    public override SyntaxNode? VisitSimpleLambdaExpression(SimpleLambdaExpressionSyntax node)
    {
        var blockBody = CreateDelegateBlock(node, node.ExpressionBody);
        var visited = (SimpleLambdaExpressionSyntax)base.VisitSimpleLambdaExpression(node)!;
        visited = visited.WithModifiers(RemoveStatic(visited.Modifiers));

        if (visited.Block is not null)
        {
            return visited.WithBlock(visited.Block.WithStatements(visited.Block.Statements.InsertRange(0, [CreateStackCheck(), CreateCheck()])));
        }

        return blockBody is null || visited.ExpressionBody is null
            ? visited
            : visited.WithExpressionBody(null).WithBlock(blockBody(visited.ExpressionBody));
    }

    public override SyntaxNode? VisitAnonymousMethodExpression(AnonymousMethodExpressionSyntax node)
    {
        var visited = (AnonymousMethodExpressionSyntax)base.VisitAnonymousMethodExpression(node)!;
        visited = visited.WithModifiers(RemoveStatic(visited.Modifiers));

        return visited.WithBlock(visited.Block.WithStatements(visited.Block.Statements.InsertRange(0, [CreateStackCheck(), CreateCheck()])));
    }

    private Func<ExpressionSyntax, BlockSyntax>? CreateDelegateBlock(LambdaExpressionSyntax node, ExpressionSyntax? expressionBody)
    {
        if (_semanticModel is null || expressionBody is null)
        {
            return null;
        }

        if (_semanticModel.GetTypeInfo(node).ConvertedType is not INamedTypeSymbol convertedType ||
            IsExpressionTree(convertedType) ||
            convertedType.DelegateInvokeMethod is not { } invoke)
        {
            return null;
        }

        foreach (var ancestor in node.Ancestors().OfType<LambdaExpressionSyntax>())
        {
            if (_semanticModel.GetTypeInfo(ancestor).ConvertedType is INamedTypeSymbol ancestorType && IsExpressionTree(ancestorType))
            {
                return null;
            }
        }

        var isAsync = node.AsyncKeyword.IsKind(SyntaxKind.AsyncKeyword);
        var returnsValue = isAsync
            ? invoke.ReturnType is INamedTypeSymbol { IsGenericType: true }
            : !invoke.ReturnsVoid;

        return expression => SyntaxFactory.Block(CreateStackCheck(), CreateCheck(), ToStatement(expression, returnsValue));
    }

    private static bool IsExpressionTree(INamedTypeSymbol type) =>
        type.OriginalDefinition.ToDisplayString() == ExpressionTypeName;

    private static StatementSyntax ToStatement(ExpressionSyntax expression, bool returnsValue)
    {
        if (expression is ThrowExpressionSyntax throwExpression)
        {
            return SyntaxFactory.ThrowStatement(throwExpression.Expression);
        }

        return returnsValue
            ? SyntaxFactory.ReturnStatement(expression)
            : SyntaxFactory.ExpressionStatement(expression);
    }

    private static BlockSyntax ToBlock(ExpressionSyntax expression, TypeSyntax returnType, bool isAsync)
    {
        var isVoid = returnType is PredefinedTypeSyntax predefined && predefined.Keyword.IsKind(SyntaxKind.VoidKeyword);
        var isTask = returnType is IdentifierNameSyntax { Identifier.Text: "Task" or "ValueTask" } or QualifiedNameSyntax { Right: IdentifierNameSyntax { Identifier.Text: "Task" or "ValueTask" } };
        var final = ToStatement(expression, !(isVoid || isAsync && isTask));

        return SyntaxFactory.Block(CreateStackCheck(), CreateCheck(), final);
    }

    private static StatementSyntax Guard(StatementSyntax statement)
    {
        if (statement is BlockSyntax block)
        {
            return block.WithStatements(block.Statements.Insert(0, CreateCheck()));
        }

        return SyntaxFactory.Block(CreateCheck(), statement);
    }

    private static SyntaxTokenList RemoveStatic(SyntaxTokenList modifiers)
    {
        var result = modifiers;

        foreach (var modifier in modifiers)
        {
            if (modifier.IsKind(SyntaxKind.StaticKeyword))
            {
                result = result.Remove(modifier);
            }
        }

        return result;
    }
}