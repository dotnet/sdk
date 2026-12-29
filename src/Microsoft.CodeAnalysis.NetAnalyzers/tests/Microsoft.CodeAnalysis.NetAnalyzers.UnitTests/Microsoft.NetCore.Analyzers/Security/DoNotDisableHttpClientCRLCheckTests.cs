// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Testing;
using Test.Utilities;
using VerifyCS = Test.Utilities.CSharpSecurityCodeFixVerifier<
    Microsoft.NetCore.Analyzers.Security.DoNotDisableHttpClientCRLCheck,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;

namespace Microsoft.NetCore.Analyzers.Security.UnitTests
{
    [TestProperty(Traits.DataflowAnalysis, Traits.Dataflow.PropertySetAnalysis)]
    [TestClass]
    public class DoNotDisableHttpClientCRLCheckTests
    {
        public TestContext TestContext { get; set; }

        private static readonly DiagnosticDescriptor DefinitelyRule = DoNotDisableHttpClientCRLCheck.DefinitelyDisableHttpClientCRLCheckRule;
        private static readonly DiagnosticDescriptor MaybeRule = DoNotDisableHttpClientCRLCheck.MaybeDisableHttpClientCRLCheckRule;

        private async Task VerifyCSharpWithDependenciesAsync(string source, params DiagnosticResult[] expected)
        {
            var csharpTest = new VerifyCS.Test
            {
                ReferenceAssemblies = AdditionalMetadataReferences.DefaultWithWinHttpHandler,
                TestCode = source,
            };

            csharpTest.ExpectedDiagnostics.AddRange(expected);

            await csharpTest.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task Test_WinHttpHandler_CheckCertificateRevocationList_NotSet_DefaultWrong_DefinitelyDiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""

                using System.Net.Http;

                class TestClass
                {
                    void TestMethod()
                    {
                        var winHttpHandler = new WinHttpHandler();
                        var httpClient = new HttpClient(winHttpHandler);
                    }
                }
                """,
                GetCSharpResultAt(9, 26, DefinitelyRule));
        }

        [TestMethod]
        public async Task Test_WinHttpHandler_CheckCertificateRevocationList_Wrong_DefinitelyDiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""

                using System.Net.Http;

                class TestClass
                {
                    void TestMethod()
                    {
                        var winHttpHandler = new WinHttpHandler();
                        winHttpHandler.CheckCertificateRevocationList = false;
                        var httpClient = new HttpClient(winHttpHandler);
                    }
                }
                """,
                GetCSharpResultAt(10, 26, DefinitelyRule));
        }

        [TestMethod]
        public async Task Test_HttpClientHandler_CheckCertificateRevocationList_Wrong_DefinitelyDiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""

                using System.Net.Http;

                class TestClass
                {
                    void TestMethod()
                    {
                        var httpClientHandler = new HttpClientHandler();
                        httpClientHandler.CheckCertificateRevocationList = false;
                        var httpClient = new HttpClient(httpClientHandler);
                    }
                }
                """,
                GetCSharpResultAt(10, 26, DefinitelyRule));
        }

        [TestMethod]
        public async Task Test_HttpClientWithHttpMessageHandlerAndBooleanParameters_WinHttpHandler_CheckCertificateRevocationList_Wrong_DefinitelyDiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""

                using System.Net.Http;

                class TestClass
                {
                    void TestMethod(bool disposeHandler)
                    {
                        var winHttpHandler = new WinHttpHandler();
                        winHttpHandler.CheckCertificateRevocationList = false;
                        var httpClient = new HttpClient(winHttpHandler, disposeHandler);
                    }
                }
                """,
                GetCSharpResultAt(10, 26, DefinitelyRule));
        }

        [TestMethod]
        public async Task Test_WinHttpHandler_PropertyInitializer_CheckCertificateRevocationList_Wrong_DefinitelyDiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""

                using System.Net.Http;

                class TestClass
                {
                    void TestMethod()
                    {
                        var winHttpHandler = new WinHttpHandler() { CheckCertificateRevocationList = false };
                        var httpClient = new HttpClient(winHttpHandler);
                    }
                }
                """,
                GetCSharpResultAt(9, 26, DefinitelyRule));
        }

        [TestMethod]
        public async Task Test_WinHttpHandler_CheckCertificateRevocationList_UnknownOrRight_MaybeDiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""

                using System;
                using System.Net.Http;

                class TestClass
                {
                    void TestMethod(bool checkCertificateRevocationList)
                    {
                        var winHttpHandler = new WinHttpHandler();
                        winHttpHandler.CheckCertificateRevocationList = checkCertificateRevocationList;
                        Random r = new Random();

                        if (r.Next(6) == 4)
                        {
                            winHttpHandler.CheckCertificateRevocationList = true;
                        }

                        var httpClient = new HttpClient(winHttpHandler);
                    }
                }
                """,
                GetCSharpResultAt(18, 26, MaybeRule));
        }

        [TestMethod]
        public async Task Test_WinHttpHandler_CheckCertificateRevocationList_Wrong_ServerCertificateValidationCallback_Null_DefinitelyDiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""

                using System.Net.Http;

                class TestClass
                {
                    void TestMethod()
                    {
                        var winHttpHandler = new WinHttpHandler();
                        winHttpHandler.CheckCertificateRevocationList = false;
                        winHttpHandler.ServerCertificateValidationCallback = null;
                        var httpClient = new HttpClient(winHttpHandler);
                    }
                }
                """,
                GetCSharpResultAt(11, 26, DefinitelyRule));
        }

        [TestMethod]
        public async Task Test_WinHttpHandler_CheckCertificateRevocationList_Wrong_ServerCertificateValidationCallback_MaybeNull_MaybeDiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""

                using System;
                using System.Net.Http;

                class TestClass
                {
                    void TestMethod()
                    {
                        var winHttpHandler = new WinHttpHandler();
                        winHttpHandler.CheckCertificateRevocationList = false;
                        Random r = new Random();

                        if (r.Next(6) == 4)
                        {
                            winHttpHandler.ServerCertificateValidationCallback = (HttpRequestMessage,X509Certificate2,X509Chain,SslPolicyErrors) => true;
                        }

                        var httpClient = new HttpClient(winHttpHandler);
                    }
                }
                """,
                GetCSharpResultAt(18, 26, MaybeRule));
        }

        [TestMethod]
        public async Task Test_WinHttpHandler_CheckCertificateRevocationList_Wrong_ServerCertificateValidationCallback_NotNull_DefinitelyDiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""
                using System;
                using System.Net.Http;

                class TestClass
                {
                    void TestMethod()
                    {
                        var winHttpHandler = new WinHttpHandler();
                        winHttpHandler.CheckCertificateRevocationList = false;
                        winHttpHandler.ServerCertificateValidationCallback = (HttpRequestMessage,X509Certificate2,X509Chain,SslPolicyErrors) => true;
                        var httpClient = new HttpClient(winHttpHandler);
                    }
                }
                """);
        }

        [TestMethod]
        public async Task Test_WinHttpHandler_CheckCertificateRevocationList_UnknownOrWrong_MaybeDiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""

                using System;
                using System.Net.Http;

                class TestClass
                {
                    void TestMethod(bool checkCertificateRevocationList)
                    {
                        var winHttpHandler = new WinHttpHandler();
                        winHttpHandler.CheckCertificateRevocationList = checkCertificateRevocationList;
                        Random r = new Random();

                        if (r.Next(6) == 4)
                        {
                            winHttpHandler.CheckCertificateRevocationList = false;
                        }

                        var httpClient = new HttpClient(winHttpHandler);
                    }
                }
                """,
                GetCSharpResultAt(18, 26, MaybeRule));
        }

        [TestMethod]
        public async Task Test_WinHttpHandler_CheckCertificateRevocationList_WrongOrRight_MaybeDiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""

                using System;
                using System.Net.Http;

                class TestClass
                {
                    void TestMethod()
                    {
                        var winHttpHandler = new WinHttpHandler();
                        winHttpHandler.CheckCertificateRevocationList = false;
                        Random r = new Random();

                        if (r.Next(6) == 4)
                        {
                            winHttpHandler.CheckCertificateRevocationList = true;
                        }

                        var httpClient = new HttpClient(winHttpHandler);
                    }
                }
                """,
                GetCSharpResultAt(18, 26, MaybeRule));
        }

        [TestMethod]
        public async Task Test_DerivedClassOfHttpClient_DefinitelyDiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""

                using System.Net.Http;

                class DerivedClass : HttpClient
                {
                    public DerivedClass (HttpMessageHandler handler)
                    {
                    }
                }

                class TestClass
                {
                    void TestMethod()
                    {
                        var winHttpHandler = new WinHttpHandler();
                        winHttpHandler.CheckCertificateRevocationList = false;
                        var derivedClass = new DerivedClass(winHttpHandler);
                    }
                }
                """,
                GetCSharpResultAt(17, 28, DefinitelyRule));
        }

        [TestMethod]
        public async Task Test_HttpClientConstructorWithoutParameter_handlerSetByDefault_NoDiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""
                using System.Net.Http;

                class TestClass
                {
                    void TestMethod()
                    {
                        var winHttpHandler = new WinHttpHandler();
                        winHttpHandler.CheckCertificateRevocationList = false;
                        var httpClient = new HttpClient();
                    }
                }
                """);
        }

        [TestMethod]
        public async Task Test_WinHttpHandler_CheckCertificateRevocationList_Right_NoDiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""
                using System.Net.Http;

                class TestClass
                {
                    void TestMethod()
                    {
                        var winHttpHandler = new WinHttpHandler();
                        winHttpHandler.CheckCertificateRevocationList = true;
                        var httpClient = new HttpClient(winHttpHandler);
                    }
                }
                """);
        }

        [TestMethod]
        public async Task Test_WinHttpHandler_CheckCertificateRevocationList_Unknown_NoDiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""
                using System.Net.Http;

                class TestClass
                {
                    void TestMethod(bool checkCertificateRevocationList)
                    {
                        var winHttpHandler = new WinHttpHandler();
                        winHttpHandler.CheckCertificateRevocationList = checkCertificateRevocationList;
                        var httpClient = new HttpClient(winHttpHandler);
                    }
                }
                """);
        }

        private static DiagnosticResult GetCSharpResultAt(int line, int column, DiagnosticDescriptor rule)
#pragma warning disable RS0030 // Do not use banned APIs
            => VerifyCS.Diagnostic(rule)
                .WithLocation(line, column);
#pragma warning restore RS0030 // Do not use banned APIs
    }
}
