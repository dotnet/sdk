// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Threading;
using Analyzer.Utilities;
using Analyzer.Utilities.Extensions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Microsoft.CodeQuality.Analyzers.ApiDesignGuidelines
{
    using static MicrosoftCodeQualityAnalyzersResources;

    /// <summary>
    /// CA1031: Do not catch general exception types
    /// </summary>
    [DiagnosticAnalyzer(LanguageNames.CSharp, LanguageNames.VisualBasic)]
    internal sealed class DoNotCatchGeneralExceptionTypesAnalyzer : DoNotCatchGeneralUnlessRethrownAnalyzer
    {
        internal const string RuleId = "CA1031";

        internal static readonly DiagnosticDescriptor Rule = DiagnosticDescriptorHelper.Create(
            RuleId,
            CreateLocalizableResourceString(nameof(DoNotCatchGeneralExceptionTypesTitle)),
            CreateLocalizableResourceString(nameof(DoNotCatchGeneralExceptionTypesMessage)),
            DiagnosticCategory.Design,
            RuleLevel.Disabled,
            description: CreateLocalizableResourceString(nameof(DoNotCatchGeneralExceptionTypesDescription)),
            isPortedFxCopRule: true,
            isDataflowRule: false);

        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(Rule);

        public DoNotCatchGeneralExceptionTypesAnalyzer() : base(shouldCheckLambdas: true, allowExcludedSymbolNames: true)
        {
        }

        protected override Diagnostic CreateDiagnostic(IMethodSymbol containingMethod, SyntaxToken catchKeyword)
        {
            return catchKeyword.CreateDiagnostic(Rule, containingMethod.Name);
        }

        protected override Func<ICatchClauseOperation, bool>? CreateExceptionPropagationPredicate(Compilation compilation)
        {
            var taskType = compilation.GetOrCreateTypeByMetadataName(WellKnownTypeNames.SystemThreadingTasksTask);
            var valueTaskType = compilation.GetOrCreateTypeByMetadataName(WellKnownTypeNames.SystemThreadingTasksValueTask);
            return taskType is null && valueTaskType is null ? null : ReturnsFaultedTask;

            bool ReturnsFaultedTask(ICatchClauseOperation catchClause)
            {
                // Statements such as logging may precede the final return, but nothing else may leave the catch block.
                return catchClause.Locals is [var exception] &&
                    catchClause.Handler.Operations is [.., IReturnOperation { ReturnedValue: { } returnValue } finalReturn] &&
                    LeavesOnlyThrough(catchClause.Handler, finalReturn) &&
                    returnValue.WalkDownConversion(static c => c.IsImplicit && c.Conversion.IsReference) is IInvocationOperation
                    {
                        TargetMethod: { Name: nameof(System.Threading.Tasks.Task.FromException), IsStatic: true } targetMethod,
                        Arguments: [{ Value: { } exceptionArgument }],
                    } &&
                    (SymbolEqualityComparer.Default.Equals(targetMethod.ContainingType, taskType) ||
                        SymbolEqualityComparer.Default.Equals(targetMethod.ContainingType, valueTaskType)) &&
                    exceptionArgument.WalkDownConversion(static c => c.IsImplicit && c.Conversion.IsReference) is ILocalReferenceOperation reference &&
                    SymbolEqualityComparer.Default.Equals(reference.Local, exception) &&
                    // An async return wraps the faulted task as a successful result.
                    catchClause.SemanticModel?.GetEnclosingSymbol(catchClause.Syntax.SpanStart) is IMethodSymbol { IsAsync: false };
            }

            static bool LeavesOnlyThrough(IOperation handler, IReturnOperation finalReturn)
            {
                var stack = new Stack<IOperation>();
                stack.Push(handler);
                while (stack.Count > 0)
                {
                    foreach (var child in stack.Pop().ChildOperations)
                    {
                        switch (child)
                        {
                            // Returns inside nested functions do not leave the catch block.
                            case IAnonymousFunctionOperation or ILocalFunctionOperation:
                                continue;
                            // Conservatively treat any branch as leaving the catch block, e.g. 'continue' in a retry loop.
                            case IReturnOperation when child != finalReturn:
                            case IBranchOperation:
                                return false;
                        }

                        stack.Push(child);
                    }
                }

                return true;
            }
        }

        protected override bool IsConfiguredDisallowedExceptionType(INamedTypeSymbol namedTypeSymbol, IMethodSymbol containingMethod, Compilation compilation, AnalyzerOptions analyzerOptions, CancellationToken cancellationToken)
        {
            if (base.IsConfiguredDisallowedExceptionType(namedTypeSymbol, containingMethod, compilation, analyzerOptions, cancellationToken))
            {
                return true;
            }

            var symbolNamesOption = analyzerOptions.GetDisallowedSymbolNamesWithValueOption(Rule, containingMethod, compilation);
            return symbolNamesOption.Contains(namedTypeSymbol);
        }
    }
}
