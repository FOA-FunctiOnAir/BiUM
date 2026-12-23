using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System;
using System.Collections.Generic;
using System.Linq;

namespace BiUM.Specialized.Services.DynamicApi;

public static class DynamicApiSourcePreValidator
{
    public const string StructureCode = "dynamic_api_source_structure";

    private const string WrapperPrefix = "{\n";
    private const string WrapperSuffix = "\n}";
    private const int WrapperLineOffset = 1;

    private static readonly CSharpParseOptions _parseOptions = new(LanguageVersion.Latest);

    private static readonly HashSet<SyntaxKind> _forbiddenKeywords =
    [
        SyntaxKind.ArgListKeyword,
        SyntaxKind.MakeRefKeyword,
        SyntaxKind.RefTypeKeyword,
        SyntaxKind.RefValueKeyword
    ];

    public static IReadOnlyList<DynamicApiDiagnostic> Validate(string userSource, IReadOnlyCollection<string>? allowedReservedIdentifiers = null)
    {
        var diagnostics = new List<DynamicApiDiagnostic>();
        var text = WrapperPrefix + (userSource ?? string.Empty) + WrapperSuffix;
        var statement = SyntaxFactory.ParseStatement(text, 0, _parseOptions, consumeFullText: true);

        foreach (var parseError in statement.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error))
        {
            diagnostics.Add(Create(parseError.Id, parseError.GetMessage(), parseError.Location.GetLineSpan()));
        }

        if (diagnostics.Count > 0)
        {
            return diagnostics;
        }

        if (statement is not BlockSyntax block || block.FullSpan.Length != text.Length || block.CloseBraceToken.SpanStart != text.Length - 1)
        {
            diagnostics.Add(new DynamicApiDiagnostic
            {
                Severity = DynamicApiDiagnostic.ErrorSeverity,
                Code = StructureCode,
                Message = "The source must be a method body; unbalanced braces are not allowed."
            });

            return diagnostics;
        }

        foreach (var trivia in block.DescendantTrivia(descendIntoTrivia: true).Where(t => t.IsDirective))
        {
            diagnostics.Add(Create(StructureCode, "Preprocessor directives are not allowed.", trivia.GetLocation().GetLineSpan()));
        }

        foreach (var token in block.DescendantTokens(descendIntoTrivia: true))
        {
            if (_forbiddenKeywords.Contains(token.Kind()))
            {
                diagnostics.Add(Create(StructureCode, $"'{token.Text}' is not allowed.", token.GetLocation().GetLineSpan()));

                continue;
            }

            if (token.IsKind(SyntaxKind.IdentifierToken) &&
                token.ValueText.StartsWith("__", StringComparison.Ordinal) &&
                allowedReservedIdentifiers?.Contains(token.ValueText) != true)
            {
                diagnostics.Add(Create(StructureCode, $"Identifiers starting with '__' are reserved: {token.ValueText}.", token.GetLocation().GetLineSpan()));
            }
        }

        foreach (var node in block.DescendantNodes())
        {
            switch (node)
            {
                case AttributeListSyntax:
                    diagnostics.Add(Create(StructureCode, "Attributes are not allowed.", node.GetLocation().GetLineSpan()));
                    break;

                case LocalFunctionStatementSyntax localFunction when localFunction.Modifiers.Any(SyntaxKind.ExternKeyword):
                    diagnostics.Add(Create(StructureCode, "Extern local functions are not allowed.", node.GetLocation().GetLineSpan()));
                    break;

                case BaseTypeDeclarationSyntax or DelegateDeclarationSyntax or ExternAliasDirectiveSyntax or UsingDirectiveSyntax:
                    diagnostics.Add(Create(StructureCode, "Type, delegate and using declarations are not allowed.", node.GetLocation().GetLineSpan()));
                    break;
            }
        }

        return diagnostics;
    }

    private static DynamicApiDiagnostic Create(string code, string message, FileLinePositionSpan span) =>
        new()
        {
            Severity = DynamicApiDiagnostic.ErrorSeverity,
            Code = code,
            Message = message,
            StartLine = Math.Max(1, span.StartLinePosition.Line - WrapperLineOffset + 1),
            StartColumn = span.StartLinePosition.Character + 1,
            EndLine = Math.Max(1, span.EndLinePosition.Line - WrapperLineOffset + 1),
            EndColumn = span.EndLinePosition.Character + 1
        };
}