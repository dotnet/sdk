// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Immutable;
using System.Composition;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Analyzer.Utilities;
using Analyzer.Utilities.Extensions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.Editing;
using Microsoft.CodeAnalysis.Operations;
using Microsoft.CodeAnalysis.Simplification;

namespace Microsoft.CodeQuality.Analyzers.ApiDesignGuidelines
{
    using static MicrosoftCodeQualityAnalyzersResources;

    /// <summary>
    /// CA2007: Do not directly await a Task in libraries.
    ///     1. Append ConfigureAwait(false) to the task.
    ///     2. Append ConfigureAwait(true) to the task.
    /// </summary>
    [ExportCodeFixProvider(LanguageNames.CSharp, LanguageNames.VisualBasic), Shared]
    public sealed class DoNotDirectlyAwaitATaskFixer : CodeFixProvider
    {
        public sealed override ImmutableArray<string> FixableDiagnosticIds { get; } = ImmutableArray.Create(DoNotDirectlyAwaitATaskAnalyzer.RuleId);

        public sealed override async Task RegisterCodeFixesAsync(CodeFixContext context)
        {
            SyntaxNode root = await context.Document.GetRequiredSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
            SyntaxNode expression = root.FindNode(context.Span);

            if (expression != null)
            {
                bool isUsingExpression = context.Diagnostics[0].Properties.ContainsKey(DoNotDirectlyAwaitATaskAnalyzer.UsingExpressionProperty);
                if (isUsingExpression)
                {
                    SemanticModel semanticModel = await context.Document.GetRequiredSemanticModelAsync(context.CancellationToken).ConfigureAwait(false);
                    if (!CanConfigureUsingExpression(semanticModel, expression, context.CancellationToken))
                    {
                        return;
                    }
                }

                string title = MicrosoftCodeQualityAnalyzersResources.AppendConfigureAwaitFalse;
                context.RegisterCodeFix(
                    CodeAction.Create(title,
                        async ct => await GetFixAsync(context.Document, expression, isUsingExpression, argument: false, cancellationToken: ct).ConfigureAwait(false),
                        equivalenceKey: nameof(AppendConfigureAwaitFalse)),
                    context.Diagnostics);

                title = MicrosoftCodeQualityAnalyzersResources.AppendConfigureAwaitTrue;
                context.RegisterCodeFix(
                    CodeAction.Create(title,
                        async ct => await GetFixAsync(context.Document, expression, isUsingExpression, argument: true, cancellationToken: ct).ConfigureAwait(false),
                        equivalenceKey: nameof(AppendConfigureAwaitTrue)),
                    context.Diagnostics);
            }
        }

        // await using skips null resources, but ConfiguredAsyncDisposable wraps null and tries to dispose it.
        private static bool CanConfigureUsingExpression(SemanticModel semanticModel, SyntaxNode expression, CancellationToken cancellationToken)
            => semanticModel.GetOperation(expression, cancellationToken) is { } operation &&
                !CanBeNullByConstruction(operation) &&
                semanticModel.GetTypeInfo(expression, cancellationToken).Nullability.FlowState != NullableFlowState.MaybeNull;

        private static bool CanBeNullByConstruction(IOperation? operation)
            => operation?.Type.IsNullableValueType() == true || operation switch
            {
                { ConstantValue: { HasValue: true, Value: null } } or
                IConversionOperation { IsTryCast: true } or IConditionalAccessOperation => true,
                IConversionOperation { Conversion.IsUserDefined: false } conversion => CanBeNullByConstruction(conversion.Operand),
                IParenthesizedOperation parenthesized => CanBeNullByConstruction(parenthesized.Operand),
                IConditionalOperation conditional => CanBeNullByConstruction(conditional.WhenTrue) || CanBeNullByConstruction(conditional.WhenFalse),
                ICoalesceOperation coalesce => CanBeNullByConstruction(coalesce.WhenNull),
                _ => false,
            };

        private static async Task<Document> GetFixAsync(Document document, SyntaxNode expression, bool isUsingExpression, bool argument, CancellationToken cancellationToken)
        {
            // Rewrite the expression to include a .ConfigureAwait() after it. We reattach trailing trivia to the end.
            // This is especially important for VB, as the end-of-line may be in the trivia
            DocumentEditor editor = await DocumentEditor.CreateAsync(document, cancellationToken).ConfigureAwait(false);
            FixDiagnostic(editor, expression, isUsingExpression, argument);
            return editor.GetChangedDocument();
        }

        private static void FixDiagnostic(DocumentEditor editor, SyntaxNode expression, bool isUsingExpression, bool argument)
        {
            int position = expression.SpanStart;
            editor.ReplaceNode(
                expression,
                (expression, generator) =>
                {
                    var receiver = expression.WithoutTrailingTrivia();
                    SyntaxNode memberAccess = generator.MemberAccessExpression(receiver, "ConfigureAwait");
                    SyntaxNode argumentLiteral = argument ? generator.TrueLiteralExpression() : generator.FalseLiteralExpression();
                    SyntaxNode invocation = generator.InvocationExpression(memberAccess, argumentLiteral);
                    if (isUsingExpression &&
                        editor.SemanticModel.Compilation.GetTypeByMetadataName(WellKnownTypeNames.SystemThreadingTasksTaskAsyncEnumerableExtensions) is { } extensionsType &&
                        editor.SemanticModel.Compilation.GetTypeByMetadataName(WellKnownTypeNames.SystemIAsyncDisposable) is { } disposableType &&
                        (editor.SemanticModel.GetSpeculativeSymbolInfo(position, invocation, SpeculativeBindingOption.BindAsExpression).Symbol is not IMethodSymbol method ||
                            !(method.ReducedFrom ?? method).IsAsyncDisposableConfigureAwaitMethod(disposableType, extensionsType)))
                    {
                        // An instance call can be unavailable or bind to a different ConfigureAwait.
                        // Reuse the global::System qualifier from the generated IAsyncDisposable type name.
                        var extensionClass = generator.TypeExpression(disposableType).ChildNodes().First();
                        extensionClass = generator.MemberAccessExpression(extensionClass, "Threading");
                        extensionClass = generator.MemberAccessExpression(extensionClass, "Tasks");
                        extensionClass = generator.MemberAccessExpression(extensionClass, extensionsType.Name).WithAdditionalAnnotations(Simplifier.Annotation);
                        memberAccess = generator.MemberAccessExpression(extensionClass, "ConfigureAwait");
                        invocation = generator.InvocationExpression(memberAccess, generator.CastExpression(disposableType, expression.WithoutTrivia()), argumentLiteral);
                    }

                    return invocation.WithLeadingTrivia(expression.GetLeadingTrivia()).WithTrailingTrivia(expression.GetTrailingTrivia());
                });
        }

        public sealed override FixAllProvider GetFixAllProvider()
        {
            return CustomFixAllProvider.Instance;
        }

        private sealed class CustomFixAllProvider : DocumentBasedFixAllProvider
        {
            public static readonly CustomFixAllProvider Instance = new();

            protected override string GetFixAllTitle(FixAllContext fixAllContext)
                => MicrosoftCodeQualityAnalyzersResources.AppendConfigureAwaitFalse;

            protected override async Task<Document?> FixAllAsync(FixAllContext fixAllContext, Document document, ImmutableArray<Diagnostic> diagnostics)
            {
                var useConfigureAwaitTrue = fixAllContext.CodeActionEquivalenceKey == nameof(AppendConfigureAwaitTrue);
                var editor = await DocumentEditor.CreateAsync(document, fixAllContext.CancellationToken).ConfigureAwait(false);
                foreach (var diagnostic in diagnostics)
                {
                    SyntaxNode expression = editor.OriginalRoot.FindNode(diagnostic.Location.SourceSpan);
                    bool isUsingExpression = diagnostic.Properties.ContainsKey(DoNotDirectlyAwaitATaskAnalyzer.UsingExpressionProperty);
                    if (!isUsingExpression || CanConfigureUsingExpression(editor.SemanticModel, expression, fixAllContext.CancellationToken))
                    {
                        FixDiagnostic(editor, expression, isUsingExpression, argument: useConfigureAwaitTrue);
                    }
                }

                return editor.GetChangedDocument();
            }
        }
    }
}
