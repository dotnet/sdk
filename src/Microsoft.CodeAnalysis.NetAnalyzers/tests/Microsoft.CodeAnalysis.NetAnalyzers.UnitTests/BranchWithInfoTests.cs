// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.FlowAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace Microsoft.CodeAnalysis.NetAnalyzers.UnitTests
{
    [TestClass]
    public class BranchWithInfoTests
    {
        public TestContext TestContext { get; set; }

        [TestMethod]
        public void BranchesLeavingTheSameRegionShareLeavingRegionLocals()
        {
            var tree = CSharpSyntaxTree.ParseText("""
                class C
                {
                    static int M(int x)
                    {
                        int a = x;
                        if (a == 1) return 1;
                        int b = a + 1;
                        if (b == 2) return 2;
                        {
                            int c = b + 1;
                            if (c == 3) return 3;
                        }

                        return 0;
                    }
                }
                """, cancellationToken: TestContext.CancellationToken);
            var compilation = CSharpCompilation.Create("BranchWithInfo", new[] { tree },
                new[] { MetadataReference.CreateFromFile(typeof(object).Assembly.Location) },
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            var model = compilation.GetSemanticModel(tree);
            var method = tree.GetRoot(TestContext.CancellationToken).DescendantNodes().OfType<MethodDeclarationSyntax>().Single();
            var cfg = ControlFlowGraph.Create((IMethodBodyOperation)model.GetOperation(method, TestContext.CancellationToken),
                TestContext.CancellationToken);

            var branchesByOutermostLeavingRegion = cfg.Blocks
                .SelectMany(block => new[] { block.FallThroughSuccessor, block.ConditionalSuccessor })
                .Where(branch => branch is { LeavingRegions.IsEmpty: false })
                .GroupBy(branch => branch.LeavingRegions[^1])
                .ToArray();

            // All the returns leave the method's locals region, and the end of the nested block only leaves its own region.
            Assert.HasCount(2, branchesByOutermostLeavingRegion);
            Assert.IsGreaterThanOrEqualTo(4, branchesByOutermostLeavingRegion.Max(group => group.Count()));

            foreach (var branches in branchesByOutermostLeavingRegion)
            {
                var infos = branches.Select(branch => new BranchWithInfo(branch)).ToArray();
                foreach (var (branch, info) in branches.Zip(infos))
                {
                    Assert.AreSame(infos[0].LeavingRegionLocals, info.LeavingRegionLocals);
                    Assert.AreSame(infos[0].LeavingRegionFlowCaptures, info.LeavingRegionFlowCaptures);

                    var expectedRegions = branch.LeavingRegions.SelectMany(GetTransitiveNestedRegions).Distinct().ToArray();
                    AssertSetEqual(expectedRegions.SelectMany(region => region.Locals), info.LeavingRegionLocals);
                    AssertSetEqual(expectedRegions.SelectMany(region => region.CaptureIds), info.LeavingRegionFlowCaptures);
                }
            }

            static IEnumerable<ControlFlowRegion> GetTransitiveNestedRegions(ControlFlowRegion region)
                => new[] { region }.Concat(region.NestedRegions.SelectMany(GetTransitiveNestedRegions));
        }

        private static void AssertSetEqual<T>(IEnumerable<T> expected, IEnumerable<T> actual)
        {
            var expectedSet = expected.ToHashSet();
            var actualItems = actual.ToArray();
            Assert.HasCount(expectedSet.Count, actualItems);
            Assert.IsTrue(expectedSet.SetEquals(actualItems));
        }
    }
}
