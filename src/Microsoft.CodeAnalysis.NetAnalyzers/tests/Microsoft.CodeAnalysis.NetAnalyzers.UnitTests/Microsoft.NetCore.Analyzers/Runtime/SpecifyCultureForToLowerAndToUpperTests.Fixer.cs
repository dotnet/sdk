// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using VerifyCS = Test.Utilities.CSharpCodeFixVerifier<
    Microsoft.NetCore.CSharp.Analyzers.Runtime.CSharpSpecifyCultureForToLowerAndToUpperAnalyzer,
    Microsoft.NetCore.CSharp.Analyzers.Runtime.CSharpSpecifyCultureForToLowerAndToUpperFixer>;
using VerifyVB = Test.Utilities.VisualBasicCodeFixVerifier<
    Microsoft.NetCore.VisualBasic.Analyzers.Runtime.BasicSpecifyCultureForToLowerAndToUpperAnalyzer,
    Microsoft.NetCore.VisualBasic.Analyzers.Runtime.BasicSpecifyCultureForToLowerAndToUpperFixer>;

namespace Microsoft.NetCore.Analyzers.Runtime.UnitTests
{
    [TestClass]
    public class SpecifyCultureForToLowerAndToUpperFixerTests
    {
        public TestContext TestContext { get; set; }

        [TestMethod]
        public async Task CA1311_FixToLowerCSharpAsync_SpecifyCurrentCulture()
        {
            const string source = """
                using System.Globalization;

                class C
                {
                    void M()
                    {
                        var a = "test";
                        a.[|ToLower|]();
                        a?.[|ToLower|]();
                    }
                }
                """;

            const string fixedSource = """
                using System.Globalization;

                class C
                {
                    void M()
                    {
                        var a = "test";
                        a.ToLower(CultureInfo.CurrentCulture);
                        a?.ToLower(CultureInfo.CurrentCulture);
                    }
                }
                """;

            await new VerifyCS.Test
            {
                TestState = { Sources = { source } },
                FixedState = { Sources = { fixedSource } },
                CodeActionIndex = 0,
                CodeActionEquivalenceKey = nameof(MicrosoftNetCoreAnalyzersResources.SpecifyCurrentCulture),
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA1311_FixToLowerCSharpAsync_UseInvariantVersion()
        {
            const string source = """
                class C
                {
                    void M()
                    {
                        var a = "test";
                        a.[|ToLower|]();
                        a?.[|ToLower|]();
                    }
                }
                """;

            const string fixedSource = """
                class C
                {
                    void M()
                    {
                        var a = "test";
                        a.ToLowerInvariant();
                        a?.ToLowerInvariant();
                    }
                }
                """;

            await new VerifyCS.Test
            {
                TestState = { Sources = { source } },
                FixedState = { Sources = { fixedSource } },
                CodeActionIndex = 1,
                CodeActionEquivalenceKey = nameof(MicrosoftNetCoreAnalyzersResources.UseInvariantVersion),
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA1311_FixToLowerBasicAsync_SpecifyCurrentCulture()
        {
            var source = """
                Imports System.Globalization

                Class C
                    Sub M()
                        Dim a = "test"
                        a.[|ToLower|]()
                        a?.[|ToLower|]()
                    End Sub
                End Class
                """;

            var fixedSource = """
                Imports System.Globalization

                Class C
                    Sub M()
                        Dim a = "test"
                        a.ToLower(CultureInfo.CurrentCulture)
                        a?.ToLower(CultureInfo.CurrentCulture)
                    End Sub
                End Class
                """;
            await new VerifyVB.Test
            {
                TestState = { Sources = { source } },
                FixedState = { Sources = { fixedSource } },
                CodeActionIndex = 0,
                CodeActionEquivalenceKey = nameof(MicrosoftNetCoreAnalyzersResources.SpecifyCurrentCulture),
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA1311_FixToLowerBasicAsync_SpecifyCurrentCulture_MemberAccessSyntax()
        {
            var source = """
                Imports System.Globalization
                Class C
                    Sub M()
                        Dim a = "test"
                        a.[|ToLower|]
                        a?.[|ToLower|]
                        Dim b = a.[|ToLower|]
                        Dim c = a?.[|ToLower|]
                    End Sub
                End Class
                """;

            var fixedSource = """
                Imports System.Globalization
                Class C
                    Sub M()
                        Dim a = "test"
                        a.ToLower(CultureInfo.CurrentCulture)
                        a?.ToLower(CultureInfo.CurrentCulture)
                        Dim b = a.ToLower(CultureInfo.CurrentCulture)
                        Dim c = a?.ToLower(CultureInfo.CurrentCulture)
                    End Sub
                End Class
                """;
            await new VerifyVB.Test
            {
                TestState = { Sources = { source } },
                FixedState = { Sources = { fixedSource } },
                CodeActionIndex = 0,
                CodeActionEquivalenceKey = nameof(MicrosoftNetCoreAnalyzersResources.SpecifyCurrentCulture),
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA1311_FixToLowerBasicAsync_UseInvariantVersion()
        {
            const string source = """
                Class C
                    Sub M()
                        Dim a = "test"
                        a.[|ToLower|]()
                        a?.[|ToLower|]()
                    End Sub
                End Class
                """;

            const string fixedSource = """
                Class C
                    Sub M()
                        Dim a = "test"
                        a.ToLowerInvariant()
                        a?.ToLowerInvariant()
                    End Sub
                End Class
                """;

            await new VerifyVB.Test
            {
                TestState = { Sources = { source } },
                FixedState = { Sources = { fixedSource } },
                CodeActionIndex = 1,
                CodeActionEquivalenceKey = nameof(MicrosoftNetCoreAnalyzersResources.UseInvariantVersion),
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA1311_FixToLowerBasicAsync_UseInvariantVersion_MemberAccessSyntax()
        {
            const string source = """
                Class C
                    Sub M()
                        Dim a = "test"
                        a.[|ToLower|]
                        a?.[|ToLower|]
                        Dim b = a.[|ToLower|]
                        Dim c = a?.[|ToLower|]
                    End Sub
                End Class
                """;

            const string fixedSource = """
                Class C
                    Sub M()
                        Dim a = "test"
                        a.ToLowerInvariant
                        a?.ToLowerInvariant
                        Dim b = a.ToLowerInvariant
                        Dim c = a?.ToLowerInvariant
                    End Sub
                End Class
                """;

            await new VerifyVB.Test
            {
                TestState = { Sources = { source } },
                FixedState = { Sources = { fixedSource } },
                CodeActionIndex = 1,
                CodeActionEquivalenceKey = nameof(MicrosoftNetCoreAnalyzersResources.UseInvariantVersion),
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA1311_FixToUpperCSharpAsync_SpecifyCurrentCulture()
        {
            const string source = """
                using System.Globalization;

                class C
                {
                    void M()
                    {
                        var a = "test";
                        a.[|ToUpper|]();
                        a?.[|ToUpper|]();
                    }
                }
                """;

            const string fixedSource = """
                using System.Globalization;

                class C
                {
                    void M()
                    {
                        var a = "test";
                        a.ToUpper(CultureInfo.CurrentCulture);
                        a?.ToUpper(CultureInfo.CurrentCulture);
                    }
                }
                """;

            await new VerifyCS.Test
            {
                TestState = { Sources = { source } },
                FixedState = { Sources = { fixedSource } },
                CodeActionIndex = 0,
                CodeActionEquivalenceKey = nameof(MicrosoftNetCoreAnalyzersResources.SpecifyCurrentCulture),
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA1311_FixToUpperCSharpAsync_UseInvariantVersion()
        {
            const string source = """
                class C
                {
                    void M()
                    {
                        var a = "test";
                        a.[|ToUpper|]();
                        a?.[|ToUpper|]();
                    }
                }
                """;

            const string fixedSource = """
                class C
                {
                    void M()
                    {
                        var a = "test";
                        a.ToUpperInvariant();
                        a?.ToUpperInvariant();
                    }
                }
                """;

            await new VerifyCS.Test
            {
                TestState = { Sources = { source } },
                FixedState = { Sources = { fixedSource } },
                CodeActionIndex = 1,
                CodeActionEquivalenceKey = nameof(MicrosoftNetCoreAnalyzersResources.UseInvariantVersion),
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA1311_FixToUpperBasicAsync_SpecifyCurrentCulture()
        {
            var source = """
                Imports System.Globalization

                Class C
                    Sub M()
                        Dim a = "test"
                        a.[|ToUpper|]()
                        a?.[|ToUpper|]()
                    End Sub
                End Class
                """;

            var fixedSource = """
                Imports System.Globalization

                Class C
                    Sub M()
                        Dim a = "test"
                        a.ToUpper(CultureInfo.CurrentCulture)
                        a?.ToUpper(CultureInfo.CurrentCulture)
                    End Sub
                End Class
                """;
            await new VerifyVB.Test
            {
                TestState = { Sources = { source } },
                FixedState = { Sources = { fixedSource } },
                CodeActionIndex = 0,
                CodeActionEquivalenceKey = nameof(MicrosoftNetCoreAnalyzersResources.SpecifyCurrentCulture),
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA1311_FixToUpperBasicAsync_SpecifyCurrentCulture_MemberAccessSyntax()
        {
            var source = """
                Imports System.Globalization
                Class C
                    Sub M()
                        Dim a = "test"
                        a.[|ToUpper|]
                        a?.[|ToUpper|]
                        Dim b = a.[|ToUpper|]
                        Dim c = a?.[|ToUpper|]
                    End Sub
                End Class
                """;

            var fixedSource = """
                Imports System.Globalization
                Class C
                    Sub M()
                        Dim a = "test"
                        a.ToUpper(CultureInfo.CurrentCulture)
                        a?.ToUpper(CultureInfo.CurrentCulture)
                        Dim b = a.ToUpper(CultureInfo.CurrentCulture)
                        Dim c = a?.ToUpper(CultureInfo.CurrentCulture)
                    End Sub
                End Class
                """;
            await new VerifyVB.Test
            {
                TestState = { Sources = { source } },
                FixedState = { Sources = { fixedSource } },
                CodeActionIndex = 0,
                CodeActionEquivalenceKey = nameof(MicrosoftNetCoreAnalyzersResources.SpecifyCurrentCulture),
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA1311_FixToUpperBasicAsync_UseInvariantVersion()
        {
            const string source = """
                Class C
                    Sub M()
                        Dim a = "test"
                        a.[|ToUpper|]()
                        a?.[|ToUpper|]()
                    End Sub
                End Class
                """;

            const string fixedSource = """
                Class C
                    Sub M()
                        Dim a = "test"
                        a.ToUpperInvariant()
                        a?.ToUpperInvariant()
                    End Sub
                End Class
                """;

            await new VerifyVB.Test
            {
                TestState = { Sources = { source } },
                FixedState = { Sources = { fixedSource } },
                CodeActionIndex = 1,
                CodeActionEquivalenceKey = nameof(MicrosoftNetCoreAnalyzersResources.UseInvariantVersion),
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA1311_FixToUpperBasicAsync_UseInvariantVersion_MemberAccessSyntax()
        {
            const string source = """
                Class C
                    Sub M()
                        Dim a = "test"
                        a.[|ToUpper|]
                        a?.[|ToUpper|]
                        Dim b = a.[|ToUpper|]
                        Dim c = a?.[|ToUpper|]
                    End Sub
                End Class
                """;

            const string fixedSource = """
                Class C
                    Sub M()
                        Dim a = "test"
                        a.ToUpperInvariant
                        a?.ToUpperInvariant
                        Dim b = a.ToUpperInvariant
                        Dim c = a?.ToUpperInvariant
                    End Sub
                End Class
                """;

            await new VerifyVB.Test
            {
                TestState = { Sources = { source } },
                FixedState = { Sources = { fixedSource } },
                CodeActionIndex = 1,
                CodeActionEquivalenceKey = nameof(MicrosoftNetCoreAnalyzersResources.UseInvariantVersion),
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA1311_NestedToLower_FixAllRewritesBoth_CSharpAsync_SpecifyCurrentCulture()
        {
            const string source = """
                using System.Globalization;

                class C
                {
                    void M()
                    {
                        var a = "test";
                        a.[|ToLower|]().[|ToLower|]();
                    }
                }
                """;

            const string fixedSource = """
                using System.Globalization;

                class C
                {
                    void M()
                    {
                        var a = "test";
                        a.ToLower(CultureInfo.CurrentCulture).ToLower(CultureInfo.CurrentCulture);
                    }
                }
                """;

            await new VerifyCS.Test
            {
                TestState = { Sources = { source } },
                FixedState = { Sources = { fixedSource } },
                CodeActionIndex = 0,
                CodeActionEquivalenceKey = nameof(MicrosoftNetCoreAnalyzersResources.SpecifyCurrentCulture),
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA1311_NestedToLower_FixAllRewritesBoth_CSharpAsync_UseInvariantVersion()
        {
            const string source = """
                class C
                {
                    void M()
                    {
                        var a = "test";
                        a.[|ToLower|]().[|ToLower|]();
                    }
                }
                """;

            const string fixedSource = """
                class C
                {
                    void M()
                    {
                        var a = "test";
                        a.ToLowerInvariant().ToLowerInvariant();
                    }
                }
                """;

            await new VerifyCS.Test
            {
                TestState = { Sources = { source } },
                FixedState = { Sources = { fixedSource } },
                CodeActionIndex = 1,
                CodeActionEquivalenceKey = nameof(MicrosoftNetCoreAnalyzersResources.UseInvariantVersion),
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA1311_NestedToLower_FixAllRewritesBoth_BasicAsync_SpecifyCurrentCulture()
        {
            const string source = """
                Imports System.Globalization

                Class C
                    Sub M()
                        Dim a = "test"
                        a.[|ToLower|]().[|ToLower|]()
                    End Sub
                End Class
                """;

            const string fixedSource = """
                Imports System.Globalization

                Class C
                    Sub M()
                        Dim a = "test"
                        a.ToLower(CultureInfo.CurrentCulture).ToLower(CultureInfo.CurrentCulture)
                    End Sub
                End Class
                """;

            await new VerifyVB.Test
            {
                TestState = { Sources = { source } },
                FixedState = { Sources = { fixedSource } },
                CodeActionIndex = 0,
                CodeActionEquivalenceKey = nameof(MicrosoftNetCoreAnalyzersResources.SpecifyCurrentCulture),
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA1311_NestedToLower_FixAllRewritesBoth_BasicAsync_UseInvariantVersion()
        {
            const string source = """
                Class C
                    Sub M()
                        Dim a = "test"
                        a.[|ToLower|]().[|ToLower|]()
                    End Sub
                End Class
                """;

            const string fixedSource = """
                Class C
                    Sub M()
                        Dim a = "test"
                        a.ToLowerInvariant().ToLowerInvariant()
                    End Sub
                End Class
                """;

            await new VerifyVB.Test
            {
                TestState = { Sources = { source } },
                FixedState = { Sources = { fixedSource } },
                CodeActionIndex = 1,
                CodeActionEquivalenceKey = nameof(MicrosoftNetCoreAnalyzersResources.UseInvariantVersion),
            }.RunAsync(TestContext.CancellationToken);
        }
    }
}
