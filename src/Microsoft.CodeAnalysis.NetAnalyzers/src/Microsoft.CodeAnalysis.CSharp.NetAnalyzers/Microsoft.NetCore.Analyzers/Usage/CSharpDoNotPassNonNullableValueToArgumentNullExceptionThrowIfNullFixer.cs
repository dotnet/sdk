// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Composition;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Editing;
using Microsoft.NetCore.Analyzers.Usage;

namespace Microsoft.NetCore.CSharp.Analyzers.Usage
{
    [ExportCodeFixProvider(LanguageNames.CSharp), Shared]
    public sealed class CSharpDoNotPassNonNullableValueToArgumentNullExceptionThrowIfNullFixer : DoNotPassNonNullableValueToArgumentNullExceptionThrowIfNullFixer<InvocationExpressionSyntax>
    {
        // The call is either a statement of its own or the whole expression body of a member or local function. Both
        // fixes take that code out, and a directive on it would go with it. For an expression body that code is the
        // arrow clause and the semicolon that closes the declaration, because a block replaces both.
        protected override bool CanRewrite(SyntaxNode statement) => statement switch
        {
            ExpressionStatementSyntax => !statement.ContainsDirectives,
            ArrowExpressionClauseSyntax { Parent: SyntaxNode declaration } => !statement.ContainsDirectives && !declaration.GetLastToken().ContainsDirectives,
            _ => false,
        };

        protected override void ReplaceStatement(SyntaxNode statement, SyntaxNode? replacement, SyntaxEditor editor)
        {
            // An expression body cannot be removed, and a statement cannot take its place: the declaration would be
            // left without a valid body. It gets a block body instead, which holds the replacement when there is one.
            if (statement is ArrowExpressionClauseSyntax { Parent: SyntaxNode declaration })
            {
                SyntaxNode[] statements = replacement is null ? Array.Empty<SyntaxNode>() : new[] { replacement };
                editor.ReplaceNode(declaration, (currentDeclaration, generator) => generator.WithStatements(currentDeclaration, statements));
            }
            else
            {
                base.ReplaceStatement(statement, replacement, editor);
            }
        }
    }
}