// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Testing;
using VerifyCS = Test.Utilities.CSharpSecurityCodeFixVerifier<
    Microsoft.NetCore.Analyzers.Security.SslProtocolsAnalyzer,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;
using VerifyVB = Test.Utilities.VisualBasicSecurityCodeFixVerifier<
    Microsoft.NetCore.Analyzers.Security.SslProtocolsAnalyzer,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;

namespace Microsoft.NetCore.Analyzers.Security.UnitTests
{
    [TestClass]
    public class SslProtocolsAnalyzerTests
    {
        public TestContext TestContext { get; set; }

        [TestMethod]
        public async Task DocSample1_CSharp_ViolationAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.Security.Authentication;

                public class ExampleClass
                {
                    public void ExampleMethod()
                    {
                        // CA5397 violation for using Tls11
                        SslProtocols protocols = SslProtocols.Tls11 | SslProtocols.Tls12;
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(10, 34, SslProtocolsAnalyzer.DeprecatedRule, "Tls11"),
            GetCSharpResultAt(10, 55, SslProtocolsAnalyzer.HardcodedRule, "Tls12"));
        }

        [TestMethod]
        public async Task DocSample1_VB_ViolationAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""

                Imports System
                Imports System.Security.Authentication

                Public Class TestClass
                    Public Sub ExampleMethod()
                        ' CA5397 violation for using Tls11
                        Dim sslProtocols As SslProtocols = SslProtocols.Tls11 Or SslProtocols.Tls12
                    End Sub
                End Class

                """, TestContext.CancellationToken,
            GetBasicResultAt(8, 44, SslProtocolsAnalyzer.DeprecatedRule, "Tls11"),
            GetBasicResultAt(8, 66, SslProtocolsAnalyzer.HardcodedRule, "Tls12"));
        }

        [TestMethod]
        public async Task DocSample2_CSharp_ViolationAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.Security.Authentication;

                public class ExampleClass
                {
                    public void ExampleMethod()
                    {
                        // CA5397 violation
                        SslProtocols sslProtocols = (SslProtocols) 768;    // TLS 1.1
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(10, 37, SslProtocolsAnalyzer.DeprecatedRule, "768"));
        }

        [TestMethod]
        public async Task DocSample2_VB_ViolationAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""

                Imports System
                Imports System.Security.Authentication

                Public Class TestClass
                    Public Sub ExampleMethod()
                        ' CA5397 violation
                        Dim sslProtocols As SslProtocols = CType(768, SslProtocols)   ' TLS 1.1
                    End Sub
                End Class

                """, TestContext.CancellationToken,
            GetBasicResultAt(8, 44, SslProtocolsAnalyzer.DeprecatedRule, "768"));
        }

        [TestMethod]
        public async Task DocSample1_CSharp_SolutionAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                using System.Security.Authentication;

                public class TestClass
                {
                    public void Method()
                    {
                        // Let the operating system decide what TLS protocol version to use.
                        // See https://learn.microsoft.com/dotnet/framework/network-programming/tls
                        SslProtocols sslProtocols = SslProtocols.None;
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task DocSample1_VB_SolutionAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System
                Imports System.Security.Authentication

                Public Class TestClass
                    Public Sub ExampleMethod()
                        ' Let the operating system decide what TLS protocol version to use.
                        ' See https://learn.microsoft.com/dotnet/framework/network-programming/tls
                        Dim sslProtocols As SslProtocols = SslProtocols.None
                    End Sub
                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task DocSample3_CSharp_ViolationAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.Security.Authentication;

                public class ExampleClass
                {
                    public void ExampleMethod()
                    {
                        // CA5398 violation
                        SslProtocols sslProtocols = SslProtocols.Tls12;
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(10, 37, SslProtocolsAnalyzer.HardcodedRule, "Tls12"));
        }

        [TestMethod]
        public async Task DocSample3_VB_ViolationAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""

                Imports System
                Imports System.Security.Authentication

                Public Class TestClass
                    Public Function ExampleMethod() As SslProtocols
                        ' CA5398 violation
                        Return SslProtocols.Tls12
                    End Function
                End Class

                """, TestContext.CancellationToken,
            GetBasicResultAt(8, 16, SslProtocolsAnalyzer.HardcodedRule, "Tls12"));
        }

        [TestMethod]
        public async Task DocSample4_CSharp_ViolationAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.Security.Authentication;

                public class ExampleClass
                {
                    public SslProtocols ExampleMethod()
                    {
                        // CA5398 violation
                        return (SslProtocols) 3072;    // TLS 1.2
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(10, 16, SslProtocolsAnalyzer.HardcodedRule, "3072"));
        }

        [TestMethod]
        public async Task DocSample4_VB_ViolationAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""

                Imports System
                Imports System.Security.Authentication

                Public Class TestClass
                    Public Function ExampleMethod() As SslProtocols
                        ' CA5398 violation
                        Return CType(3072, SslProtocols)   ' TLS 1.2
                    End Function
                End Class

                """, TestContext.CancellationToken,
            GetBasicResultAt(8, 16, SslProtocolsAnalyzer.HardcodedRule, "3072"));
        }

        [TestMethod]
        public async Task Argument_Ssl2_DiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.Net.Security;
                using System.Security.Authentication;
                using System.Security.Cryptography.X509Certificates;

                class TestClass
                {
                    public void Method(SslStream sslStream, string targetHost, X509CertificateCollection clientCertificates)
                    {
                        sslStream.AuthenticateAsClient(targetHost, clientCertificates, SslProtocols.Ssl2, false);
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(11, 72, SslProtocolsAnalyzer.DeprecatedRule, "Ssl2"));
        }

        [TestMethod]
        public async Task Argument_Tls12_DiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.Net.Security;
                using System.Security.Authentication;
                using System.Security.Cryptography.X509Certificates;

                class TestClass
                {
                    public void Method(SslStream sslStream, string targetHost, X509CertificateCollection clientCertificates)
                    {
                        sslStream.AuthenticateAsClient(targetHost, clientCertificates, SslProtocols.Tls12, false);
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(11, 72, SslProtocolsAnalyzer.HardcodedRule, "Tls12"));
        }

        [TestMethod]
        public async Task Argument_None_DiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                using System.Net.Security;
                using System.Security.Authentication;
                using System.Security.Cryptography.X509Certificates;

                class TestClass
                {
                    public void Method(SslStream sslStream, string targetHost, X509CertificateCollection clientCertificates)
                    {
                        sslStream.AuthenticateAsClient(targetHost, clientCertificates, SslProtocols.None, false);
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task UseSsl3_DiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.Security.Authentication;

                class TestClass
                {
                    public void Method()
                    {
                        var a = SslProtocols.Ssl3;
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(9, 17, SslProtocolsAnalyzer.DeprecatedRule, "Ssl3"));
        }

        [TestMethod]
        public async Task UseTls_DiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.Security.Authentication;

                class TestClass
                {
                    public void Method()
                    {
                        var a = SslProtocols.Tls;
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(9, 17, SslProtocolsAnalyzer.DeprecatedRule, "Tls"));
        }

        [TestMethod]
        public async Task UseTls11_DiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.Security.Authentication;

                class TestClass
                {
                    public void Method()
                    {
                        SslProtocols protocols = SslProtocols.Tls11;
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(9, 34, SslProtocolsAnalyzer.DeprecatedRule, "Tls11"));
        }

        [TestMethod]
        public async Task UseSystemDefault_NoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.Security.Authentication;

                class TestClass
                {
                    public void Method()
                    {
                        var a = SslProtocols.Default;
                    }
                }
                """, TestContext.CancellationToken,
                GetCSharpResultAt(9, 17, SslProtocolsAnalyzer.DeprecatedRule, "Default"));
        }

        [TestMethod]
        public async Task UseTls12_DiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.Security.Authentication;

                class TestClass
                {
                    public void Method()
                    {
                        SslProtocols protocols = SslProtocols.Tls12;
                    }
                }
                """, TestContext.CancellationToken,
                GetCSharpResultAt(9, 34, SslProtocolsAnalyzer.HardcodedRule, "Tls12"));
        }

        [TestMethod]
        public async Task UseTls13_DiagnosticAsync()
        {
            await new VerifyCS.Test
            {
                ReferenceAssemblies = ReferenceAssemblies.NetFramework.Net48.Default,
                TestState =
                {
                    Sources =
                    {
                        """

                            using System;
                            using System.Security.Authentication;

                            class TestClass
                            {
                                public void Method()
                                {
                                    SslProtocols protocols = SslProtocols.Tls13;
                                }
                            }
                            """,
                    },
                    ExpectedDiagnostics =
                    {
                        GetCSharpResultAt(9, 34, SslProtocolsAnalyzer.HardcodedRule, "Tls13"),
                    },
                }
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task UseTls12OrdTls11_DiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.Security.Authentication;

                class TestClass
                {
                    public void Method()
                    {
                        SslProtocols protocols = SslProtocols.Tls12 | SslProtocols.Tls11;
                    }
                }
                """, TestContext.CancellationToken,
                GetCSharpResultAt(9, 34, SslProtocolsAnalyzer.HardcodedRule, "Tls12"),
                GetCSharpResultAt(9, 55, SslProtocolsAnalyzer.DeprecatedRule, "Tls11"));
        }

        [TestMethod]
        public async Task Use192CompoundAssignment_DiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.Security.Authentication;

                class TestClass
                {
                    public SslProtocols SslProtocols { get; set; }

                    public void Method()
                    {
                        this.SslProtocols |= (SslProtocols)192;
                    }
                }
                """, TestContext.CancellationToken,
                GetCSharpResultAt(11, 30, SslProtocolsAnalyzer.DeprecatedRule, "192"));
        }

        [TestMethod]
        public async Task Use384SimpleAssignment_DiagnosticAsync()
        {
            // 384 = SchProtocols.Tls11Server | SchProtocols.Tls10Client
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.Security.Authentication;

                class TestClass
                {
                    public SslProtocols SslProtocols { get; set; }

                    public void Method()
                    {
                        this.SslProtocols = (SslProtocols)384;
                    }
                }
                """, TestContext.CancellationToken,
                GetCSharpResultAt(11, 29, SslProtocolsAnalyzer.DeprecatedRule, "384"));
        }

        [TestMethod]
        public async Task Use768SimpleAssignmentOrExpression_DiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.Security.Authentication;

                class TestClass
                {
                    public SslProtocols SslProtocols { get; set; }

                    public void Method(SslProtocols input)
                    {
                        this.SslProtocols = input | (SslProtocols)768;
                    }
                }
                """, TestContext.CancellationToken,
                GetCSharpResultAt(11, 37, SslProtocolsAnalyzer.DeprecatedRule, "768"));
        }

        [TestMethod]
        public async Task Use12288SimpleAssignmentOrExpression_DiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.Security.Authentication;

                class TestClass
                {
                    public SslProtocols SslProtocols { get; set; }

                    public void Method(SslProtocols input)
                    {
                        this.SslProtocols = input | (SslProtocols)12288;
                    }
                }
                """, TestContext.CancellationToken,
                GetCSharpResultAt(11, 37, SslProtocolsAnalyzer.HardcodedRule, "12288"));
        }

        [TestMethod]
        public async Task UseTls12OrTls11Or192_DiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.Security.Authentication;

                class TestClass
                {
                    public SslProtocols SslProtocols { get; set; }

                    public void Method()
                    {
                        this.SslProtocols = SslProtocols.Tls12 | SslProtocols.Tls11 | (SslProtocols)192;
                    }
                }
                """, TestContext.CancellationToken,
                GetCSharpResultAt(11, 29, SslProtocolsAnalyzer.HardcodedRule, "Tls12"),
                GetCSharpResultAt(11, 50, SslProtocolsAnalyzer.DeprecatedRule, "Tls11"));
        }

        [TestMethod]
        public async Task UseTls12Or192_DiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.Security.Authentication;

                class TestClass
                {
                    public void Method()
                    {
                        SslProtocols protocols = SslProtocols.Tls12 | (SslProtocols)192;
                    }
                }
                """, TestContext.CancellationToken,
                VerifyCS.Diagnostic(SslProtocolsAnalyzer.HardcodedRule).WithSpan(9, 34, 9, 52).WithArguments("Tls12"),
                VerifyCS.Diagnostic(SslProtocolsAnalyzer.DeprecatedRule).WithSpan(9, 34, 9, 72).WithArguments("3264"));
        }

        [TestMethod]
        public async Task Use768DeconstructionAssignment_NoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                using System.Security.Authentication;

                class TestClass
                {
                    public SslProtocols SslProtocols { get; set; }

                    public void Method()
                    {
                        int i;
                        (this.SslProtocols, i) = ((SslProtocols)384, 384);
                    }
                }
                """, TestContext.CancellationToken);
            // Ideally we'd handle the IDeconstructionAssignment, but this code pattern seems unlikely.
        }

        [TestMethod]
        public async Task Use24Plus24SimpleAssignment_DiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.Security.Authentication;

                class TestClass
                {
                    public void Method()
                    {
                        SslProtocols sslProtocols = (SslProtocols)(24 + 24);
                    }
                }
                """, TestContext.CancellationToken,
                GetCSharpResultAt(9, 37, SslProtocolsAnalyzer.DeprecatedRule, "48"));
        }

        [TestMethod]
        public async Task Use768NotSslProtocols_NoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                using System.Security.Authentication;

                class TestClass
                {
                    public void Method()
                    {
                        int i = 384 | 768;
                    }
                }
                """, TestContext.CancellationToken);
        }

        private static DiagnosticResult GetCSharpResultAt(int line, int column, DiagnosticDescriptor rule, params string[] arguments)
#pragma warning disable RS0030 // Do not use banned APIs
            => VerifyCS.Diagnostic(rule)
                .WithLocation(line, column)
#pragma warning restore RS0030 // Do not use banned APIs
                .WithArguments(arguments);

        private static DiagnosticResult GetBasicResultAt(int line, int column, DiagnosticDescriptor rule, params string[] arguments)
#pragma warning disable RS0030 // Do not use banned APIs
            => VerifyVB.Diagnostic(rule)
                .WithLocation(line, column)
#pragma warning restore RS0030 // Do not use banned APIs
                .WithArguments(arguments);
    }
}
