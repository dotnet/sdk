// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Immutable;
using System.Composition;
using System.Threading.Tasks;
using Analyzer.Utilities;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.Editing;
using Microsoft.CodeAnalysis.Operations;

namespace Microsoft.NetCore.Analyzers.Tasks
{
    [ExportCodeFixProvider(LanguageNames.CSharp, LanguageNames.VisualBasic), Shared]
    public sealed class DoNotUseWhenAllOrWaitAllWithSingleArgumentFixer : CodeFixProvider
    {
        public override ImmutableArray<string> FixableDiagnosticIds { get; } = ImmutableArray.Create(
            DoNotUseWhenAllOrWaitAllWithSingleArgument.WaitAllRule.Id,
            DoNotUseWhenAllOrWaitAllWithSingleArgument.WhenAllRule.Id);

        public override async Task RegisterCodeFixesAsync(CodeFixContext context)
        {
            var cancellationToken = context.CancellationToken;
            var root = await context.Document.GetRequiredSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
            var nodeToFix = root.FindNode(context.Span, getInnermostNodeForTie: true);
            if (nodeToFix is null)
            {
                return;
            }

            var semanticModel = await context.Document.GetRequiredSemanticModelAsync(cancellationToken).ConfigureAwait(false);
            if (semanticModel.GetOperation(nodeToFix, cancellationToken) is not IInvocationOperation operation ||
                DoNotUseWhenAllOrWaitAllWithSingleArgument.GetSingleExpandedArgument(operation) is not { Syntax: var argumentSyntax })
            {
                return;
            }

            if (operation.TargetMethod.Name == nameof(Task.WaitAll))
            {
                var title = MicrosoftNetCoreAnalyzersResources.DoNotUseWaitAllWithSingleTaskFix;
                context.RegisterCodeFix(CodeAction.Create(title,
                    async ct =>
                    {
                        var editor = await DocumentEditor.CreateAsync(context.Document, ct).ConfigureAwait(false);
                        editor.ReplaceNode(nodeToFix,
                            editor.Generator.InvocationExpression(
                                editor.Generator.MemberAccessExpression(
                                    argumentSyntax,
                                    nameof(Task.Wait))
                                ).WithTriviaFrom(nodeToFix)
                            );

                        return editor.GetChangedDocument();
                    },
                    equivalenceKey: nameof(MicrosoftNetCoreAnalyzersResources.DoNotUseWaitAllWithSingleTaskFix)),
                context.Diagnostics);
            }
            else if (operation.TargetMethod.Name == nameof(Task.WhenAll) &&
                !IsValueStored(operation) &&
                // Awaiting Task.WhenAll<T> yields T[], not the original task's T.
                (!operation.TargetMethod.IsGenericMethod || IsAwaitedResultDiscarded(operation)))
            {
                var title = MicrosoftNetCoreAnalyzersResources.DoNotUseWhenAllWithSingleTaskFix;
                context.RegisterCodeFix(CodeAction.Create(title,
                    async ct =>
                    {
                        var editor = await DocumentEditor.CreateAsync(context.Document, ct).ConfigureAwait(false);
                        var newNode = argumentSyntax.WithTriviaFrom(nodeToFix);

                        // The original invocation already returns a Task,
                        // so we can just replace directly with the argument
                        editor.ReplaceNode(nodeToFix, newNode);

                        return editor.GetChangedDocument();
                    },
                    equivalenceKey: nameof(MicrosoftNetCoreAnalyzersResources.DoNotUseWhenAllWithSingleTaskFix)),
                context.Diagnostics);
            }
        }

        /// <summary>
        /// Returns true if the invocation is part of an assignment or variable declaration
        /// </summary>
        private static bool IsValueStored(IInvocationOperation operation)
        {
            var currentOperation = operation.Parent;
            while (currentOperation is not null)
            {
                if (currentOperation is IAssignmentOperation or
                    IVariableDeclarationOperation)
                {
                    return true;
                }

                currentOperation = currentOperation.Parent;
            }

            return false;
        }

        private static bool IsAwaitedResultDiscarded(IOperation operation)
        {
            if (operation.Parent is IInvocationOperation { TargetMethod.Name: nameof(Task.ConfigureAwait) } configureAwait &&
                configureAwait.Instance == operation)
            {
                operation = configureAwait;
            }

            return operation.Parent is IAwaitOperation { Parent: IExpressionStatementOperation };
        }

        public sealed override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;
    }
}
