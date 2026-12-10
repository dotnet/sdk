// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using Microsoft.CodeAnalysis.Testing;
using VerifyCS = Test.Utilities.CSharpSecurityCodeFixVerifier<
    Microsoft.NetCore.Analyzers.Security.SetHttpOnlyForHttpCookie,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;

namespace Microsoft.NetCore.Analyzers.Security.UnitTests
{
    [TestClass]
    public class SetHttpOnlyForHttpCookieTests
    {
        public TestContext TestContext { get; set; }

        protected async Task VerifyCSharpWithDependenciesAsync(string source, params DiagnosticResult[] expected)
        {
            string httpCookieCSharpSourceCode = """

                namespace System.Web
                {
                    public sealed class HttpCookie
                    {
                        public HttpCookie (string name)
                        {
                        }

                        public HttpCookie (string name, string value)
                        {
                        }
                        
                        public bool HttpOnly { get; set; }
                    }
                }
                """;
            var csharpTest = new VerifyCS.Test
            {
                TestState =
                {
                    Sources = { source, httpCookieCSharpSourceCode }
                },
            };

            csharpTest.ExpectedDiagnostics.AddRange(expected);

            await csharpTest.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task Test_AssignHttpOnlyWithFalse_DiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""

                using System.Web;

                class TestClass
                {
                    public void TestMethod()
                    {
                        var httpCookie = new HttpCookie("cookieName");
                        httpCookie.HttpOnly = false;
                    }
                }
                """,
            GetCSharpResultAt(9, 9));
        }

        [TestMethod]
        public async Task Test_AssignHttpOnlyWithFalsePossibly_DiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""

                using System;
                using System.Web;

                class TestClass
                {
                    public void TestMethod()
                    {
                        var httpCookie = new HttpCookie("cookieName");
                        Random r = new Random();

                        if (r.Next(6) == 4)
                        {
                            httpCookie.HttpOnly = false;
                        }
                    }
                }
                """,
            GetCSharpResultAt(14, 13));
        }

        [TestMethod]
        public async Task Test_ReturnHttpCookieWithFalseHttpOnly_DiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""

                using System.Web;

                class TestClass
                {
                    public HttpCookie TestMethod(HttpCookie httpCookie)
                    {
                        httpCookie.HttpOnly = false;

                        return httpCookie;
                    }
                }
                """,
            GetCSharpResultAt(8, 9));
        }

        [TestMethod]
        public async Task Test_ReturnHttpCookie_WithoutSettingHttpOnly_DiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""

                using System.Web;

                class TestClass
                {
                    public HttpCookie TestMethod()
                    {
                        var httpCookie = new HttpCookie("cookieName");

                        return httpCookie;
                    }
                }
                """,
            GetCSharpResultAt(10, 16));
        }

        [TestMethod]
        public async Task Test_PassHttpCookieAsAParamter_WithoutSettingHttpOnly_DiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""

                using System.Web;

                class TestClass
                {
                    public void TestMethod()
                    {
                        var httpCookie = new HttpCookie("cookieName");
                        TestMethod2(httpCookie);
                    }

                    public void TestMethod2(HttpCookie httpCookie)
                    {
                    }
                }
                """,
            GetCSharpResultAt(9, 21));
        }

        [TestMethod]
        public async Task Test_PassHttpCookieAsAParamter_WithSettingHttpOnlyAsFalse_DiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""

                using System.Web;

                class TestClass
                {
                    public void TestMethod()
                    {
                        var httpCookie = new HttpCookie("cookieName");
                        httpCookie.HttpOnly = false;
                        TestMethod2(httpCookie);
                    }

                    public void TestMethod2(HttpCookie httpCookie)
                    {
                    }
                }
                """,
            GetCSharpResultAt(9, 9));
        }

        [TestMethod]
        public async Task Test_PassHttpCookieAsAParamter_WithSettingHttpOnlyAsFalsePossibly_DiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""

                using System;
                using System.Web;

                class TestClass
                {
                    public void TestMethod()
                    {
                        var httpCookie = new HttpCookie("cookieName");
                        Random r = new Random();

                        if (r.Next(6) == 4)
                        {
                            httpCookie.HttpOnly = false;
                        }

                        TestMethod2(httpCookie);
                    }

                    public void TestMethod2(HttpCookie httpCookie)
                    {
                    }
                }
                """,
            GetCSharpResultAt(14, 13));
        }

        [TestMethod]
        public async Task Test_CreateHttpCookieWithNullArguments_NoDiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""
                using System.Web;

                class TestClass
                {
                    public void TestMethod()
                    {
                        var httpCookie = new HttpCookie(null, null);
                    }
                }
                """);
        }

        [TestMethod]
        public async Task Test_AssignHttpOnlyWithTrue_NoDiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""
                using System.Web;

                class TestClass
                {
                    public void TestMethod()
                    {
                        var httpCookie = new HttpCookie("cookieName");
                        httpCookie.HttpOnly = true;
                    }
                }
                """);
        }

        [TestMethod]
        public async Task Test_JustObjectCreation_NoDiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""
                using System.Web;

                class TestClass
                {
                    public void TestMethod()
                    {
                        var httpCookie = new HttpCookie("cookieName");
                    }
                }
                """);
        }

        [TestMethod]
        public async Task Test_AssignHttpOnlyWithTruePossibly_NoDiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""
                using System;
                using System.Web;

                class TestClass
                {
                    public void TestMethod()
                    {
                        var httpCookie = new HttpCookie("cookieName");
                        Random r = new Random();

                        if (r.Next(6) == 4)
                        {
                            httpCookie.HttpOnly = true;
                        }
                    }
                }
                """);
        }

        [TestMethod]
        public async Task Test_ReturnHttpCookieWithUnkownHttpOnly_NoDiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""
                using System.Web;

                class TestClass
                {
                    public HttpCookie TestMethod(HttpCookie httpCookie)
                    {
                        return httpCookie;
                    }
                }
                """);
        }

        [TestMethod]
        public async Task Test_ReturnHttpCookieWithTrueHttpOnly_NoDiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""
                using System.Web;

                class TestClass
                {
                    public HttpCookie TestMethod(HttpCookie httpCookie)
                    {
                        httpCookie.HttpOnly = true;

                        return httpCookie;
                    }
                }
                """);
        }

        [TestMethod]
        public async Task Test_PassHttpCookieAsAParamter_WithSettingHttpOnlyAsTrue_NoDiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""
                using System.Web;

                class TestClass
                {
                    public void TestMethod()
                    {
                        var httpCookie = new HttpCookie("cookieName");
                        httpCookie.HttpOnly = true;
                        TestMethod2(httpCookie);
                    }

                    public HttpCookie TestMethod2(HttpCookie httpCookie)
                    {
                        return httpCookie;
                    }
                }
                """);
        }

        [TestMethod]
        public async Task Test_PassHttpCookieAsAParamter_WithSettingHttpOnlyAsTruePossibly_NoDiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""
                using System;
                using System.Web;

                class TestClass
                {
                    public void TestMethod()
                    {
                        var httpCookie = new HttpCookie("cookieName");
                        Random r = new Random();

                        if (r.Next(6) == 4)
                        {
                            httpCookie.HttpOnly = true;
                        }

                        TestMethod2(httpCookie);
                    }

                    public void TestMethod2(HttpCookie httpCookie)
                    {
                    }
                }
                """);
        }

        [TestMethod]
        public async Task Test_PassHttpCookieWithNullValue_NoDiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""
                using System.Web;

                class TestClass
                {
                    public void TestMethod()
                    {
                        TestMethod2(null);
                    }

                    public void TestMethod2(HttpCookie httpCookie)
                    {
                    }
                }
                """);
        }

        [TestMethod]
        public async Task Test_ReturnNull_NoDiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""
                using System.Web;

                class TestClass
                {
                    public HttpCookie TestMethod(HttpCookie httpCookie)
                    {
                        return null;
                    }
                }
                """);
        }

        private static DiagnosticResult GetCSharpResultAt(int line, int column)
#pragma warning disable RS0030 // Do not use banned APIs
           => VerifyCS.Diagnostic()
               .WithLocation(line, column);
#pragma warning restore RS0030 // Do not use banned APIs
    }
}
