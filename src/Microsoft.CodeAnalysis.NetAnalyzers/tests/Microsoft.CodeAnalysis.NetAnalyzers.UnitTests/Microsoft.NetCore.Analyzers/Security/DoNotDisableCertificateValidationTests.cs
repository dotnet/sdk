// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using Microsoft.CodeAnalysis.Testing;
using VerifyCS = Test.Utilities.CSharpSecurityCodeFixVerifier<
    Microsoft.NetCore.Analyzers.Security.DoNotDisableCertificateValidation,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;
using VerifyVB = Test.Utilities.VisualBasicSecurityCodeFixVerifier<
    Microsoft.NetCore.Analyzers.Security.DoNotDisableCertificateValidation,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;

namespace Microsoft.NetCore.Analyzers.Security.UnitTests
{
    [TestClass]
    public class DoNotDisableCertificateValidationTests
    {
        public TestContext TestContext { get; set; }

        [TestMethod]
        public async Task TestLambdaDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System.Net;

                class TestClass
                {
                    public void TestMethod()
                    {
                        ServicePointManager.ServerCertificateValidationCallback += (a, b, c, d) => { return true; };
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(8, 68));
        }

        [TestMethod]
        public async Task TestLambdaWithLiteralValueDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System.Net;

                class TestClass
                {
                    public void TestMethod()
                    {
                        ServicePointManager.ServerCertificateValidationCallback += (a, b, c, d) => true;
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(8, 68));
        }

        [TestMethod]
        public async Task TestAnonymousMethodDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System.Net;

                class TestClass
                {
                    public void TestMethod()
                    {
                        ServicePointManager.ServerCertificateValidationCallback += delegate { return true; };
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(8, 68));
        }

        [TestMethod]
        public async Task TestDelegateCreationLocalFunctionDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System.Net;
                using System.Net.Security;
                using System.Security.Cryptography.X509Certificates;

                class TestClass
                {
                    public void TestMethod()
                    {
                        ServicePointManager.ServerCertificateValidationCallback = new RemoteCertificateValidationCallback(AcceptAllCertifications);

                        bool AcceptAllCertifications(
                                  object sender,
                                  X509Certificate certificate,
                                  X509Chain chain,
                                  SslPolicyErrors sslPolicyErrors)
                        {
                            return true;
                        }
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(10, 67));
        }

        [TestMethod]
        public async Task TestDelegateCreationDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System.Net;
                using System.Net.Security;
                using System.Security.Cryptography.X509Certificates;

                class TestClass
                {
                    public bool AcceptAllCertifications(
                          object sender,
                          X509Certificate certificate,
                          X509Chain chain,
                          SslPolicyErrors sslPolicyErrors)
                    {
                        return true;
                    }

                    public void TestMethod()
                    {
                        ServicePointManager.ServerCertificateValidationCallback = new RemoteCertificateValidationCallback(AcceptAllCertifications);
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(19, 67));

            await VerifyVB.VerifyAnalyzerAsync("""

                Imports System.Net
                Imports System.Net.Security
                Imports System.Security.Cryptography.X509Certificates

                Namespace TestNamespace
                    Class TestClass
                        Sub TestMethod()
                            System.Net.ServicePointManager.ServerCertificateValidationCallback = New System.Net.Security.RemoteCertificateValidationCallback(AddressOf AcceptAllCertifications)
                        End Sub

                        Function AcceptAllCertifications(ByVal sender As Object, ByVal certification As System.Security.Cryptography.X509Certificates.X509Certificate, ByVal chain As System.Security.Cryptography.X509Certificates.X509Chain, ByVal sslPolicyErrors As System.Net.Security.SslPolicyErrors) As Boolean
                            Return True
                        End Function
                    End Class
                End Namespace
                """, TestContext.CancellationToken,
            GetBasicResultAt(9, 82));
        }

        [TestMethod]
        public async Task TestDelegateCreationNormalMethodWithLambdaDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System.Net;
                using System.Net.Security;
                using System.Security.Cryptography.X509Certificates;

                class TestClass
                {
                    public bool AcceptAllCertifications(
                          object sender,
                          X509Certificate certificate,
                          X509Chain chain,
                          SslPolicyErrors sslPolicyErrors) => true;

                    public void TestMethod()
                    {
                        ServicePointManager.ServerCertificateValidationCallback = new RemoteCertificateValidationCallback(AcceptAllCertifications);
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(16, 67));
        }

        [TestMethod]
        public async Task TestDelegatedMethodFromDifferentAssemblyNoDiagnosticAsync()
        {
            string source1 = """
                using System.Net.Security;
                using System.Security.Cryptography.X509Certificates;

                namespace AcceptAllCertificationsNamespace
                {
                    public class AcceptAllCertificationsClass
                    {
                        public static bool AcceptAllCertifications(
                            object sender,
                            X509Certificate certificate,
                            X509Chain chain,
                            SslPolicyErrors sslPolicyErrors)
                        {
                            return true;
                        }
                    }
                }
                """;

            var source2 = """
                using System.Net;
                using System.Net.Security;
                using AcceptAllCertificationsNamespace;

                class TestClass
                {
                    public void TestMethod()
                    {
                        ServicePointManager.ServerCertificateValidationCallback = new RemoteCertificateValidationCallback(AcceptAllCertificationsClass.AcceptAllCertifications);
                    }
                }
                """;

            await new VerifyCS.Test
            {
                TestState =
                {
                    Sources = { source2 },
                    AdditionalProjects =
                    {
                        ["DependencyProject"] =
                        {
                            Sources = { ("Dependency.cs", source1) },
                        },
                    },
                    AdditionalProjectReferences = { "DependencyProject" },
                },
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task TestDelegatedMethodFromLocalFromDifferentAssemblyNoDiagnosticAsync()
        {
            string source1 = """
                using System.Net.Security;
                using System.Security.Cryptography.X509Certificates;

                namespace AcceptAllCertificationsNamespace
                {
                    public class AcceptAllCertificationsClass
                    {
                        public static bool AcceptAllCertifications2(
                            object sender,
                            X509Certificate certificate,
                            X509Chain chain,
                            SslPolicyErrors sslPolicyErrors)
                        {
                            return true;
                        }
                    }

                }
                """;

            var source2 = """
                using System.Net;
                using System.Net.Security;
                using System.Security.Cryptography.X509Certificates;
                using AcceptAllCertificationsNamespace;

                class TestClass
                {
                    public bool AcceptAllCertifications(
                          object sender,
                          X509Certificate certificate,
                          X509Chain chain,
                          SslPolicyErrors sslPolicyErrors)
                    {
                        return AcceptAllCertificationsClass.AcceptAllCertifications2(sender, certificate, chain, sslPolicyErrors);
                    }

                    public void TestMethod()
                    {
                        ServicePointManager.ServerCertificateValidationCallback = new RemoteCertificateValidationCallback(AcceptAllCertifications);
                    }
                }
                """;

            await new VerifyCS.Test
            {
                TestState =
                {
                    Sources = { source2 },
                    AdditionalProjects =
                    {
                        ["DependencyProject"] =
                        {
                            Sources = { ("Dependency.cs", source1) },
                        },
                    },
                    AdditionalProjectReferences = { "DependencyProject" },
                },
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task TestLambdaNoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System.Net;

                class TestClass
                {
                    public void TestMethod()
                    {
                        ServicePointManager.ServerCertificateValidationCallback += (a, b, c, d) => { if(a != null) {return true;} return false;};
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task TestLambdaWithLiteralValueNoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System.Net;

                class TestClass
                {
                    public void TestMethod()
                    {
                        ServicePointManager.ServerCertificateValidationCallback += (a, b, c, d) => false;
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task TestAnonymousMethodNoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System.Net;

                class TestClass
                {
                    public void TestMethod()
                    {
                        ServicePointManager.ServerCertificateValidationCallback += delegate { return false; };
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task TestDelegateCreationLocalFunctionNoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System.Net;
                using System.Net.Security;
                using System.Security.Cryptography.X509Certificates;

                class TestClass
                {
                    public void TestMethod()
                    {
                        ServicePointManager.ServerCertificateValidationCallback = new RemoteCertificateValidationCallback(AcceptAllCertifications);

                        bool AcceptAllCertifications(
                                  object sender,
                                  X509Certificate certificate,
                                  X509Chain chain,
                                  SslPolicyErrors sslPolicyErrors)
                        {
                            if(sender != null)
                            {
                                return true;
                            }

                            return false;
                        }
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task TestDelegateCreationNoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System.Net;
                using System.Net.Security;
                using System.Security.Cryptography.X509Certificates;

                class TestClass
                {
                    public bool AcceptAllCertifications(
                          object sender,
                          X509Certificate certificate,
                          X509Chain chain,
                          SslPolicyErrors sslPolicyErrors)
                    {
                        if(sender != null)
                        {
                            return true;
                        }
                        return false;
                    }

                    public void TestMethod()
                    {
                        ServicePointManager.ServerCertificateValidationCallback = new RemoteCertificateValidationCallback(AcceptAllCertifications);
                    }
                }
                """, TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System.Net
                Imports System.Net.Security
                Imports System.Security.Cryptography.X509Certificates

                Public Module TestModule
                    Sub TestMethod()
                        System.Net.ServicePointManager.ServerCertificateValidationCallback = New System.Net.Security.RemoteCertificateValidationCallback(AddressOf AcceptAllCertifications)
                    End Sub

                    Function AcceptAllCertifications(ByVal sender As Object, ByVal certification As System.Security.Cryptography.X509Certificates.X509Certificate, ByVal chain As System.Security.Cryptography.X509Certificates.X509Chain, ByVal sslPolicyErrors As System.Net.Security.SslPolicyErrors) As Boolean
                        If sender IsNot Nothing
                            Return True
                        Else
                            Return False
                        End If
                    End Function
                End Module
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task TestDelegateCreationNoDiagnostic2Async()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System.Net;
                using System.Net.Security;
                using System.Security.Cryptography.X509Certificates;

                class TestClass
                {
                    public bool AcceptAllCertifications(
                          object sender,
                          X509Certificate certificate,
                          X509Chain chain,
                          SslPolicyErrors sslPolicyErrors)
                    {
                        return true;
                    }

                    public void TestMethod()
                    {
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task TestDelegateCreationNormalMethodWithLambdaNoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System.Net;
                using System.Net.Security;
                using System.Security.Cryptography.X509Certificates;

                class TestClass
                {
                    public bool AcceptAllCertifications(
                          object sender,
                          X509Certificate certificate,
                          X509Chain chain,
                          SslPolicyErrors sslPolicyErrors) => false;

                    public void TestMethod()
                    {
                        ServicePointManager.ServerCertificateValidationCallback = new RemoteCertificateValidationCallback(AcceptAllCertifications);
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task TestDelegateCreationFromLocalFromLocalNoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System.Net;
                using System.Net.Security;
                using System.Security.Cryptography.X509Certificates;

                class TestClass
                {
                    public bool AcceptAllCertifications2(
                          object sender,
                          X509Certificate certificate,
                          X509Chain chain,
                          SslPolicyErrors sslPolicyErrors)
                    {
                        return true;
                    }

                    public bool AcceptAllCertifications(
                          object sender,
                          X509Certificate certificate,
                          X509Chain chain,
                          SslPolicyErrors sslPolicyErrors)
                    {
                        return AcceptAllCertifications2(
                          sender,
                          certificate,
                          chain,
                          sslPolicyErrors);
                    }

                    public void TestMethod()
                    {
                        ServicePointManager.ServerCertificateValidationCallback = new RemoteCertificateValidationCallback(AcceptAllCertifications);
                    }
                }
                """, TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System.Net
                Imports System.Net.Security
                Imports System.Security.Cryptography.X509Certificates

                Public Module TestModule
                    Sub TestMethod()
                        System.Net.ServicePointManager.ServerCertificateValidationCallback = New System.Net.Security.RemoteCertificateValidationCallback(AddressOf AcceptAllCertifications)
                    End Sub

                    Function AcceptAllCertifications(ByVal sender As Object, ByVal certification As System.Security.Cryptography.X509Certificates.X509Certificate, ByVal chain As System.Security.Cryptography.X509Certificates.X509Chain, ByVal sslPolicyErrors As System.Net.Security.SslPolicyErrors) As Boolean
                        Return AcceptAllCertifications2(sender, certification, chain, sslPolicyErrors)
                    End Function

                    Function AcceptAllCertifications2(ByVal sender As Object, ByVal certification As System.Security.Cryptography.X509Certificates.X509Certificate, ByVal chain As System.Security.Cryptography.X509Certificates.X509Chain, ByVal sslPolicyErrors As System.Net.Security.SslPolicyErrors) As Boolean
                        Return True
                    End Function
                End Module
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task TestDelegateCreationFromLocalFromLocal2NoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System.Net;
                using System.Net.Security;
                using System.Security.Cryptography.X509Certificates;

                class TestClass
                {
                    public bool AcceptAllCertifications2(
                          object sender,
                          X509Certificate certificate,
                          X509Chain chain,
                          SslPolicyErrors sslPolicyErrors)
                    {
                        return true;
                    }

                    public bool AcceptAllCertifications(
                          object sender,
                          X509Certificate certificate,
                          X509Chain chain,
                          SslPolicyErrors sslPolicyErrors)
                    {
                        var a = 5;
                        if(a > 1)
                        {
                            return true;
                        }
                        else
                        {
                            return AcceptAllCertifications2(
                              sender,
                              certificate,
                              chain,
                              sslPolicyErrors);
                        }
                    }

                    public void TestMethod()
                    {
                        ServicePointManager.ServerCertificateValidationCallback = new RemoteCertificateValidationCallback(AcceptAllCertifications);
                    }
                }
                """, TestContext.CancellationToken);
        }

        private static DiagnosticResult GetCSharpResultAt(int line, int column)
#pragma warning disable RS0030 // Do not use banned APIs
            => VerifyCS.Diagnostic()
                .WithLocation(line, column);
#pragma warning restore RS0030 // Do not use banned APIs

        private static DiagnosticResult GetBasicResultAt(int line, int column)
#pragma warning disable RS0030 // Do not use banned APIs
            => VerifyVB.Diagnostic()
                .WithLocation(line, column);
#pragma warning restore RS0030 // Do not use banned APIs
    }
}