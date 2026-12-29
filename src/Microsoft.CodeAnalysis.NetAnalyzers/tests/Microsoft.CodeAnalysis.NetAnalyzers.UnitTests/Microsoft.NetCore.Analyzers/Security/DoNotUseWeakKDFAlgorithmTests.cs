// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using Microsoft.CodeAnalysis.Testing;
using VerifyCS = Test.Utilities.CSharpSecurityCodeFixVerifier<
    Microsoft.NetCore.Analyzers.Security.DoNotUseWeakKDFAlgorithm,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;

namespace Microsoft.NetCore.Analyzers.Security.UnitTests
{
    [TestClass]
    public class DoNotUseWeakKDFAlgorithmTests
    {
        public TestContext TestContext { get; set; }

        [TestMethod]
        public async Task TestMD5DiagnosticAsync()
        {
            await new VerifyCS.Test
            {
                ReferenceAssemblies = ReferenceAssemblies.NetFramework.Net472.Default,
                TestState =
                {
                    Sources =
                    {
                        """

                            using System.Security.Cryptography;

                            class TestClass
                            {
                                public void TestMethod(byte[] password, byte[] salt, int iterations, HashAlgorithmName hashAlgorithm)
                                {
                                    var rfc2898DeriveBytes = new Rfc2898DeriveBytes(password, salt, iterations, HashAlgorithmName.MD5);
                                }
                            }
                            """,
                    },
                    ExpectedDiagnostics =
                    {
                        GetCSharpResultAt(8, 34, "Rfc2898DeriveBytes"),
                    },
                },
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task TestSHA1DiagnosticAsync()
        {
            await new VerifyCS.Test
            {
                ReferenceAssemblies = ReferenceAssemblies.NetFramework.Net472.Default,
                TestState =
                {
                    Sources =
                    {
                        """

                            using System.Security.Cryptography;

                            class TestClass
                            {
                                public void TestMethod(byte[] password, byte[] salt, int iterations, HashAlgorithmName hashAlgorithm)
                                {
                                    var rfc2898DeriveBytes = new Rfc2898DeriveBytes(password, salt, iterations, HashAlgorithmName.SHA1);
                                }
                            }
                            """,
                    },
                    ExpectedDiagnostics =
                    {
                        GetCSharpResultAt(8, 34, "Rfc2898DeriveBytes"),
                    },
                },
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task TestNoHashAlgorithmNameDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System.Security.Cryptography;

                class TestClass
                {
                    public void TestMethod(string password, byte[] salt)
                    {
                        var rfc2898DeriveBytes = new Rfc2898DeriveBytes(password, salt);
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(8, 34, "Rfc2898DeriveBytes"));
        }

        [TestMethod]
        public async Task TestDerivedClassOfRfc2898DeriveBytesDiagnosticAsync()
        {
            await new VerifyCS.Test
            {
                ReferenceAssemblies = ReferenceAssemblies.NetFramework.Net472.Default,
                TestState =
                {
                    Sources =
                    {
                        """

                            using System.Security.Cryptography;

                            class DerivedClass : Rfc2898DeriveBytes
                            {
                                public DerivedClass (byte[] password, byte[] salt, int iterations, HashAlgorithmName hashAlgorithm) : base(password, salt, iterations, hashAlgorithm)
                                {
                                }
                            }

                            class TestClass
                            {
                                public void TestMethod(byte[] password, byte[] salt, int iterations, HashAlgorithmName hashAlgorithm)
                                {
                                    var derivedClass = new DerivedClass(password, salt, iterations, HashAlgorithmName.MD5);
                                }
                            }
                            """,
                    },
                    ExpectedDiagnostics =
                    {
                        GetCSharpResultAt(15, 28, "DerivedClass"),
                    },
                },
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task TestDerivedClassOfRfc2898DeriveBytesNewPropertyDiagnosticAsync()
        {
            await new VerifyCS.Test
            {
                ReferenceAssemblies = ReferenceAssemblies.NetFramework.Net472.Default,
                TestState =
                {
                    Sources =
                    {
                        """

                            using System.Security.Cryptography;

                            class DerivedClass : Rfc2898DeriveBytes
                            {
                                public DerivedClass (byte[] password, byte[] salt, int iterations, HashAlgorithmName hashAlgorithm) : base(password, salt, iterations, hashAlgorithm)
                                {
                                }

                                public HashAlgorithmName HashAlgorithm { get; set;}
                            }

                            class TestClass
                            {
                                public void TestMethod(byte[] password, byte[] salt, int iterations, HashAlgorithmName hashAlgorithm)
                                {
                                    var derivedClass = new DerivedClass(password, salt, iterations, HashAlgorithmName.MD5);
                                    derivedClass.HashAlgorithm = HashAlgorithmName.SHA256;
                                }
                            }
                            """,
                    },
                    ExpectedDiagnostics =
                    {
                        GetCSharpResultAt(17, 28, "DerivedClass"),
                    },
                },
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task TestNormalClassNoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System.Security.Cryptography;

                class TestClass
                {
                    public TestClass (byte[] password, byte[] salt, int iterations, HashAlgorithmName hashAlgorithm)
                    {
                    }

                    public void TestMethod(byte[] password, byte[] salt, int iterations, HashAlgorithmName hashAlgorithm)
                    {
                        var subClass = new TestClass(password, salt, iterations, HashAlgorithmName.MD5);
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task TestSHA256NoDiagnosticAsync()
        {
            await new VerifyCS.Test
            {
                ReferenceAssemblies = ReferenceAssemblies.NetFramework.Net472.Default,
                TestState =
                {
                    Sources =
                    {
                        """
                            using System.Security.Cryptography;

                            class TestClass
                            {
                                public void TestMethod(byte[] password, byte[] salt, int iterations, HashAlgorithmName hashAlgorithm)
                                {
                                    var rfc2898DeriveBytes = new Rfc2898DeriveBytes(password, salt, iterations, HashAlgorithmName.SHA256);
                                }
                            }
                            """,
                    },
                },
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task TestDerivedClassOfRfc2898DeriveBytesNoDiagnosticAsync()
        {
            await new VerifyCS.Test
            {
                ReferenceAssemblies = ReferenceAssemblies.NetFramework.Net472.Default,
                TestState =
                {
                    Sources =
                    {
                        """
                            using System.Security.Cryptography;

                            class DerivedClass : Rfc2898DeriveBytes
                            {
                                public DerivedClass (byte[] password, byte[] salt, int iterations, HashAlgorithmName hashAlgorithm) : base(password, salt, iterations, hashAlgorithm)
                                {
                                }
                            }

                            class TestClass
                            {
                                public void TestMethod(byte[] password, byte[] salt, int iterations, HashAlgorithmName hashAlgorithm)
                                {
                                    var derivedClass = new DerivedClass(password, salt, iterations, HashAlgorithmName.SHA256);
                                }
                            }
                            """,
                    },
                },
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task TestDerivedClassOfRfc2898DeriveBytesNewPropertyNoDiagnosticAsync()
        {
            await new VerifyCS.Test
            {
                ReferenceAssemblies = ReferenceAssemblies.NetFramework.Net472.Default,
                TestState =
                {
                    Sources =
                    {
                        """
                            using System.Security.Cryptography;

                            class DerivedClass : Rfc2898DeriveBytes
                            {
                                public DerivedClass (byte[] password, byte[] salt, int iterations, HashAlgorithmName hashAlgorithm) : base(password, salt, iterations, hashAlgorithm)
                                {
                                }

                                public HashAlgorithmName HashAlgorithm { get; set;}
                            }

                            class TestClass
                            {
                                public void TestMethod(byte[] password, byte[] salt, int iterations, HashAlgorithmName hashAlgorithm)
                                {
                                    var derivedClass = new DerivedClass(password, salt, iterations, HashAlgorithmName.SHA256);
                                    derivedClass.HashAlgorithm = HashAlgorithmName.MD5;
                                }
                            }
                            """,
                    },
                },
            }.RunAsync(TestContext.CancellationToken);
        }

        private static DiagnosticResult GetCSharpResultAt(int line, int column, params string[] arguments)
#pragma warning disable RS0030 // Do not use banned APIs
            => VerifyCS.Diagnostic()
                .WithLocation(line, column)
#pragma warning restore RS0030 // Do not use banned APIs
                .WithArguments(arguments);
    }
}
