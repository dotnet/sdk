// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Immutable;
using System.Composition;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Microsoft.DotNet.Cli.Analyzers;

/// <summary>Uses an existing unambiguous provider without changing service plumbing.</summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(UseEnvironmentProviderCodeFixProvider)), Shared]
public sealed class UseEnvironmentProviderCodeFixProvider : CodeFixProvider
{
    public override ImmutableArray<string> FixableDiagnosticIds => [UseEnvironmentProviderAnalyzer.DiagnosticId];

    // Applying a fix can affect the receiver choices for later diagnostics.
    public override FixAllProvider? GetFixAllProvider() => null;

    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        SyntaxNode? root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        SemanticModel? model = await context.Document.GetSemanticModelAsync(context.CancellationToken).ConfigureAwait(false);
        InvocationExpressionSyntax? invocation = root?.FindNode(context.Span)
            .FirstAncestorOrSelf<InvocationExpressionSyntax>();
        if (root is null || model is null || invocation is null ||
            model.Compilation.GetTypeByMetadataName("Microsoft.DotNet.Cli.Utils.IEnvironmentProvider") is not { } provider)
        {
            return;
        }

        ExpressionSyntax? receiver = null;
        foreach (ISymbol candidate in model.LookupSymbols(invocation.SpanStart))
        {
            ITypeSymbol? type = candidate switch
            {
                IParameterSymbol parameter => parameter.Type,
                ILocalSymbol local => local.Type,
                // Properties could have side effects or return a different provider on each access.
                IFieldSymbol { IsReadOnly: true, IsStatic: false } field => field.Type,
                _ => null
            };
            if (type is not INamedTypeSymbol named ||
                !(SymbolEqualityComparer.Default.Equals(named, provider) ||
                  named.AllInterfaces.Contains(provider, SymbolEqualityComparer.Default)))
            {
                continue;
            }

            ExpressionSyntax expression = SyntaxFactory.ParseExpression("@" + candidate.Name);
            // Locals must be definitely assigned; nullable flow is checked in the changed
            // document because speculative binding does not perform flow analysis.
            if (!SymbolEqualityComparer.Default.Equals(
                    model.GetSpeculativeSymbolInfo(invocation.SpanStart, expression, SpeculativeBindingOption.BindAsExpression).Symbol,
                    candidate) ||
                (candidate is ILocalSymbol localSymbol &&
                    model.AnalyzeDataFlow(invocation)?.DefinitelyAssignedOnEntry.Contains(localSymbol) != true))
            {
                continue;
            }

            // Bind through the interface to support explicit implementations and avoid
            // a concrete type's hidden or incompatible GetEnvironmentVariable overload.
            SyntaxAnnotation receiverAnnotation = new();
            TypeSyntax interfaceType = SyntaxFactory.ParseTypeName("global::Microsoft.DotNet.Cli.Utils.IEnvironmentProvider");
            if (invocation.Expression is MemberAccessExpressionSyntax originalAccess)
            {
                interfaceType = interfaceType.WithLeadingTrivia(originalAccess.Expression.DescendantTrivia()
                    .Where(trivia => originalAccess.Expression.Span.Contains(trivia.Span)));
            }

            ExpressionSyntax interfaceReceiver = SyntaxFactory.ParenthesizedExpression(
                SyntaxFactory.CastExpression(
                    interfaceType,
                    expression.WithAdditionalAnnotations(receiverAnnotation)));
            ExpressionSyntax replacement = invocation.Expression is MemberAccessExpressionSyntax access
                ? access.WithExpression(interfaceReceiver.WithTriviaFrom(access.Expression))
                : SyntaxFactory.MemberAccessExpression(SyntaxKind.SimpleMemberAccessExpression,
                    interfaceReceiver, SyntaxFactory.IdentifierName("GetEnvironmentVariable"));
            SyntaxAnnotation invocationAnnotation = new();
            SyntaxNode changedRoot = root.ReplaceNode(invocation,
                invocation.WithExpression(replacement.WithTriviaFrom(invocation.Expression))
                    .WithAdditionalAnnotations(invocationAnnotation));
            Document changedDocument = context.Document.WithSyntaxRoot(changedRoot);
            SemanticModel changedModel = (await changedDocument.GetSemanticModelAsync(context.CancellationToken).ConfigureAwait(false))!;
            changedRoot = await changedModel.SyntaxTree.GetRootAsync(context.CancellationToken).ConfigureAwait(false);
            SyntaxNode changedReceiver = changedRoot.GetAnnotatedNodes(receiverAnnotation).Single();
            SyntaxNode changedInvocation = changedRoot.GetAnnotatedNodes(invocationAnnotation).Single();
            if (changedModel.GetTypeInfo(changedReceiver, context.CancellationToken).Nullability.FlowState != NullableFlowState.NotNull ||
                changedModel.GetSymbolInfo(changedInvocation, context.CancellationToken).Symbol is not IMethodSymbol method ||
                !SymbolEqualityComparer.Default.Equals(method.ContainingType,
                    changedModel.Compilation.GetTypeByMetadataName("Microsoft.DotNet.Cli.Utils.IEnvironmentProvider")) ||
                changedModel.GetDiagnostics(changedInvocation.Span, context.CancellationToken)
                    .Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error))
            {
                continue;
            }

            if (receiver is not null)
            {
                return;
            }

            receiver = replacement;
        }

        if (receiver is null)
        {
            return;
        }

        ExpressionSyntax fixedExpression = receiver.WithTriviaFrom(invocation.Expression);
        context.RegisterCodeFix(
            CodeAction.Create("Use existing IEnvironmentProvider",
                cancellationToken => ReplaceAsync(context.Document, invocation, fixedExpression, cancellationToken),
                equivalenceKey: UseEnvironmentProviderAnalyzer.DiagnosticId),
            context.Diagnostics);
    }

    private static async Task<Document> ReplaceAsync(
        Document document, InvocationExpressionSyntax invocation, ExpressionSyntax expression, CancellationToken cancellationToken)
    {
        SyntaxNode root = (await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false))!;
        return document.WithSyntaxRoot(root.ReplaceNode(invocation.Expression, expression));
    }
}
