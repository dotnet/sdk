// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using VerifyCS = Test.Utilities.CSharpCodeFixVerifier<
    Microsoft.CodeQuality.Analyzers.ApiDesignGuidelines.DeclareTypesInNamespacesAnalyzer,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;
using VerifyVB = Test.Utilities.VisualBasicCodeFixVerifier<
    Microsoft.CodeQuality.Analyzers.ApiDesignGuidelines.DeclareTypesInNamespacesAnalyzer,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;

namespace Microsoft.CodeQuality.Analyzers.ApiDesignGuidelines.UnitTests
{
    [TestClass]
    public class DeclareTypesInNamespacesTests
    {
        public TestContext TestContext { get; set; }

        [TestMethod]
        public async Task OuterTypeInGlobalNamespace_Warns()
        {
            var csCode = """
                public class [|Class|]
                {
                }
                """;
            await VerifyCS.VerifyCodeFixAsync(csCode, csCode, TestContext.CancellationToken);

            var vbCode = """
                Public Class [|[MyClass]|]
                End Class
                """;
            await VerifyVB.VerifyCodeFixAsync(vbCode, vbCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task NestedTypeInGlobalNamespace_WarnsOnlyOnce()
        {
            var csCode = """
                public class [|Class|]
                {
                    public class Nested {}
                }
                """;
            await VerifyCS.VerifyCodeFixAsync(csCode, csCode, TestContext.CancellationToken);

            var vbCode = """
                Public Class [|[MyClass]|]
                    Public Class Nested
                    End Class
                End Class
                """;
            await VerifyVB.VerifyCodeFixAsync(vbCode, vbCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task InternalClassInGlobalNamespace_DoesNotWarn()
        {
            var csCode = """
                internal class Class
                {
                    public class Nested {}
                }
                """;
            await VerifyCS.VerifyCodeFixAsync(csCode, csCode, TestContext.CancellationToken);

            var vbCode = """
                Friend Class [MyClass]
                    Public Class Nested
                    End Class
                End Class
                """;
            await VerifyVB.VerifyCodeFixAsync(vbCode, vbCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task PublicClassInNonGlobalNamespace_DoesNotWarn()
        {
            var csCode = """
                namespace NS
                {
                    public class Class
                    {
                        public class Nested {}
                    }
                }
                """;
            await VerifyCS.VerifyCodeFixAsync(csCode, csCode, TestContext.CancellationToken);

            var vbCode = """
                Namespace NS
                    Public Class [MyClass]
                        Public Class Nested
                        End Class
                    End Class
                End Namespace
                """;
            await VerifyVB.VerifyCodeFixAsync(vbCode, vbCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task TopLevelProgramClass_DoesNotWarn()
        {
            var csCode = """
                System.Console.WriteLine();

                public partial class Program
                {
                }
                """;
            await new VerifyCS.Test
            {
                TestState =
                {
                    OutputKind = OutputKind.ConsoleApplication,
                    Sources = { csCode, },
                },
                FixedCode = csCode,
                LanguageVersion = CodeAnalysis.CSharp.LanguageVersion.CSharp10,
            }.RunAsync(TestContext.CancellationToken);
        }
    }
}
