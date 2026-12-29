// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

extern alias NetAnalyzers;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.FlowAnalysis;
using Microsoft.CodeAnalysis.FlowAnalysis.DataFlow;
using Microsoft.CodeAnalysis.FlowAnalysis.DataFlow.PointsToAnalysis;
using Microsoft.CodeAnalysis.Operations;
using WellKnownTypeProvider = NetAnalyzers::Analyzer.Utilities.WellKnownTypeProvider;

namespace Microsoft.CodeAnalysis.NetAnalyzers.UnitTests
{
    /// <summary>
    /// Tests for the re-use of context sensitive interprocedural analysis results across fixed point iterations of the caller.
    /// </summary>
    [TestClass]
    public class InterproceduralAnalysisMemoizationTests
    {
        public TestContext TestContext { get; set; }

        [TestMethod]
        public void CalleeResultTracksCallerValuesReadThroughSavedDelegate()
        {
            // 'Invoke' has no arguments, so its interprocedural context only contains the static delegate field.
            // The receiver of the saved method delegate ('resource') is read from the caller's cached values, and it
            // changes on every loop iteration although the callee context does not.
            var (compilation, cfg, method) = Compile("""
                using System;

                class Resource
                {
                    public object Self() => this;
                }

                class C
                {
                    static Func<object> s_saved;

                    static object Invoke() => s_saved();

                    static object M(bool flag)
                    {
                        Resource resource = new Resource();
                        object result = null;
                        while (flag)
                        {
                            s_saved = resource.Self;
                            result = Invoke();
                            resource = new Resource();
                        }

                        return result;
                    }
                }
                """);

            var result = ComputePointsTo(compilation, cfg, method);

            var invocation = cfg.DescendantOperations<IInvocationOperation>(OperationKind.Invocation)
                .Single(invocation => invocation.TargetMethod.Name == "Invoke");
            var allocations = cfg.DescendantOperations<IObjectCreationOperation>(OperationKind.ObjectCreation).ToArray();
            Assert.HasCount(2, allocations);

            var value = result[invocation];
            Assert.AreEqual(PointsToAbstractValueKind.KnownLocations, value.Kind);
            var creations = value.Locations.Select(location => location.Creation).ToArray();
            Assert.HasCount(allocations.Length, creations);
            foreach (var allocation in allocations)
            {
                Assert.Contains(allocation, creations);
            }
        }

        private (Compilation Compilation, ControlFlowGraph Cfg, IMethodSymbol Method) Compile(string source)
        {
            var tree = CSharpSyntaxTree.ParseText(source, cancellationToken: TestContext.CancellationToken);
            var compilation = CSharpCompilation.Create("InterproceduralMemoization", new[] { tree }, References,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            Assert.IsEmpty(compilation.GetDiagnostics(TestContext.CancellationToken)
                .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ToArray());

            var model = compilation.GetSemanticModel(tree);
            var declaration = tree.GetRoot(TestContext.CancellationToken).DescendantNodes()
                .OfType<MethodDeclarationSyntax>().Single(method => method.Identifier.ValueText == "M");
            var cfg = ControlFlowGraph.Create((IMethodBodyOperation)model.GetOperation(declaration, TestContext.CancellationToken),
                TestContext.CancellationToken);
            return (compilation, cfg, (IMethodSymbol)model.GetDeclaredSymbol(declaration, TestContext.CancellationToken));
        }

        private static PointsToAnalysisResult ComputePointsTo(Compilation compilation, ControlFlowGraph cfg, IMethodSymbol method)
        {
            var options = new AnalyzerOptions(ImmutableArray<AdditionalText>.Empty);
            var rule = global::Microsoft.NetCore.Analyzers.Security.DoNotHardCodeEncryptionKey.Rule;
            var interproceduralAnalysisConfig = InterproceduralAnalysisConfiguration.Create(
                options, rule, cfg, compilation, InterproceduralAnalysisKind.ContextSensitive);
            var result = PointsToAnalysis.TryGetOrComputeResult(cfg, method, options, WellKnownTypeProvider.GetOrCreate(compilation),
                PointsToAnalysisKind.Complete, interproceduralAnalysisConfig, interproceduralAnalysisPredicate: null);
            Assert.IsNotNull(result);
            return result;
        }

        private static MetadataReference[] References => new[] { MetadataReference.CreateFromFile(typeof(object).Assembly.Location) };
    }
}
