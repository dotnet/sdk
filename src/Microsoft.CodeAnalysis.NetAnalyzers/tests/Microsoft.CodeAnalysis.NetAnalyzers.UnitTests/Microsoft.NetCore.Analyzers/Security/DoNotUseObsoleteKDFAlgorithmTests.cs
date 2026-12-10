// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using Microsoft.CodeAnalysis.Testing;
using VerifyCS = Test.Utilities.CSharpSecurityCodeFixVerifier<
    Microsoft.NetCore.Analyzers.Security.DoNotUseObsoleteKDFAlgorithm,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;

namespace Microsoft.NetCore.Analyzers.Security.UnitTests
{
    [TestClass]
    public class DoNotUseObsoleteKDFAlgorithmTests
    {
        public TestContext TestContext { get; set; }

        [TestMethod]
        public async Task TestNormalMethodOfPasswordDeriveBytesDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.Security.Cryptography;

                class TestClass
                {
                    public void TestMethod(PasswordDeriveBytes passwordDeriveBytes)
                    {
                        passwordDeriveBytes.GetBytes(1);
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(9, 9, "PasswordDeriveBytes", "GetBytes"));
        }

        [TestMethod]
        public async Task TestCryptDeriveKeyOfClassDerivedFromPasswordDeriveBytesDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.Security.Cryptography;

                class DerivedClass : PasswordDeriveBytes
                {
                    public DerivedClass(string password, byte[] salt) : base(password, salt)
                    {
                    }
                }

                class TestClass
                {
                    public void TestMethod(DerivedClass derivedClass, string algname, string alghashname, int keySize, byte[] rgbIV)
                    {
                        derivedClass.CryptDeriveKey(algname, alghashname, keySize, rgbIV);
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(16, 9, "PasswordDeriveBytes", "CryptDeriveKey"));
        }

        [TestMethod]
        public async Task TestCryptDeriveKeyOfRfc2898DeriveBytesDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.Security.Cryptography;

                class TestClass
                {
                    public void TestMethod(Rfc2898DeriveBytes rfc2898DeriveBytes, string algname, string alghashname, int keySize, byte[] rgbIV)
                    {
                        rfc2898DeriveBytes.CryptDeriveKey(algname, alghashname, keySize, rgbIV);
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(9, 9, "Rfc2898DeriveBytes", "CryptDeriveKey"));
        }

        [TestMethod]
        public async Task TestCryptDeriveKeyOfClassDerivedFromRfc2898DeriveBytesDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.Security.Cryptography;

                class DerivedClass : Rfc2898DeriveBytes
                {
                    public DerivedClass(string password, byte[] salt) : base(password, salt)
                    {
                    }
                }

                class TestClass
                {
                    public void TestMethod(DerivedClass derivedClass, string algname, string alghashname, int keySize, byte[] rgbIV)
                    {
                        derivedClass.CryptDeriveKey(algname, alghashname, keySize, rgbIV);
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(16, 9, "Rfc2898DeriveBytes", "CryptDeriveKey"));
        }

        [TestMethod]
        public async Task TestNormalMethodOfRfc2898DeriveBytesNoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                using System.Security.Cryptography;

                class TestClass
                {
                    public void TestMethod(Rfc2898DeriveBytes rfc2898DeriveBytes)
                    {
                        rfc2898DeriveBytes.GetBytes(1);
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task TestConstructorOfRfc2898DeriveBytesNoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                using System.Security.Cryptography;

                class TestClass
                {
                    public void TestMethod(string password, byte[] salt)
                    {
                        new Rfc2898DeriveBytes(password, salt);
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task TestConstructorOfPasswordDeriveBytesNoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                using System.Security.Cryptography;

                class TestClass
                {
                    public void TestMethod(string password, byte[] salt)
                    {
                        new PasswordDeriveBytes(password, salt);
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task TestGetBytesOfClassDerivedFromPasswordDeriveBytesNoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                using System.Security.Cryptography;

                class DerivedClass : PasswordDeriveBytes
                {
                    public DerivedClass(string password, byte[] salt) : base(password, salt)
                    {
                    }

                    public override byte[] GetBytes (int cb)
                    {
                        return null;
                    }
                }

                class TestClass
                {
                    public void TestMethod(string password, byte[] salt, int cb)
                    {
                        new DerivedClass(password, salt).GetBytes(cb);
                    }
                }
                """, TestContext.CancellationToken);
        }

        private static DiagnosticResult GetCSharpResultAt(int line, int column, params string[] arguments)
#pragma warning disable RS0030 // Do not use banned APIs
            => VerifyCS.Diagnostic()
                .WithLocation(line, column)
#pragma warning restore RS0030 // Do not use banned APIs
                .WithArguments(arguments);
    }
}
