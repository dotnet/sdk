// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using Microsoft.CodeAnalysis.Testing;
using VerifyCS = Test.Utilities.CSharpSecurityCodeFixVerifier<
    Microsoft.NetCore.Analyzers.Security.DoNotDisableRequestValidation,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;

namespace Microsoft.NetCore.Analyzers.Security.UnitTests
{
    [TestClass]
    public class DoNotDisableRequestValidationTests
    {
        public TestContext TestContext { get; set; }

        private async Task VerifyCSharpWithDependenciesAsync(string source, params DiagnosticResult[] expected)
        {
            string validateInputAttributeCSharpSourceCode = """

                namespace System.Web.Mvc
                {
                    [System.AttributeUsage(System.AttributeTargets.Class | System.AttributeTargets.Method, AllowMultiple=false, Inherited=true)]
                    public class ValidateInputAttribute : System.Attribute
                    {
                        public ValidateInputAttribute (bool enableValidation)
                        {
                        }
                    }
                }
                """;
            var csharpTest = new VerifyCS.Test
            {
                TestState =
                {
                    Sources = { source, validateInputAttributeCSharpSourceCode }
                },
            };

            csharpTest.ExpectedDiagnostics.AddRange(expected);

            await csharpTest.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task TestLiteralAtActionLevelDiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""

                using System.Web.Mvc;

                class TestControllerClass
                {
                    [ValidateInput(false)]
                    public void TestActionMethod()
                    {
                    }
                }
                """,
            GetCSharpResultAt(7, 17, "TestActionMethod"));
        }

        [TestMethod]
        public async Task TestConstAtActionLevelDiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""

                using System.Web.Mvc;

                class TestControllerClass
                {
                    private const bool flag = false;

                    [ValidateInput(flag)]
                    public void TestActionMethod()
                    {
                    }
                }
                """,
            GetCSharpResultAt(9, 17, "TestActionMethod"));
        }

        [TestMethod]
        public async Task TestLiteralAtControllerLevelDiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""

                using System.Web.Mvc;

                [ValidateInput(false)]
                class TestControllerClass
                {
                    public void TestActionMethod()
                    {
                    }
                }
                """,
            GetCSharpResultAt(5, 7, "TestControllerClass"));
        }

        [TestMethod]
        public async Task TestSetBothControllerLevelAndActionLevelDiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""

                using System.Web.Mvc;

                [ValidateInput(true)]
                class TestControllerClass
                {
                    [ValidateInput(false)]
                    public void TestActionMethod()
                    {
                    }
                }
                """,
            GetCSharpResultAt(8, 17, "TestActionMethod"));
        }

        [TestMethod]
        public async Task TestLiteralAtActionLevelNoDiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""
                using System.Web.Mvc;

                class TestControllerClass
                {
                    [ValidateInput(true)]
                    public void TestActionMethod()
                    {
                    }
                }
                """);
        }

        [TestMethod]
        public async Task TestConstAtActionLevelNoDiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""
                using System.Web.Mvc;

                class TestControllerClass
                {
                    private const bool flag = true;

                    [ValidateInput(flag)]
                    public void TestActionMethod()
                    {
                    }
                }
                """);
        }

        [TestMethod]
        public async Task TestLiteralAtControllerLevelNoDiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""
                using System.Web.Mvc;

                [ValidateInput(true)]
                class TestControllerClass
                {
                    public void TestActionMethod()
                    {
                    }
                }
                """);
        }

        [TestMethod]
        public async Task TestSetBothControllerLevelAndActionLevelNoDiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""
                using System.Web.Mvc;

                [ValidateInput(false)]
                class TestControllerClass
                {
                    [ValidateInput(true)]
                    public void TestActionMethod()
                    {
                    }
                }
                """);
        }

        [TestMethod]
        public async Task TestWithoutValidateInputAttributeNoDiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""
                using System.Web.Mvc;

                class TestControllerClass
                {
                    public void TestActionMethod()
                    {
                    }
                }
                """);
        }

        private static DiagnosticResult GetCSharpResultAt(int line, int column, params string[] arguments)
#pragma warning disable RS0030 // Do not use banned APIs
            => VerifyCS.Diagnostic()
                .WithLocation(line, column)
#pragma warning restore RS0030 // Do not use banned APIs
                .WithArguments(arguments);
    }
}
