// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using Microsoft.CodeAnalysis.Testing;
using Test.Utilities;
using VerifyCS = Test.Utilities.CSharpCodeFixVerifier<
    Microsoft.NetCore.Analyzers.Performance.UseSpanBasedStringSplitAnalyzer,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;
using VerifyVB = Test.Utilities.VisualBasicCodeFixVerifier<
    Microsoft.NetCore.Analyzers.Performance.UseSpanBasedStringSplitAnalyzer,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;

namespace Microsoft.NetCore.Analyzers.Performance.UnitTests
{
    [TestClass]
    public class UseSpanBasedStringSplitTests
    {
        public TestContext TestContext { get; set; }

        [TestMethod]
        [DataRow("s.Split(',', 2)", "Split")]
        [DataRow("s.Split(',', 2, StringSplitOptions.TrimEntries)", "Split")]
        [DataRow("s.Split(\", \", 2, StringSplitOptions.None)", "Split")]
        [DataRow("s.Split(new[] { ',', ';' }, 2)", "SplitAny")]
        [DataRow("s.Split(new[] { ',', ';' }, 2, StringSplitOptions.RemoveEmptyEntries)", "SplitAny")]
        [DataRow("s.Split(new[] { \", \", \"; \" }, 2, StringSplitOptions.None)", "SplitAny")]
        public Task CSharp_CountedSplit_ReportsDiagnostic(string call, string replacement)
        {
            string code = $$"""
                using System;

                public class C
                {
                    public string[] M(string s) => {|#0:{{call}}|};
                }
                """;

            return VerifyCSharpAsync(code, VerifyCS.Diagnostic().WithLocation(0).WithArguments(replacement));
        }

        [TestMethod]
        public Task CSharp_NonConstantCount_ReportsDiagnostic()
        {
            const string code = """
                public class C
                {
                    public string[] M(string s, int count) => [|s.Split(',', count)|];
                }
                """;

            return VerifyCSharpAsync(code);
        }

        [TestMethod]
        public Task CSharp_NamedAndReorderedArguments_ReportsDiagnostic()
        {
            const string code = """
                public class C
                {
                    public string[] M(string s) => [|s.Split(count: 2, separator: ',')|];
                }
                """;

            return VerifyCSharpAsync(code);
        }

        [TestMethod]
        public Task CSharp_CountedSplitNestedInExpression_ReportsDiagnostic()
        {
            const string code = """
                using System;

                public class C
                {
                    public void M(string s)
                    {
                        Console.WriteLine([|s.Split('=', 2)|][1]);
                        foreach (var part in [|s.Split(';', 3)|])
                        {
                        }
                    }
                }
                """;

            return VerifyCSharpAsync(code);
        }

        [TestMethod]
        [DataRow("s.Split(',')")]
        [DataRow("s.Split(',', StringSplitOptions.RemoveEmptyEntries)")]
        [DataRow("s.Split(new[] { ',', ';' })")]
        [DataRow("s.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries)")]
        [DataRow("s.Split(\", \", StringSplitOptions.None)")]
        [DataRow("s.Split(new[] { \", \" }, StringSplitOptions.None)")]
        public Task CSharp_UncountedSplit_NoDiagnostic(string call)
        {
            string code = $$"""
                using System;

                public class C
                {
                    public string[] M(string s) => {{call}};
                }
                """;

            return VerifyCSharpAsync(code);
        }

        [TestMethod]
        [DataRow("s.Split(',', int.MaxValue)")]
        [DataRow("s.Split(new[] { \", \" }, int.MaxValue, StringSplitOptions.RemoveEmptyEntries)")]
        [DataRow("s.Split(',', Int32.MaxValue, StringSplitOptions.None)")]
        public Task CSharp_UnboundedCount_NoDiagnostic(string call)
        {
            string code = $$"""
                using System;

                public class C
                {
                    public string[] M(string s) => {{call}};
                }
                """;

            return VerifyCSharpAsync(code);
        }

        [TestMethod]
        public Task CSharp_SplitOnOtherType_NoDiagnostic()
        {
            const string code = """
                public class Splitter
                {
                    public string[] Split(char separator, int count) => null;
                }

                public class C
                {
                    public string[] M(Splitter s) => s.Split(',', 2);
                }
                """;

            return VerifyCSharpAsync(code);
        }

        [TestMethod]
        public Task CSharp_SplitInExpressionTree_NoDiagnostic()
        {
            // Expression trees cannot contain the Span<Range> that the span-based replacement requires.
            const string code = """
                using System;
                using System.Linq.Expressions;

                public class C
                {
                    public Expression<Func<string, string>> M() => s => s.Split(new[] { ',' }, 2)[0];
                }
                """;

            return VerifyCSharpAsync(code);
        }

        [TestMethod]
        public Task CSharp_SplitInLambdaNestedInExpressionTree_NoDiagnostic()
        {
            const string code = """
                using System;
                using System.Linq;
                using System.Linq.Expressions;

                public class C
                {
                    public Expression<Func<string[], bool>> M() => items => items.Any(s => s.Split(new[] { ',' }, 2)[0] == "a");
                }
                """;

            return VerifyCSharpAsync(code);
        }

        [TestMethod]
        public Task CSharp_SpanBasedSplitUnavailable_NoDiagnostic()
        {
            // MemoryExtensions.Split(ReadOnlySpan<char>, Span<Range>, ...) was added in .NET 8.
            const string code = """
                using System;

                public class C
                {
                    public string[] M(string s) => s.Split(',', 2, StringSplitOptions.None);
                }
                """;

            return new VerifyCS.Test
            {
                TestCode = code,
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60,
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        public Task VB_CountedSplit_NoDiagnostic()
        {
            // Visual Basic cannot use the Span<Range> that the span-based replacement requires.
            const string code = """
                Public Class C
                    Public Function M(s As String) As String()
                        Return s.Split(","c, 2)
                    End Function
                End Class
                """;

            return new VerifyVB.Test
            {
                TestCode = code,
                ReferenceAssemblies = ReferenceAssemblies.Net.Net80,
            }.RunAsync(TestContext.CancellationToken);
        }

        private Task VerifyCSharpAsync(string code, params DiagnosticResult[] expected)
        {
            var test = new VerifyCS.Test
            {
                TestCode = code,
                ReferenceAssemblies = ReferenceAssemblies.Net.Net80,
            };

            test.ExpectedDiagnostics.AddRange(expected);
            return test.RunAsync(TestContext.CancellationToken);
        }
    }
}
