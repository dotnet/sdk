// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Immutable;
using System.Linq;
using Analyzer.Utilities;
using Analyzer.Utilities.Extensions;
using Analyzer.Utilities.PooledObjects;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Microsoft.CodeQuality.Analyzers.Maintainability
{
    using static MicrosoftCodeQualityAnalyzersResources;

    public abstract class MakeTypesInternal : DiagnosticAnalyzer
    {
        internal const string RuleId = "CA1515";

        protected static readonly DiagnosticDescriptor Rule = DiagnosticDescriptorHelper.Create(
            RuleId,
            CreateLocalizableResourceString(nameof(MakeTypesInternalTitle)),
            CreateLocalizableResourceString(nameof(MakeTypesInternalMessage)),
            DiagnosticCategory.Maintainability,
            RuleLevel.Disabled,
            description: CreateLocalizableResourceString(nameof(MakeTypesInternalDescription)),
            isPortedFxCopRule: false,
            isDataflowRule: false);

        private static readonly ImmutableHashSet<OutputKind> DefaultOutputKinds =
            ImmutableHashSet.Create(OutputKind.ConsoleApplication, OutputKind.WindowsApplication, OutputKind.WindowsRuntimeApplication);

        public override void Initialize(AnalysisContext context)
        {
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
            context.EnableConcurrentExecution();
            context.RegisterCompilationStartAction(context =>
            {
                var compilation = context.Compilation;
                if (context.Compilation.SyntaxTrees.FirstOrDefault() is not { } firstSyntaxTree
                    || !context.Options.GetOutputKindsOption(Rule, firstSyntaxTree, compilation, DefaultOutputKinds).Contains(compilation.Options.OutputKind))
                {
                    return;
                }

                var benchmarkAttribute = compilation.GetOrCreateTypeByMetadataName(WellKnownTypeNames.BenchmarkDotNetAttributesBenchmarkAttribute);
                var componentInterface = compilation.GetOrCreateTypeByMetadataName(WellKnownTypeNames.MicrosoftAspNetCoreComponentsIComponent);
                var routeAttribute = compilation.GetOrCreateTypeByMetadataName(WellKnownTypeNames.MicrosoftAspNetCoreComponentsRouteAttribute);
                var controllerAttribute = compilation.GetOrCreateTypeByMetadataName(WellKnownTypeNames.MicrosoftAspNetCoreMvcControllerAttribute);
                var nonControllerAttribute = compilation.GetOrCreateTypeByMetadataName(WellKnownTypeNames.MicrosoftAspNetCoreMvcNonControllerAttribute);
                context.RegisterSymbolAction(context => AnalyzeType(context, benchmarkAttribute, componentInterface, routeAttribute, controllerAttribute, nonControllerAttribute),
                    SymbolKind.NamedType);
            });
        }

        private void AnalyzeType(SymbolAnalysisContext context, INamedTypeSymbol? benchmarkAttribute, INamedTypeSymbol? componentInterface,
            INamedTypeSymbol? routeAttribute, INamedTypeSymbol? controllerAttribute, INamedTypeSymbol? nonControllerAttribute)
        {
            INamedTypeSymbol namedTypeSymbol = (INamedTypeSymbol)context.Symbol;
            if (namedTypeSymbol.IsPublic()
                && !IsMvcController(namedTypeSymbol, controllerAttribute, nonControllerAttribute)
                && !ContainsPublicBenchmarkOrPage(namedTypeSymbol, benchmarkAttribute, componentInterface, routeAttribute)
                && GetIdentifier(namedTypeSymbol.DeclaringSyntaxReferences[0].GetSyntax()) is SyntaxToken identifier)
            {
                context.ReportDiagnostic(identifier.CreateDiagnostic(Rule));
            }
        }

        private static bool IsMvcController(INamedTypeSymbol type, INamedTypeSymbol? controllerAttribute, INamedTypeSymbol? nonControllerAttribute)
        {
            // Default MVC discovery only considers public, top-level, concrete controller classes.
            return controllerAttribute != null
                && type.TypeKind == TypeKind.Class
                && type.ContainingType == null
                && !type.IsAbstract
                && !type.IsStatic
                && type.Arity == 0
                && !HasInheritedAttributeOrDerived(type, nonControllerAttribute)
                && (type.Name.EndsWith("Controller", StringComparison.OrdinalIgnoreCase) || HasInheritedAttributeOrDerived(type, controllerAttribute));
        }

        // MVC also honors attributes derived from these markers, such as [ApiController].
        private static bool HasInheritedAttributeOrDerived(INamedTypeSymbol type, INamedTypeSymbol? attribute)
            => attribute != null && type.GetBaseTypesAndThis().Any(t => t.GetAttributes().Any(a => a.AttributeClass.DerivesFrom(attribute)));

        private static bool ContainsPublicBenchmarkOrPage(INamedTypeSymbol type, INamedTypeSymbol? benchmarkAttribute,
            INamedTypeSymbol? componentInterface, INamedTypeSymbol? routeAttribute)
        {
            if (benchmarkAttribute == null && (componentInterface == null || routeAttribute == null))
            {
                return false;
            }

            // BenchmarkDotNet and Blazor route discovery need public types, including any declaring types.
            using var pending = ArrayBuilder<INamedTypeSymbol>.GetInstance();
            pending.Add(type);
            while (pending.Count > 0)
            {
                var candidate = pending.Last();
                pending.RemoveLast();
                if ((componentInterface != null && candidate.HasAnyAttribute(routeAttribute) && candidate.AllInterfaces.Contains(componentInterface)) ||
                    (benchmarkAttribute != null && candidate.GetBaseTypesAndThis().Any(t => t.GetMembers().OfType<IMethodSymbol>()
                        .Any(m => m.IsPublic() && m.HasAnyAttribute(benchmarkAttribute)))))
                {
                    return true;
                }

                pending.AddRange(candidate.GetTypeMembers().Where(nested => nested.IsPublic()));
            }

            return false;
        }

        protected abstract SyntaxToken? GetIdentifier(SyntaxNode type);

        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(Rule);
    }
}