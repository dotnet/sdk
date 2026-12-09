// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using Microsoft.CodeAnalysis.Testing;
using VerifyCS = Test.Utilities.CSharpSecurityCodeFixVerifier<
    Microsoft.NetCore.Analyzers.Security.ApprovedCipherModeAnalyzer,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;
using VerifyVB = Test.Utilities.VisualBasicSecurityCodeFixVerifier<
    Microsoft.NetCore.Analyzers.Security.ApprovedCipherModeAnalyzer,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;

namespace Microsoft.NetCore.Analyzers.Security.UnitTests
{
    [TestClass]
    public class ApprovedCipherModeTests
    {
        public TestContext TestContext { get; set; }

        [TestMethod]
        public async Task TestECBModeAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.IO;
                using System.Security.Cryptography;

                class TestClass {
                    private static void TestMethod () {
                        RijndaelManaged rijn = new RijndaelManaged();
                        rijn.Mode  = CipherMode.ECB;
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(9, 22, "ECB"));

            await VerifyVB.VerifyAnalyzerAsync("""

                Imports System.Security.Cryptography

                Public Module SecurityCenter
                    Sub TestSub()
                        Dim encripter As System.Security.Cryptography.Aes = System.Security.Cryptography.Aes.Create("AES")
                        encripter.Mode = CipherMode.ECB
                    End Sub
                End Module
                """, TestContext.CancellationToken,
            GetBasicResultAt(7, 26, "ECB"));
        }

        [TestMethod]
        public async Task TestOFBModeAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.IO;
                using System.Security.Cryptography;

                class TestClass {
                    private static void TestMethod () {
                        RijndaelManaged rijn = new RijndaelManaged();
                        rijn.Mode  = CipherMode.OFB;
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(9, 22, "OFB"));

            await VerifyVB.VerifyAnalyzerAsync("""

                Imports System.Security.Cryptography

                Public Module SecurityCenter
                    Sub TestSub()
                        Dim encripter As System.Security.Cryptography.Aes = System.Security.Cryptography.Aes.Create("AES")
                        encripter.Mode = CipherMode.OFB
                    End Sub
                End Module
                """, TestContext.CancellationToken,
            GetBasicResultAt(7, 26, "OFB"));
        }

        [TestMethod]
        public async Task TestCFBModeAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.IO;
                using System.Security.Cryptography;

                class TestClass {
                    private static void TestMethod () {
                        RijndaelManaged rijn = new RijndaelManaged();
                        rijn.Mode  = CipherMode.CFB;;
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(9, 22, "CFB"));

            await VerifyVB.VerifyAnalyzerAsync("""

                Imports System.Security.Cryptography

                Public Module SecurityCenter
                    Sub TestSub()
                        Dim encripter As System.Security.Cryptography.Aes = System.Security.Cryptography.Aes.Create("AES")
                        encripter.Mode = CipherMode.CFB
                    End Sub
                End Module
                """, TestContext.CancellationToken,
            GetBasicResultAt(7, 26, "CFB"));
        }

        [TestMethod]
        public async Task TestCBCModeAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                using System.IO;
                using System.Security.Cryptography;

                class TestClass {
                    private static void TestMethod () {
                        RijndaelManaged rijn = new RijndaelManaged();
                        rijn.Mode  = CipherMode.CBC;
                    }
                }
                """, TestContext.CancellationToken
            );

            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System.Security.Cryptography

                Public Module SecurityCenter
                    Sub TestSub()
                        Dim encripter As System.Security.Cryptography.Aes = System.Security.Cryptography.Aes.Create("AES")
                        encripter.Mode = CipherMode.CBC
                    End Sub
                End Module
                """, TestContext.CancellationToken
            );
        }

        [TestMethod]
        public async Task TestCTSModeAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                using System.IO;
                using System.Security.Cryptography;

                class TestClass {
                    private static void TestMethod () {
                        RijndaelManaged rijn = new RijndaelManaged();
                        rijn.Mode  = CipherMode.CTS;
                    }
                }
                """, TestContext.CancellationToken
            );

            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System.Security.Cryptography

                Public Module SecurityCenter
                    Sub TestSub()
                        Dim encripter As System.Security.Cryptography.Aes = System.Security.Cryptography.Aes.Create("AES")
                        encripter.Mode = CipherMode.CTS
                    End Sub
                End Module
                """, TestContext.CancellationToken
            );
        }

        private static DiagnosticResult GetCSharpResultAt(int line, int column, params string[] arguments)
#pragma warning disable RS0030 // Do not use banned APIs
            => VerifyCS.Diagnostic()
                .WithLocation(line, column)
#pragma warning restore RS0030 // Do not use banned APIs
                .WithArguments(arguments);

        private static DiagnosticResult GetBasicResultAt(int line, int column, params string[] arguments)
#pragma warning disable RS0030 // Do not use banned APIs
            => VerifyVB.Diagnostic()
                .WithLocation(line, column)
#pragma warning restore RS0030 // Do not use banned APIs
                .WithArguments(arguments);
    }
}