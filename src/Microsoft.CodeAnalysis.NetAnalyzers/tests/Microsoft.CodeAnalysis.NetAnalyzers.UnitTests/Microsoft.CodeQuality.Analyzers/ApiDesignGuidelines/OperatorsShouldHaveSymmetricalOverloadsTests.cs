// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using Microsoft.CodeAnalysis.Testing;
using Test.Utilities;
using VerifyCS = Test.Utilities.CSharpCodeFixVerifier<
    Microsoft.CodeQuality.Analyzers.ApiDesignGuidelines.OperatorsShouldHaveSymmetricalOverloadsAnalyzer,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;

namespace Microsoft.CodeQuality.Analyzers.ApiDesignGuidelines.UnitTests
{
    [TestClass]
    public class OperatorsShouldHaveSymmetricalOverloadsTests
    {
        public TestContext TestContext { get; set; }

        [TestMethod]
        public async Task CSharpTestMissingEqualityAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                public class A
                {
                    public static bool operator{|CS0216:==|}(A a1, A a2) { return false; }
                }
                """, TestContext.CancellationToken,
                GetCSharpResultAt(4, 32, "A", "==", "!="));
        }

        [TestMethod]
        public async Task CSharpTestMissingInequalityAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                public class A
                {
                    public static bool operator{|CS0216:!=|}(A a1, A a2) { return false; }
                }
                """, TestContext.CancellationToken,
                GetCSharpResultAt(4, 32, "A", "!=", "=="));
        }

        [TestMethod, WorkItem(1432, "https://github.com/dotnet/roslyn-analyzers/issues/1432")]
        public async Task CSharpTestMissingEquality_InternalAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                class A
                {
                    public static bool operator{|CS0216:==|}(A a1, A a2) { return false; }
                }

                public class B
                {
                    private class C
                    {
                        public static bool operator{|CS0216:==|}(C a1, C a2) { return false; }
                    }

                    public class D
                    {
                        internal static bool operator{|CS0216:{|CS0558:==|}|}(D a1, D a2) { return false; }
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod, WorkItem(1432, "https://github.com/dotnet/roslyn-analyzers/issues/1432")]
        public async Task CSharpTestMissingInequality_InternalAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                class A
                {
                    public static bool operator{|CS0216:!=|}(A a1, A a2) { return false; }
                }

                public class B
                {
                    private class C
                    {
                        public static bool operator{|CS0216:!=|}(C a1, C a2) { return false; }
                    }

                    public class D
                    {
                        internal static bool operator{|CS0216:{|CS0558:!=|}|}(D a1, D a2) { return false; }
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CSharpTestBothEqualityOperatorsAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                public class A
                {
                    public static bool operator==(A a1, A a2) { return false; }
                    public static bool operator!=(A a1, A a2) { return false; }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CSharpTestMissingLessThanAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                public class A
                {
                    public static bool operator{|CS0216:<|}(A a1, A a2) { return false; }   // error CS0216: The operator requires a matching operator '>' to also be defined
                }
                """, TestContext.CancellationToken,
                GetCSharpResultAt(4, 32, "A", "<", ">"));
        }

        [TestMethod]
        public async Task CSharpTestNotMissingLessThanAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                public class A
                {
                    public static bool operator<(A a1, A a2) { return false; }
                    public static bool operator>(A a1, A a2) { return false; }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CSharpTestMissingLessThanOrEqualToAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                public class A
                {
                    public static bool operator{|CS0216:<=|}(A a1, A a2) { return false; }
                }
                """, TestContext.CancellationToken,
                GetCSharpResultAt(4, 32, "A", "<=", ">="));
        }

        [TestMethod]
        public async Task CSharpTestNotMissingLessThanOrEqualToAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                public class A
                {
                    public static bool operator<=(A a1, A a2) { return false; }
                    public static bool operator>=(A a1, A a2) { return false; }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CSharpTestOperatorTypeAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                public class A
                {
                    /* We intentionally declare invalid methods for this test */

                    public static bool operator{|CS0216:==|}(A a1, int a2) { return false; }
                    public static bool operator{|CS0216:!=|}(A a1, string a2) { return false; }
                }
                """, TestContext.CancellationToken,
                GetCSharpResultAt(6, 32, "A", "==", "!="),
                GetCSharpResultAt(7, 32, "A", "!=", "=="));
        }

        private static DiagnosticResult GetCSharpResultAt(int line, int column, params string[] arguments)
#pragma warning disable RS0030 // Do not use banned APIs
            => VerifyCS.Diagnostic()
                .WithLocation(line, column)
#pragma warning restore RS0030 // Do not use banned APIs
                .WithArguments(arguments);
    }
}
