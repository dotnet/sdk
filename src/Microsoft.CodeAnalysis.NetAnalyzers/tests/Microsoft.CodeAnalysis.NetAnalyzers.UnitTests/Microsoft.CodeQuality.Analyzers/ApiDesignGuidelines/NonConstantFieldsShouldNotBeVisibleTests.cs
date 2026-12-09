// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using Microsoft.CodeAnalysis.Testing;
using Test.Utilities;
using VerifyCS = Test.Utilities.CSharpCodeFixVerifier<
    Microsoft.CodeQuality.Analyzers.ApiDesignGuidelines.NonConstantFieldsShouldNotBeVisibleAnalyzer,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;
using VerifyVB = Test.Utilities.VisualBasicCodeFixVerifier<
    Microsoft.CodeQuality.Analyzers.ApiDesignGuidelines.NonConstantFieldsShouldNotBeVisibleAnalyzer,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;

namespace Microsoft.CodeQuality.Analyzers.ApiDesignGuidelines.UnitTests
{
    [TestClass]
    public class NonConstantFieldsShouldNotBeVisibleTests
    {
        public TestContext TestContext { get; set; }

        [TestMethod]
        public async Task DefaultVisibilityCSAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                public class A
                {
                    string field;
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task DefaultVisibilityVBAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""
                Public Class A
                    Dim field As System.String
                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task PublicVariableCSAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                public class A
                {
                    public string field;
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task PublicVariableVBAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""
                Public Class A
                    Public field As System.String
                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task ExternallyVisibleStaticVariableCSAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                public class A
                {
                    public static string field;
                }
                """, TestContext.CancellationToken, GetCSharpResultAt(4, 26));
        }

        [TestMethod, WorkItem(1432, "https://github.com/dotnet/roslyn-analyzers/issues/1432")]
        public async Task PublicNotExternallyVisibleStaticVariableCSAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                class A
                {
                    public static string field;
                }

                public class B
                {
                    private class C
                    {
                        public static string field;
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task ExternallyVisibleStaticVariableVBAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""

                Public Class A
                    Public Shared field as System.String
                End Class
                """, TestContext.CancellationToken, GetBasicResultAt(3, 19));
        }

        [TestMethod, WorkItem(1432, "https://github.com/dotnet/roslyn-analyzers/issues/1432")]
        public async Task PublicNotExternallyVisibleStaticVariableVBAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""
                Class A
                    Public Shared field as System.String
                End Class

                Public Class B
                    Private Class C
                        Public Shared field as System.String
                    End Class
                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task PublicStaticReadonlyVariableCSAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                public class A
                {
                    public static readonly string field;
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task PublicStaticReadonlyVariableVBAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""
                Public Class A
                    Public Shared ReadOnly field as System.String
                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task PublicConstVariableCSAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                public class A
                {
                    public const string field = "X";
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task PublicConstVariableVBAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""
                Public Class A
                    Public Const field as System.String = "X"
                End Class
                """, TestContext.CancellationToken);
        }

        private static DiagnosticResult GetCSharpResultAt(int line, int column)
#pragma warning disable RS0030 // Do not use banned APIs
            => VerifyCS.Diagnostic().WithLocation(line, column);
#pragma warning restore RS0030 // Do not use banned APIs

        private static DiagnosticResult GetBasicResultAt(int line, int column)
#pragma warning disable RS0030 // Do not use banned APIs
            => VerifyVB.Diagnostic().WithLocation(line, column);
#pragma warning restore RS0030 // Do not use banned APIs
    }
}
