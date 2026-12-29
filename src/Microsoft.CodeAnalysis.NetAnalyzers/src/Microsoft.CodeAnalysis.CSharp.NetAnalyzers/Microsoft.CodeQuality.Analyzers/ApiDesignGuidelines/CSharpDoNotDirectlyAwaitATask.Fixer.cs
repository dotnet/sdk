// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.Composition;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Editing;
using Microsoft.CodeAnalysis.Formatting;
using Microsoft.CodeQuality.Analyzers.ApiDesignGuidelines;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace Microsoft.CodeQuality.CSharp.Analyzers.ApiDesignGuidelines;

[ExportCodeFixProvider(LanguageNames.CSharp), Shared]
public sealed class CSharpDoNotDirectlyAwaitATaskFixer : DoNotDirectlyAwaitATaskFixer
{
    protected override bool CanFixUsingDeclaration(SemanticModel model, SyntaxGenerator generator, SyntaxNode expression, CancellationToken cancellationToken)
        => GetDeclarator(expression) is { } declarator &&
            model.GetDeclaredSymbol(declarator, cancellationToken) is ILocalSymbol { Type: var type } &&
            // Disposing a boxed copy is equivalent only when the copy cannot diverge from the local.
            (type.IsReferenceType || type is { IsValueType: true, IsReadOnly: true }) &&
            UsesInterfaceDisposal(model, generator, IdentifierName(declarator.Identifier.WithoutTrivia()), type, declarator.Span.End);

    private static VariableDeclaratorSyntax? GetDeclarator(SyntaxNode expression)
        => expression.Parent is EqualsValueClauseSyntax { Parent: VariableDeclaratorSyntax
        {
            Parent: VariableDeclarationSyntax { Variables.Count: 1, Parent: var owner },
        } declarator } &&
        owner is UsingStatementSyntax or LocalDeclarationStatementSyntax { Parent: BlockSyntax or GlobalStatementSyntax }
            ? declarator
            : null;

    protected override void FixUsingDeclaration(DocumentEditor editor, SyntaxNode expression, bool argument)
    {
        var declarator = GetDeclarator(expression)!;
        var owner = declarator.Parent!.Parent!;
        var name = IdentifierName(declarator.Identifier.WithoutTrivia());
        var position = declarator.Span.End;
        var configured = (ExpressionSyntax)CreateConfigureAwaitInvocation(
            editor.SemanticModel, editor.Generator, name, position, isUsingExpression: true, argument);

        if (owner is UsingStatementSyntax)
        {
            editor.ReplaceNode(owner, (current, _) =>
            {
                var usingStatement = (UsingStatementSyntax)current;
                var local = LocalDeclarationStatement(usingStatement.Declaration!);
                var configureDisposal = usingStatement.WithDeclaration(null).WithExpression(configured);

                // Keep the original variable scoped to this using statement and its body.
                return Block(local, configureDisposal.WithoutLeadingTrivia().WithoutTrailingTrivia())
                    .WithTriviaFrom(usingStatement)
                    .WithAdditionalAnnotations(Formatter.Annotation);
            });
        }
        else
        {
            var usingDeclaration = (LocalDeclarationStatementSyntax)owner;
            var globalStatement = usingDeclaration.Parent as GlobalStatementSyntax;
            var configuredName = GetConfiguredLocalName(editor, owner, declarator.Identifier.ValueText);
            var configureDisposal = LocalDeclarationStatement(
                VariableDeclaration(IdentifierName("var"),
                    SingletonSeparatedList(VariableDeclarator(configuredName).WithInitializer(EqualsValueClause(configured)))))
                .WithAwaitKeyword(Token(SyntaxKind.AwaitKeyword))
                .WithUsingKeyword(Token(SyntaxKind.UsingKeyword))
                .WithAdditionalAnnotations(Formatter.Annotation);

            editor.InsertAfter(globalStatement ?? (SyntaxNode)usingDeclaration,
                globalStatement != null ? GlobalStatement(configureDisposal) : configureDisposal);
            editor.ReplaceNode(usingDeclaration, (current, _) =>
            {
                var declaration = (LocalDeclarationStatementSyntax)current;
                var trivia = declaration.AwaitKeyword.LeadingTrivia
                    .AddRange(declaration.AwaitKeyword.TrailingTrivia)
                    .AddRange(declaration.UsingKeyword.LeadingTrivia)
                    .AddRange(declaration.UsingKeyword.TrailingTrivia)
                    .AddRange(declaration.Declaration.GetLeadingTrivia());
                return declaration.WithAwaitKeyword(default).WithUsingKeyword(default)
                    .WithLeadingTrivia(trivia)
                    .WithAdditionalAnnotations(Formatter.Annotation);
            });
        }
    }

    private static string GetConfiguredLocalName(DocumentEditor editor, SyntaxNode owner, string resourceName)
    {
        var scope = owner.Ancestors().FirstOrDefault(n => n is MemberDeclarationSyntax and not GlobalStatementSyntax)
            ?? editor.OriginalRoot;
        var usedNames = new HashSet<string>(scope.DescendantTokens().Where(t => t.IsKind(SyntaxKind.IdentifierToken)).Select(t => t.ValueText));
        var name = resourceName + "Configured";
        while (usedNames.Contains(name) || !editor.SemanticModel.LookupSymbols(owner.SpanStart, name: name).IsEmpty)
        {
            name += "_";
        }

        return name;
    }
}
