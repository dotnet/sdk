// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using Microsoft.CodeAnalysis.Testing;
using Test.Utilities;
using VerifyCS = Test.Utilities.CSharpSecurityCodeFixVerifier<
    Microsoft.NetCore.Analyzers.Security.DoNotDisableHTTPHeaderChecking,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;

namespace Microsoft.NetCore.Analyzers.Security.UnitTests
{
    [TestClass]
    public class DoNotDisableHTTPHeaderCheckingTests
    {
        public TestContext TestContext { get; set; }

        [TestMethod]
        public async Task TestLiteralDiagnosticAsync()
        {
            await VerifyCSharpAnalyzerAsync("""

                using System;
                using System.Web.Configuration;

                class TestClass
                {
                    public void TestMethod()
                    {
                        var httpRuntimeSection = new HttpRuntimeSection();
                        httpRuntimeSection.EnableHeaderChecking = false;
                    }
                }
                """,
            GetCSharpResultAt(10, 9));
        }

        [TestMethod]
        public async Task TestConstantDiagnosticAsync()
        {
            await VerifyCSharpAnalyzerAsync("""

                using System;
                using System.Web.Configuration;

                class TestClass
                {
                    public void TestMethod()
                    {
                        const bool flag = false;
                        var httpRuntimeSection = new HttpRuntimeSection();
                        httpRuntimeSection.EnableHeaderChecking = flag;
                    }
                }
                """,
            GetCSharpResultAt(11, 9));
        }

        [TestMethod]
        public async Task TestPropertyInitializerDiagnosticAsync()
        {
            await VerifyCSharpAnalyzerAsync("""

                using System;
                using System.Web.Configuration;

                class TestClass
                {
                    public void TestMethod()
                    {
                        var httpRuntimeSection = new HttpRuntimeSection
                        {
                            EnableHeaderChecking = false
                        };
                    }
                }
                """,
            GetCSharpResultAt(11, 13));
        }

        //Ideally, we would generate a diagnostic in this case.
        [TestMethod]
        public async Task TestVariableNoDiagnosticAsync()
        {
            await VerifyCSharpAnalyzerAsync("""
                using System;
                using System.Web.Configuration;

                class TestClass
                {
                    public void TestMethod()
                    {
                        var flag = false;
                        var httpRuntimeSection = new HttpRuntimeSection();
                        httpRuntimeSection.EnableHeaderChecking = flag;
                    }
                }
                """);
        }

        [TestMethod]
        public async Task TestLiteralNoDiagnosticAsync()
        {
            await VerifyCSharpAnalyzerAsync("""
                using System;
                using System.Web.Configuration;

                class TestClass
                {
                    public void TestMethod()
                    {
                        var httpRuntimeSection = new HttpRuntimeSection();
                        httpRuntimeSection.EnableHeaderChecking = true;
                    }
                }
                """);
        }

        [TestMethod]
        public async Task TestConstantNoDiagnosticAsync()
        {
            await VerifyCSharpAnalyzerAsync("""
                using System;
                using System.Web.Configuration;

                class TestClass
                {
                    public void TestMethod()
                    {
                        const bool flag = true;
                        var httpRuntimeSection = new HttpRuntimeSection();
                        httpRuntimeSection.EnableHeaderChecking = flag;
                    }
                }
                """);
        }

        [TestMethod]
        public async Task TestPropertyInitializerNoDiagnosticAsync()
        {
            await VerifyCSharpAnalyzerAsync("""
                using System;
                using System.Web.Configuration;

                class TestClass
                {
                    public void TestMethod()
                    {
                        var httpRuntimeSection = new HttpRuntimeSection
                        {
                            EnableHeaderChecking = true
                        };
                    }
                }
                """);
        }

        private async Task VerifyCSharpAnalyzerAsync(string source, params DiagnosticResult[] expected)
        {
            var csharpTest = new VerifyCS.Test
            {
                ReferenceAssemblies = AdditionalMetadataReferences.DefaultWithSystemWeb,
                TestState =
                {
                    Sources = { source },
                },
            };

            csharpTest.ExpectedDiagnostics.AddRange(expected);

            await csharpTest.RunAsync(TestContext.CancellationToken);
        }

        private static DiagnosticResult GetCSharpResultAt(int line, int column)
#pragma warning disable RS0030 // Do not use banned APIs
            => VerifyCS.Diagnostic()
                .WithLocation(line, column);
#pragma warning restore RS0030 // Do not use banned APIs
    }
}
