// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Analyzer.Utilities;
using Analyzer.Utilities.Extensions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.Editing;
using Microsoft.CodeAnalysis.NetAnalyzers;
using Microsoft.CodeAnalysis.Operations;

namespace Microsoft.NetCore.Analyzers.Usage
{
    public abstract class DoNotPassNonNullableValueToArgumentNullExceptionThrowIfNullFixer<TInvocationExpression> : CodeFixProvider
        where TInvocationExpression : SyntaxNode
    {
        public override ImmutableArray<string> FixableDiagnosticIds { get; } = ImmutableArray.Create(
            DoNotPassNonNullableValueToArgumentNullExceptionThrowIfNull.NonNullableValueRuleId,
            DoNotPassNonNullableValueToArgumentNullExceptionThrowIfNull.NullableStructRuleId
        );

        // One title per rule, so a fix-all pass has to apply only the one the user invoked it from.
        public override FixAllProvider GetFixAllProvider()
            => SyntaxEditorFixAllProvider.Create<string?>(
                static fixAllContext => fixAllContext.CodeActionEquivalenceKey,
                ApplyFixAsync);

        public override async Task RegisterCodeFixesAsync(CodeFixContext context)
        {
            Document document = context.Document;
            SyntaxNode root = await document.GetRequiredSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
            SemanticModel semanticModel = await document.GetRequiredSemanticModelAsync(context.CancellationToken).ConfigureAwait(false);

            foreach (Diagnostic diagnostic in context.Diagnostics)
            {
                if (GetTitle(diagnostic.Id) is not string title || !TryGetFixableCall(root, diagnostic, semanticModel, context.CancellationToken, out _, out _))
                {
                    continue;
                }

                ImmutableArray<Diagnostic> diagnostics = ImmutableArray.Create(diagnostic);

                context.RegisterCodeFix(
                    CodeAction.Create(
                        title,
                        cancellationToken => SyntaxEditorFixAllProvider.ApplyFixesAsync(
                            document,
                            diagnostics,
                            (_, diagnostic, editor, _) => ApplyFixAsync(document, diagnostic, editor, title, cancellationToken),
                            cancellationToken),
                        equivalenceKey: title),
                    diagnostic);
            }
        }

        private async Task ApplyFixAsync(Document document, Diagnostic diagnostic, SyntaxEditor editor, string? equivalenceKey, CancellationToken cancellationToken)
        {
            if (equivalenceKey is not null && equivalenceKey != GetTitle(diagnostic.Id))
            {
                return;
            }

            SemanticModel semanticModel = await document.GetRequiredSemanticModelAsync(cancellationToken).ConfigureAwait(false);

            // Both fixes target the statement the call sits in, and a `ThrowIfNull` call returns void, so no
            // two of this rule's diagnostics can nest and the statement needs no re-reading.
            if (!TryGetFixableCall(editor.OriginalRoot, diagnostic, semanticModel, cancellationToken, out SyntaxNode? statement, out IInvocationOperation? call))
            {
                return;
            }

            SyntaxNode? replacement = diagnostic.Id == DoNotPassNonNullableValueToArgumentNullExceptionThrowIfNull.NonNullableValueRuleId
                ? null
                : CreateHasValueCheck(call, editor.Generator);
            ReplaceStatement(statement, replacement, editor);
        }

        /// <summary>
        /// Gets the call that <paramref name="diagnostic"/> reports and the statement it sits in, when the fix can
        /// rewrite that statement and keeps what the code does. The editor and a fix-all pass both ask here, so they
        /// offer the fix for the same calls.
        /// </summary>
        private bool TryGetFixableCall(
            SyntaxNode root,
            Diagnostic diagnostic,
            SemanticModel semanticModel,
            CancellationToken cancellationToken,
            [NotNullWhen(true)] out SyntaxNode? statement,
            [NotNullWhen(true)] out IInvocationOperation? call)
        {
            if (root.FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true) is TInvocationExpression { Parent: SyntaxNode parent } invocation
                && CanRewrite(parent)
                && semanticModel.GetOperation(invocation, cancellationToken) is IInvocationOperation operation
                && KeepsBehavior(diagnostic.Id, operation))
            {
                statement = parent;
                call = operation;
                return true;
            }

            statement = null;
            call = null;
            return false;
        }

        /// <summary>
        /// Whether the fix for <paramref name="ruleId"/> keeps what the code around <paramref name="call"/> does.
        /// </summary>
        private static bool KeepsBehavior(string ruleId, IInvocationOperation call)
            => ruleId == DoNotPassNonNullableValueToArgumentNullExceptionThrowIfNull.NonNullableValueRuleId
                // Removing the call removes its arguments too, so they must not do anything.
                ? !call.Descendants().Any(HasSideEffect)
                // The check reads `HasValue` from the argument, which a cast to another type does not have. It reads
                // the `paramName` only when it throws, so that argument must not do anything either.
                : GetArgument(call).Type.IsNullableValueType() && !call.Arguments.GetArgumentForParameterAtIndex(1).Descendants().Any(HasSideEffect);

        /// <summary>
        /// Whether <paramref name="operation"/> itself changes state, runs a method or throws. Reading a property and
        /// creating an object do not count: the rule reports <c>ThrowIfNull(new C { P = 1 })</c> because nothing uses
        /// that object.
        /// </summary>
        private static bool HasSideEffect(IOperation operation) => operation switch
        {
            // A collection initializer calls `Add` implicitly, on the collection it creates.
            IInvocationOperation => !operation.IsImplicit,
            IDynamicInvocationOperation or IFunctionPointerInvocationOperation => true,
            // An initializer only assigns to the object it creates.
            IAssignmentOperation => operation.Parent is not (IObjectOrCollectionInitializerOperation or IAnonymousObjectCreationOperation),
            IIncrementOrDecrementOperation or IAwaitOperation or IThrowOperation => true,
            _ => false,
        };

        /// <summary>
        /// Gets the first argument as it is written, without the conversion that the compiler adds to pass it as an
        /// object.
        /// </summary>
        private static IOperation GetArgument(IInvocationOperation call)
            => call.Arguments.GetArgumentForParameterAtIndex(0).Value.WalkDownConversion(static conversion => conversion.IsImplicit);

        /// <summary>
        /// Creates the check that does what <paramref name="call"/> does for a nullable struct: it throws the same
        /// exception when the argument has no value.
        /// </summary>
        private static SyntaxNode CreateHasValueCheck(IInvocationOperation call, SyntaxGenerator generator)
        {
            SyntaxNode hasValue = generator.MemberAccessExpression(GetArgument(call).Syntax, nameof(Nullable<int>.HasValue));
            SyntaxNode exception = generator.ObjectCreationExpression(call.TargetMethod.ContainingType, GetParamName(call, generator));
            return generator.IfStatement(generator.LogicalNotExpression(hasValue), new[] { generator.ThrowStatement(exception) });
        }

        /// <summary>
        /// Gets the <c>paramName</c> that <paramref name="call"/> gives the exception it throws.
        /// </summary>
        private static SyntaxNode GetParamName(IInvocationOperation call, SyntaxGenerator generator)
        {
            IArgumentOperation paramName = call.Arguments.GetArgumentForParameterAtIndex(1);
            if (paramName.ArgumentKind == ArgumentKind.Explicit)
            {
                return paramName.Value.Syntax;
            }

            // Without a second argument the compiler passes the text of the first one, and `nameof` gives that text
            // only for a simple name.
            IOperation argument = GetArgument(call);
            string? simpleName = argument switch
            {
                ILocalReferenceOperation local => local.Local.Name,
                IParameterReferenceOperation parameter => parameter.Parameter.Name,
                IMemberReferenceOperation member => member.Member.Name,
                _ => null,
            };
            object? text = paramName.Value.ConstantValue.Value;
            return text is string name && name == simpleName
                ? generator.NameOfExpression(argument.Syntax)
                : generator.LiteralExpression(text);
        }

        private static string? GetTitle(string ruleId) => ruleId switch
        {
            DoNotPassNonNullableValueToArgumentNullExceptionThrowIfNull.NonNullableValueRuleId => MicrosoftNetCoreAnalyzersResources.DoNotPassNonNullableValueToArgumentNullExceptionThrowIfNullCodeFixTitle,
            DoNotPassNonNullableValueToArgumentNullExceptionThrowIfNull.NullableStructRuleId => MicrosoftNetCoreAnalyzersResources.DoNotPassNullableStructToArgumentNullExceptionThrowIfNullCodeFixTitle,
            _ => null,
        };

        /// <summary>
        /// Whether the fix can rewrite <paramref name="statement"/>, the node the call sits in. A call that is the body
        /// of an expression-bodied lambda has no statement of its own to remove or replace, and a directive on the
        /// statement would be lost with it, so no fix is offered in either case.
        /// </summary>
        protected abstract bool CanRewrite(SyntaxNode statement);

        /// <summary>
        /// Puts <paramref name="replacement"/> where <paramref name="statement"/>, the node the call sits in, is now.
        /// Without a replacement the statement is only removed.
        /// </summary>
        protected virtual void ReplaceStatement(SyntaxNode statement, SyntaxNode? replacement, SyntaxEditor editor)
        {
            if (replacement is null)
            {
                editor.RemoveNode(statement, SyntaxRemoveOptions.KeepNoTrivia);
            }
            else
            {
                editor.ReplaceNode(statement, replacement);
            }
        }
    }
}