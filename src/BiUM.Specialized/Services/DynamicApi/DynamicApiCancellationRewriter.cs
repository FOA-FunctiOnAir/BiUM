using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace BiUM.Specialized.Services.DynamicApi;

public sealed class DynamicApiCancellationRewriter : CSharpSyntaxRewriter
{
    public const string TokenName = "__dynamicApiCancellationToken";

    private static StatementSyntax CreateCheck() =>
        SyntaxFactory.ParseStatement($"{TokenName}.ThrowIfCancellationRequested();");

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
            return visited.WithBody(visited.Body.WithStatements(visited.Body.Statements.Insert(0, CreateCheck())));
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
        var visited = (ParenthesizedLambdaExpressionSyntax)base.VisitParenthesizedLambdaExpression(node)!;
        visited = visited.WithModifiers(RemoveStatic(visited.Modifiers));

        return visited.Block is null
            ? visited
            : visited.WithBlock(visited.Block.WithStatements(visited.Block.Statements.Insert(0, CreateCheck())));
    }

    public override SyntaxNode? VisitSimpleLambdaExpression(SimpleLambdaExpressionSyntax node)
    {
        var visited = (SimpleLambdaExpressionSyntax)base.VisitSimpleLambdaExpression(node)!;
        visited = visited.WithModifiers(RemoveStatic(visited.Modifiers));

        return visited.Block is null
            ? visited
            : visited.WithBlock(visited.Block.WithStatements(visited.Block.Statements.Insert(0, CreateCheck())));
    }

    public override SyntaxNode? VisitAnonymousMethodExpression(AnonymousMethodExpressionSyntax node)
    {
        var visited = (AnonymousMethodExpressionSyntax)base.VisitAnonymousMethodExpression(node)!;
        visited = visited.WithModifiers(RemoveStatic(visited.Modifiers));

        return visited.WithBlock(visited.Block.WithStatements(visited.Block.Statements.Insert(0, CreateCheck())));
    }

    private static BlockSyntax ToBlock(ExpressionSyntax expression, TypeSyntax returnType, bool isAsync)
    {
        var isVoid = returnType is PredefinedTypeSyntax predefined && predefined.Keyword.IsKind(SyntaxKind.VoidKeyword);
        var isTask = returnType is IdentifierNameSyntax { Identifier.Text: "Task" or "ValueTask" } or QualifiedNameSyntax { Right: IdentifierNameSyntax { Identifier.Text: "Task" or "ValueTask" } };
        StatementSyntax final = isVoid || isAsync && isTask
            ? SyntaxFactory.ExpressionStatement(expression)
            : SyntaxFactory.ReturnStatement(expression);

        return SyntaxFactory.Block(CreateCheck(), final);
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