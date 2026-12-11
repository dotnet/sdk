// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using Microsoft.CodeAnalysis.Testing;
using VerifyCS = Test.Utilities.CSharpSecurityCodeFixVerifier<
    Microsoft.NetCore.Analyzers.Security.DoNotUseAccountSAS,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;

namespace Microsoft.NetCore.Analyzers.Security.UnitTests
{
    [TestClass]
    public class DoNotUseAccountSASTests
    {
        public TestContext TestContext { get; set; }

        protected async Task VerifyCSharpWithDependenciesAsync(string source, params DiagnosticResult[] expected)
        {
            string microsoftWindowsAzureStorageCSharpSourceCode = """

                using System;

                namespace Microsoft.WindowsAzure.Storage
                {
                    public class CloudStorageAccount
                    {
                        public string GetSharedAccessSignature (SharedAccessAccountPolicy policy)
                        {
                            return "";
                        }

                        public void NormalMethod()
                        {
                        }
                    }

                    public sealed class SharedAccessAccountPolicy
                    {
                    }
                }

                namespace NormalNamespace
                {
                    public class CloudStorageAccount
                    {
                        public string GetSharedAccessSignature (SharedAccessAccountPolicy policy)
                        {
                            return "";
                        }
                    }

                    public sealed class SharedAccessAccountPolicy
                    {
                    }
                }
                """;
            var csharpTest = new VerifyCS.Test
            {
                TestState =
                {
                    Sources = { source, microsoftWindowsAzureStorageCSharpSourceCode }
                },
            };

            csharpTest.ExpectedDiagnostics.AddRange(expected);

            await csharpTest.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task TestGetSharedAccessSignatureOfCloudStorageAccountDiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""

                using System;
                using Microsoft.WindowsAzure.Storage;

                class TestClass
                {
                    public void TestMethod(SharedAccessAccountPolicy policy)
                    {
                        var cloudStorageAccount = new CloudStorageAccount();
                        cloudStorageAccount.GetSharedAccessSignature(policy);
                    }
                }
                """,
            GetCSharpResultAt(10, 9));
        }

        [TestMethod]
        public async Task TestNormalMethodOfCloudStorageAccountNoDiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""
                using System;
                using Microsoft.WindowsAzure.Storage;

                class TestClass
                {
                    public void TestMethod()
                    {
                        var cloudStorageAccount = new CloudStorageAccount();
                        cloudStorageAccount.NormalMethod();
                    }
                }
                """);
        }

        [TestMethod]
        public async Task TestGetSharedAccessSignatureOfCloudStorageAccountOfNormalNamespaceNoDiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""
                using System;
                using NormalNamespace;

                class TestClass
                {
                    public void TestMethod(SharedAccessAccountPolicy policy)
                    {
                        var cloudStorageAccount = new CloudStorageAccount();
                        cloudStorageAccount.GetSharedAccessSignature(policy);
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
