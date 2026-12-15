// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using Microsoft.CodeAnalysis.Testing;
using VerifyCS = Test.Utilities.CSharpSecurityCodeFixVerifier<
    Microsoft.NetCore.Analyzers.Security.DoNotUseDSA,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;

namespace Microsoft.NetCore.Analyzers.Security.UnitTests
{
    [TestClass]
    public class DoNotUseDSATests
    {
        public TestContext TestContext { get; set; }

        [TestMethod]
        public async Task TestCreateObjectOfDSADerivedClassWithoutParameterDiagnosticAsync()
        {
            await new VerifyCS.Test
            {
                ReferenceAssemblies = ReferenceAssemblies.NetFramework.Net462.Default,
                TestState =
                {
                    Sources =
                    {
                        """

                            using System.Security.Cryptography;

                            class TestClass
                            {
                                public void TestMethod()
                                {
                                    var dsaCng = new DSACng();
                                }
                            }
                            """,
                    },
                    ExpectedDiagnostics =
                    {
                        GetCSharpResultAt(8, 22, "DSACng"),
                    },
                }
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task TestCreateObjectOfDSADerivedClassWithCngKeyParameterDiagnosticAsync()
        {
            await new VerifyCS.Test
            {
                ReferenceAssemblies = ReferenceAssemblies.NetFramework.Net462.Default,
                TestState =
                {
                    Sources =
                    {
                        """

                            using System.Security.Cryptography;

                            class TestClass
                            {
                                public void TestMethod(CngKey key)
                                {
                                    var dsaCng = new DSACng(key);
                                }
                            }
                            """,
                    },
                    ExpectedDiagnostics =
                    {
                        GetCSharpResultAt(8, 22, "DSACng"),
                    },
                }
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task TestCreateObjectOfDSADerivedClassWithInt32ParameterAssignedKeySizeDiagnosticAsync()
        {
            await new VerifyCS.Test
            {
                ReferenceAssemblies = ReferenceAssemblies.NetFramework.Net462.Default,
                TestState =
                {
                    Sources =
                    {
                        """

                            using System.Security.Cryptography;

                            class TestClass
                            {
                                public void TestMethod()
                                {
                                    var dsaCng = new DSACng(2048);
                                }
                            }
                            """,
                    },
                    ExpectedDiagnostics =
                    {
                        GetCSharpResultAt(8, 22, "DSACng"),
                    },
                }
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task TestCreateObjectOfDSADerivedClassWithInt32ParameterUnassignedKeySizeDiagnosticAsync()
        {
            await new VerifyCS.Test
            {
                ReferenceAssemblies = ReferenceAssemblies.NetFramework.Net462.Default,
                TestState =
                {
                    Sources =
                    {
                        """

                            using System.Security.Cryptography;

                            class TestClass
                            {
                                public void TestMethod(int keySize)
                                {
                                    var dsaCng = new DSACng(keySize);
                                }
                            }
                            """,
                    },
                    ExpectedDiagnostics =
                    {
                        GetCSharpResultAt(8, 22, "DSACng"),
                    },
                }
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task TestReturnObjectOfDSADerivedClassDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System.Security.Cryptography;

                class TestClass
                {
                    public DSA TestMethod(DSA dsa)
                    {
                        return dsa;
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(8, 9, "DSA"));
        }

        [TestMethod]
        public async Task TestReturnObjectOfDSADerivedClassLocalFunctionDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System.Security.Cryptography;

                class TestClass
                {
                    public void TestMethod()
                    {
                        DSA GetDSA(DSA dsa) => dsa;
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(8, 32, "DSA"));
        }

        [TestMethod]
        public async Task TestCreateWithDSAArgDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System.Security.Cryptography;

                class TestClass
                {
                    public void TestMethod()
                    {
                        var asymmetricAlgorithm = AsymmetricAlgorithm.Create("DSA");
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(8, 35, "DSA"));
        }

        [TestMethod]
        public async Task TestCaseSensitiveDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System.Security.Cryptography;

                class TestClass
                {
                    public void TestMethod()
                    {
                        var asymmetricAlgorithm = AsymmetricAlgorithm.Create("dSa");
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(8, 35, "dSa"));
        }

        [TestMethod]
        public async Task TestCreateWithSystemSecurityCryptographyDSAArgDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System.Security.Cryptography;

                class TestClass
                {
                    public void TestMethod()
                    {
                        var asymmetricAlgorithm = AsymmetricAlgorithm.Create("System.Security.Cryptography.DSA");
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(8, 35, "System.Security.Cryptography.DSA"));
        }

        [TestMethod]
        public async Task TestCreateFromNameWithDSAArgDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System.Security.Cryptography;

                class TestClass
                {
                    public void TestMethod()
                    {
                        var cryptoConfig = CryptoConfig.CreateFromName("DSA");
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(8, 28, "DSA"));
        }

        [TestMethod]
        public async Task TestCreateFromNameWithSystemSecurityCryptographyDSAArgDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System.Security.Cryptography;

                class TestClass
                {
                    public void TestMethod()
                    {
                        var cryptoConfig = CryptoConfig.CreateFromName("System.Security.Cryptography.DSA");
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(8, 28, "System.Security.Cryptography.DSA"));
        }

        [TestMethod]
        public async Task TestCreateWithECDsaArgNoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System.Security.Cryptography;

                class TestClass
                {
                    public void TestMethod()
                    {
                        var asymmetricAlgorithm = AsymmetricAlgorithm.Create("ECDsa");
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task TestCreateFromNameWithECDsaArgNoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System.Security.Cryptography;

                class TestClass
                {
                    public void TestMethod()
                    {
                        var cryptoConfig = CryptoConfig.CreateFromName("ECDsa");
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task TestCreateFromNameWithECDsaAndKeySize1024ArgsNoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System.Security.Cryptography;

                class TestClass
                {
                    public void TestMethod()
                    {
                        var cryptoConfig = CryptoConfig.CreateFromName("ECDsa", 1024);
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task TestReturnVoidNoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System.Security.Cryptography;

                class TestClass
                {
                    public void TestMethod(DSA dsa)
                    {
                        return;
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
