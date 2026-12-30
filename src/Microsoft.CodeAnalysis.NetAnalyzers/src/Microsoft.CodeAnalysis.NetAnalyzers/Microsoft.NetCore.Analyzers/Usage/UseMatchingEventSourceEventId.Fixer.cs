// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Immutable;
using System.Composition;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Analyzer.Utilities;
using Analyzer.Utilities.Extensions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.Editing;
using Microsoft.CodeAnalysis.NetAnalyzers;
using Microsoft.CodeAnalysis.Operations;
using Microsoft.CodeAnalysis.Simplification;

namespace Microsoft.NetCore.Analyzers.Usage
{
    /// <summary>
    /// CA2268: <inheritdoc cref="MicrosoftNetCoreAnalyzersResources.UseMatchingEventSourceEventIdTitle"/>
    /// </summary>
    [ExportCodeFixProvider(LanguageNames.CSharp, LanguageNames.VisualBasic), Shared]
    public sealed class UseMatchingEventSourceEventIdFixer : SyntaxEditorBasedCodeFixProvider
    {
        public override ImmutableArray<string> FixableDiagnosticIds { get; } = ImmutableArray.Create(UseMatchingEventSourceEventIdAnalyzer.RuleId);

        public override Task RegisterCodeFixesAsync(CodeFixContext context)
        {
            foreach (var diagnostic in context.Diagnostics)
            {
                if (TryGetExpectedEventId(diagnostic, out _))
                {
                    RegisterCodeFix(
                        context,
                        MicrosoftNetCoreAnalyzersResources.UseMatchingEventSourceEventIdCodeFixTitle,
                        nameof(MicrosoftNetCoreAnalyzersResources.UseMatchingEventSourceEventIdCodeFixTitle));
                    break;
                }
            }

            return Task.CompletedTask;
        }

        protected override async Task ApplyFixAsync(Document document, Diagnostic diagnostic, SyntaxEditor editor, CancellationToken cancellationToken)
        {
            if (TryGetExpectedEventId(diagnostic, out int expectedEventId))
            {
                SyntaxNode node = editor.OriginalRoot.FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true);
                SemanticModel model = await document.GetRequiredSemanticModelAsync(cancellationToken).ConfigureAwait(false);
                IFieldReferenceOperation? fieldReference = GetEventIdField(model, node, cancellationToken);
                SyntaxNode? replacement = null;
                if (fieldReference is not null)
                {
                    IFieldSymbol field = fieldReference.Field;
                    SyntaxNode candidate = fieldReference.Syntax.WithoutTrivia();
                    if (!BindsToField(candidate))
                    {
                        candidate = editor.Generator.MemberAccessExpression(
                            editor.Generator.TypeExpressionForStaticMemberAccess(field.ContainingType),
                            field.Name);
                    }

                    if (BindsToField(candidate))
                    {
                        replacement = candidate.WithAdditionalAnnotations(Simplifier.Annotation);
                    }

                    bool BindsToField(SyntaxNode expression)
                        => SymbolEqualityComparer.Default.Equals(
                            field,
                            model.GetSpeculativeSymbolInfo(node.SpanStart, expression, SpeculativeBindingOption.BindAsExpression).Symbol);
                }

                replacement ??= editor.Generator.LiteralExpression(expectedEventId);
                replacement = replacement.WithTriviaFrom(node);

                // A replacement of a different type or value can make overload resolution pick a
                // WriteEvent overload declared on the derived type; cast to int to keep targeting EventSource.
                if (!BindsToEventSourceOverload(model, node, replacement, cancellationToken))
                {
                    replacement = editor.Generator.ConvertExpression(
                        editor.Generator.TypeExpression(SpecialType.System_Int32),
                        replacement.WithoutTrivia())
                        .WithTriviaFrom(node);
                }

                editor.ReplaceNode(node, replacement);
            }
        }

        private static bool BindsToEventSourceOverload(SemanticModel model, SyntaxNode node, SyntaxNode replacement, CancellationToken cancellationToken)
        {
            if (model.Compilation.GetTypeByMetadataName(WellKnownTypeNames.SystemDiagnosticsTracingEventSource) is not { } eventSourceType)
            {
                return true;
            }

            IOperation? operation = model.GetOperation(node, cancellationToken);
            while (operation is not null and not IInvocationOperation)
            {
                operation = operation.Parent;
            }

            if (operation is not IInvocationOperation invocation)
            {
                return true;
            }

            SyntaxNode invocationSyntax = invocation.Syntax;
            SyntaxNode newInvocation = invocationSyntax.ReplaceNode(node, replacement);
            ISymbol? symbol = model.GetSpeculativeSymbolInfo(invocationSyntax.SpanStart, newInvocation, SpeculativeBindingOption.BindAsExpression).Symbol;
            return symbol is IMethodSymbol method
                && SymbolEqualityComparer.Default.Equals(method.OriginalDefinition.ContainingType, eventSourceType);
        }

        private static IFieldReferenceOperation? GetEventIdField(SemanticModel model, SyntaxNode node, CancellationToken cancellationToken)
        {
            if (model.GetEnclosingSymbol(node.SpanStart, cancellationToken) is not IMethodSymbol method
                || model.Compilation.GetTypeByMetadataName(WellKnownTypeNames.SystemDiagnosticsTracingEventAttribute) is not { } eventAttributeType)
            {
                return null;
            }

            foreach (AttributeData attribute in method.GetAttributes())
            {
                if (!SymbolEqualityComparer.Default.Equals(attribute.AttributeClass, eventAttributeType)
                    || attribute.ApplicationSyntaxReference?.GetSyntax(cancellationToken) is not { } syntax)
                {
                    continue;
                }

                SemanticModel attributeModel = model.Compilation.GetSemanticModel(syntax.SyntaxTree);
                if (attributeModel.GetOperation(syntax, cancellationToken) is not IAttributeOperation { Operation: IObjectCreationOperation creation }
                    || !creation.Arguments.TryGetArgumentForParameterAtIndex(0, out var argument))
                {
                    return null;
                }

                IOperation value = argument.Value;
                while (true)
                {
                    if (value is IConversionOperation { IsImplicit: true } conversion)
                    {
                        value = conversion.Operand;
                    }
                    else if (value is IParenthesizedOperation parenthesized)
                    {
                        value = parenthesized.Operand;
                    }
                    else
                    {
                        break;
                    }
                }

                return value is IFieldReferenceOperation { Field.IsConst: true } fieldReference
                    ? fieldReference
                    : null;
            }

            return null;
        }

        private static bool TryGetExpectedEventId(Diagnostic diagnostic, out int expectedEventId)
        {
            expectedEventId = 0;
            return diagnostic.Properties.TryGetValue(UseMatchingEventSourceEventIdAnalyzer.ExpectedEventIdKey, out var value)
                && int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out expectedEventId);
        }
    }
}
