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
    [ExportCodeFixProvider(LanguageNames.VisualBasic), Shared]
    public class DoNotDirectlyAwaitATaskFixer : CodeFixProvider
    {
        public sealed override ImmutableArray<string> FixableDiagnosticIds { get; } = ImmutableArray.Create(DoNotDirectlyAwaitATaskAnalyzer.RuleId);

        public sealed override async Task RegisterCodeFixesAsync(CodeFixContext context)
        {
            SyntaxNode root = await context.Document.GetRequiredSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
            SyntaxNode expression = root.FindNode(context.Span);

            if (expression != null)
            {
                var properties = context.Diagnostics[0].Properties;
                bool isUsingExpression = properties.ContainsKey(DoNotDirectlyAwaitATaskAnalyzer.UsingExpressionProperty);
                bool isUsingDeclaration = properties.ContainsKey(DoNotDirectlyAwaitATaskAnalyzer.UsingDeclarationProperty);
                if (isUsingExpression || isUsingDeclaration)
                {
                    SemanticModel semanticModel = await context.Document.GetRequiredSemanticModelAsync(context.CancellationToken).ConfigureAwait(false);
                    if (!CanFixUsingResource(semanticModel, SyntaxGenerator.GetGenerator(context.Document), expression, isUsingDeclaration, context.CancellationToken))
                    {
                        return;
                    }
                }

                string title = MicrosoftCodeQualityAnalyzersResources.AppendConfigureAwaitFalse;
                context.RegisterCodeFix(
                    CodeAction.Create(title,
                        async ct => await GetFixAsync(context.Document, expression, isUsingExpression, isUsingDeclaration, argument: false, cancellationToken: ct).ConfigureAwait(false),
                        equivalenceKey: nameof(AppendConfigureAwaitFalse)),
                    context.Diagnostics);

                title = MicrosoftCodeQualityAnalyzersResources.AppendConfigureAwaitTrue;
                context.RegisterCodeFix(
                    CodeAction.Create(title,
                        async ct => await GetFixAsync(context.Document, expression, isUsingExpression, isUsingDeclaration, argument: true, cancellationToken: ct).ConfigureAwait(false),
                        equivalenceKey: nameof(AppendConfigureAwaitTrue)),
                    context.Diagnostics);
            }
        }

        private bool CanFixUsingResource(SemanticModel model, SyntaxGenerator generator, SyntaxNode expression, bool isUsingDeclaration, CancellationToken cancellationToken)
            => CanConfigureUsingExpression(model, expression, cancellationToken) &&
                (isUsingDeclaration
                    ? CanFixUsingDeclaration(model, generator, expression, cancellationToken)
                    : UsesInterfaceDisposal(model, generator, expression, model.GetTypeInfo(expression, cancellationToken).Type, expression.SpanStart));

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

        private async Task<Document> GetFixAsync(Document document, SyntaxNode expression, bool isUsingExpression, bool isUsingDeclaration, bool argument, CancellationToken cancellationToken)
        {
            // Rewrite the expression to include a .ConfigureAwait() after it. We reattach trailing trivia to the end.
            // This is especially important for VB, as the end-of-line may be in the trivia
            DocumentEditor editor = await DocumentEditor.CreateAsync(document, cancellationToken).ConfigureAwait(false);
            FixDiagnostic(editor, expression, isUsingExpression, isUsingDeclaration, argument);
            return editor.GetChangedDocument();
        }

        private void FixDiagnostic(DocumentEditor editor, SyntaxNode expression, bool isUsingExpression, bool isUsingDeclaration, bool argument)
        {
            if (isUsingDeclaration)
            {
                FixUsingDeclaration(editor, expression, argument);
                return;
            }

            int position = expression.SpanStart;
            editor.ReplaceNode(
                expression,
                (current, generator) => CreateConfigureAwaitInvocation(editor.SemanticModel, generator, current, position, isUsingExpression, argument));
        }

        protected virtual bool CanFixUsingDeclaration(SemanticModel model, SyntaxGenerator generator, SyntaxNode expression, CancellationToken cancellationToken)
            => false;

        protected virtual void FixUsingDeclaration(DocumentEditor editor, SyntaxNode expression, bool argument)
            => throw new System.NotSupportedException();

        protected static bool UsesInterfaceDisposal(SemanticModel model, SyntaxGenerator generator, SyntaxNode receiver, ITypeSymbol? resourceType, int position)
        {
            if (model.Compilation.GetTypeByMetadataName(WellKnownTypeNames.SystemThreadingTasksTaskAsyncEnumerableExtensions) is null ||
                model.Compilation.GetTypeByMetadataName(WellKnownTypeNames.SystemIAsyncDisposable) is not { } disposableType)
            {
                return false;
            }

            var invocation = generator.InvocationExpression(generator.MemberAccessExpression(receiver.WithoutTrivia(), "DisposeAsync"));
            if (model.GetSpeculativeSymbolInfo(position, invocation, SpeculativeBindingOption.BindAsExpression).Symbol
                is not IMethodSymbol { IsExtensionMethod: false, IsStatic: false } patternMethod)
            {
                return true;
            }

            // await using prefers an accessible DisposeAsync pattern over the interface implementation.
            var interfaceMethod = disposableType.GetMembers("DisposeAsync").FirstOrDefault();
            if (interfaceMethod is null)
            {
                return false;
            }

            var implementation = resourceType?.FindImplementationForInterfaceMember(interfaceMethod) ?? interfaceMethod;
            for (IMethodSymbol? method = patternMethod; method != null; method = method.OverriddenMethod)
            {
                if (SymbolEqualityComparer.Default.Equals(method, implementation))
                {
                    return true;
                }
            }

            return false;
        }

        protected static SyntaxNode CreateConfigureAwaitInvocation(SemanticModel model, SyntaxGenerator generator, SyntaxNode expression, int position, bool isUsingExpression, bool argument)
        {
            var receiver = expression.WithoutTrailingTrivia();
            SyntaxNode memberAccess = generator.MemberAccessExpression(receiver, "ConfigureAwait");
            SyntaxNode argumentLiteral = argument ? generator.TrueLiteralExpression() : generator.FalseLiteralExpression();
            SyntaxNode invocation = generator.InvocationExpression(memberAccess, argumentLiteral);
            if (isUsingExpression &&
                model.Compilation.GetTypeByMetadataName(WellKnownTypeNames.SystemThreadingTasksTaskAsyncEnumerableExtensions) is { } extensionsType &&
                model.Compilation.GetTypeByMetadataName(WellKnownTypeNames.SystemIAsyncDisposable) is { } disposableType &&
                (model.GetSpeculativeSymbolInfo(position, invocation, SpeculativeBindingOption.BindAsExpression).Symbol is not IMethodSymbol method ||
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
        }

        public sealed override FixAllProvider GetFixAllProvider() => new CustomFixAllProvider(this);

        private sealed class CustomFixAllProvider(DoNotDirectlyAwaitATaskFixer fixer) : DocumentBasedFixAllProvider
        {
            protected override string GetFixAllTitle(FixAllContext fixAllContext)
                => MicrosoftCodeQualityAnalyzersResources.AppendConfigureAwaitFalse;

            protected override async Task<Document?> FixAllAsync(FixAllContext fixAllContext, Document document, ImmutableArray<Diagnostic> diagnostics)
            {
                var useConfigureAwaitTrue = fixAllContext.CodeActionEquivalenceKey == nameof(AppendConfigureAwaitTrue);
                var editor = await DocumentEditor.CreateAsync(document, fixAllContext.CancellationToken).ConfigureAwait(false);
                // Fix nested awaits and using statements before rewriting the enclosing using declaration.
                foreach (var diagnostic in diagnostics.OrderByDescending(d => d.Location.SourceSpan.Start).ThenBy(d => d.Location.SourceSpan.Length))
                {
                    SyntaxNode expression = editor.OriginalRoot.FindNode(diagnostic.Location.SourceSpan);
                    bool isUsingExpression = diagnostic.Properties.ContainsKey(DoNotDirectlyAwaitATaskAnalyzer.UsingExpressionProperty);
                    bool isUsingDeclaration = diagnostic.Properties.ContainsKey(DoNotDirectlyAwaitATaskAnalyzer.UsingDeclarationProperty);
                    if ((!isUsingExpression && !isUsingDeclaration) ||
                        fixer.CanFixUsingResource(editor.SemanticModel, editor.Generator, expression, isUsingDeclaration, fixAllContext.CancellationToken))
                    {
                        fixer.FixDiagnostic(editor, expression, isUsingExpression, isUsingDeclaration, argument: useConfigureAwaitTrue);
                    }
                }

                return editor.GetChangedDocument();
            }
        }
    }
}
