// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Immutable;
using System.Linq;
using Analyzer.Utilities;
using Analyzer.Utilities.Extensions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;
using static Microsoft.NetCore.Analyzers.MicrosoftNetCoreAnalyzersResources;

namespace Microsoft.NetCore.Analyzers.Tasks
{
    /// <summary>
    /// CA2029: <inheritdoc cref="DoNotSetApartmentStateOfRunningThreadTitle"/>
    /// </summary>
    [DiagnosticAnalyzer(LanguageNames.CSharp, LanguageNames.VisualBasic)]
    public sealed class DoNotSetApartmentStateOfRunningThread : DiagnosticAnalyzer
    {
        internal const string RuleId = "CA2029";
        private const string CurrentThread = nameof(CurrentThread);
        private const string SetApartmentState = nameof(SetApartmentState);
        private const string TrySetApartmentState = nameof(TrySetApartmentState);
        private const string STA = nameof(STA);
        private const string Unknown = nameof(Unknown);

        internal static readonly DiagnosticDescriptor Rule = DiagnosticDescriptorHelper.Create(
            RuleId,
            CreateLocalizableResourceString(nameof(DoNotSetApartmentStateOfRunningThreadTitle)),
            CreateLocalizableResourceString(nameof(DoNotSetApartmentStateOfRunningThreadMessage)),
            DiagnosticCategory.Reliability,
            RuleLevel.BuildWarning,
            CreateLocalizableResourceString(nameof(DoNotSetApartmentStateOfRunningThreadDescription)),
            isPortedFxCopRule: false,
            isDataflowRule: false);

        internal static readonly DiagnosticDescriptor AttributeRule = DiagnosticDescriptorHelper.Create(
            RuleId,
            CreateLocalizableResourceString(nameof(DoNotSetApartmentStateOfRunningThreadTitle)),
            CreateLocalizableResourceString(nameof(DoNotSetApartmentStateOfRunningThreadAttributeMessage)),
            DiagnosticCategory.Reliability,
            RuleLevel.BuildWarning,
            CreateLocalizableResourceString(nameof(DoNotSetApartmentStateOfRunningThreadDescription)),
            isPortedFxCopRule: false,
            isDataflowRule: false);

        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(Rule, AttributeRule);

        public override void Initialize(AnalysisContext context)
        {
            context.EnableConcurrentExecution();
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);

            context.RegisterCompilationStartAction(context =>
            {
                var compilation = context.Compilation;

                if (compilation.TryGetOrCreateTypeByMetadataName(WellKnownTypeNames.SystemSTAThreadAttribute, out var staThreadAttributeType))
                {
                    var entryPoint = compilation.GetEntryPoint(context.CancellationToken);
                    var benchmarkAttributeType = compilation.GetOrCreateTypeByMetadataName(WellKnownTypeNames.BenchmarkDotNetAttributesBenchmarkAttribute);

                    context.RegisterSymbolAction(context => AnalyzeMethod((IMethodSymbol)context.Symbol, context.ReportDiagnostic, context.CancellationToken), SymbolKind.Method);

                    // Local functions and lambdas are not visited by symbol actions.
                    context.RegisterOperationAction(
                        context => AnalyzeMethod(((ILocalFunctionOperation)context.Operation).Symbol, context.ReportDiagnostic, context.CancellationToken),
                        OperationKind.LocalFunction);
                    context.RegisterOperationAction(
                        context => AnalyzeMethod(((IAnonymousFunctionOperation)context.Operation).Symbol, context.ReportDiagnostic, context.CancellationToken),
                        OperationKind.AnonymousFunction);

                    void AnalyzeMethod(IMethodSymbol method, Action<Diagnostic> reportDiagnostic, CancellationToken cancellationToken)
                    {
                        // The two parts of a partial method share their attributes, but only the implementing part can be async.
                        if (method.PartialImplementationPart is not null)
                        {
                            return;
                        }

                        // BenchmarkDotNet copies the attribute to the entry point it generates.
                        if (method.HasAnyAttribute(benchmarkAttributeType))
                        {
                            return;
                        }

                        // The compiler generates the real entry point for a Main method that returns a task, without its attributes.
                        if (!method.IsAsync &&
                            (entryPoint is null ||
                            (SymbolEqualityComparer.Default.Equals(method.PartialDefinitionPart ?? method, entryPoint.PartialDefinitionPart ?? entryPoint) &&
                            method.ReturnType.SpecialType is SpecialType.System_Void or SpecialType.System_Int32)))
                        {
                            return;
                        }

                        foreach (var attribute in method.GetAttributes())
                        {
                            if (SymbolEqualityComparer.Default.Equals(attribute.AttributeClass, staThreadAttributeType) &&
                                attribute.ApplicationSyntaxReference is { } syntaxReference)
                            {
                                reportDiagnostic(syntaxReference.GetSyntax(cancellationToken).CreateDiagnostic(
                                    AttributeRule, method.MethodKind == MethodKind.AnonymousFunction ? method.ToDisplayString() : method.Name));
                            }
                        }
                    }
                }

                if (compilation.TryGetOrCreateTypeByMetadataName(WellKnownTypeNames.SystemThreadingThread, out var threadType) &&
                    threadType.GetMembers(CurrentThread).OfType<IPropertySymbol>().FirstOrDefault() is { } currentThreadProperty &&
                    compilation.TryGetOrCreateTypeByMetadataName(WellKnownTypeNames.SystemThreadingApartmentState, out var apartmentStateType) &&
                    apartmentStateType.GetMembers(STA).OfType<IFieldSymbol>().FirstOrDefault() is { } staField &&
                    apartmentStateType.GetMembers(Unknown).OfType<IFieldSymbol>().FirstOrDefault() is { } unknownField)
                {
                    var setApartmentStateMethods = threadType.GetMembers(SetApartmentState)
                        .AddRange(threadType.GetMembers(TrySetApartmentState))
                        .OfType<IMethodSymbol>()
                        .ToImmutableArray();

                    context.RegisterOperationAction(context =>
                    {
                        var invocation = (IInvocationOperation)context.Operation;

                        if (!IsCallOnCurrentThread(invocation))
                        {
                            return;
                        }

                        var containingFunction = invocation.TryGetContainingAnonymousFunctionOrLocalFunction();

                        if ((containingFunction ?? context.ContainingSymbol) is IMethodSymbol { IsAsync: true } ||
                            (HasArgument(invocation, staField) && !IsStateResetInSameBody(invocation, containingFunction)))
                        {
                            context.ReportDiagnostic(invocation.CreateDiagnostic(Rule, invocation.TargetMethod.Name));
                        }
                    }, OperationKind.Invocation);

                    bool IsCallOnCurrentThread(IInvocationOperation invocation)
                        => setApartmentStateMethods.Contains(invocation.TargetMethod, SymbolEqualityComparer.Default) &&
                            invocation.Instance is IPropertyReferenceOperation { Property: var property } &&
                            SymbolEqualityComparer.Default.Equals(property, currentThreadProperty);

                    static bool HasArgument(IInvocationOperation invocation, IFieldSymbol state)
                        => invocation.Arguments.GetArgumentForParameterAtIndex(0).Value.ConstantValue is { HasValue: true } constant &&
                            Equals(constant.Value, state.ConstantValue);

                    // A running thread can change its state after it is set to Unknown.
                    bool IsStateResetInSameBody(IInvocationOperation invocation, IMethodSymbol? containingFunction)
                        => invocation.GetRoot().Descendants().OfType<IInvocationOperation>().Any(other =>
                            IsCallOnCurrentThread(other) &&
                            HasArgument(other, unknownField) &&
                            SymbolEqualityComparer.Default.Equals(other.TryGetContainingAnonymousFunctionOrLocalFunction(), containingFunction));
                }
            });
        }
    }
}
