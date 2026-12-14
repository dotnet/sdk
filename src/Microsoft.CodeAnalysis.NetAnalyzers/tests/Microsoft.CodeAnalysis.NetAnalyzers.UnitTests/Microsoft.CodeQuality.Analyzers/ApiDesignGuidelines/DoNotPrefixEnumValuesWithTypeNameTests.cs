// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis.Testing;
using VerifyCS = Test.Utilities.CSharpCodeFixVerifier<
    Microsoft.CodeQuality.Analyzers.ApiDesignGuidelines.DoNotPrefixEnumValuesWithTypeNameAnalyzer,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;
using VerifyVB = Test.Utilities.VisualBasicCodeFixVerifier<
    Microsoft.CodeQuality.Analyzers.ApiDesignGuidelines.DoNotPrefixEnumValuesWithTypeNameAnalyzer,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;

namespace Microsoft.CodeQuality.Analyzers.UnitTests.ApiDesignGuidelines
{
    [TestClass]
    public class DoNotPrefixEnumValuesWithTypeNameTests
    {
        public TestContext TestContext { get; set; }

        [TestMethod]
        public async Task CSharp_NoDiagnostic_NoPrefixAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                                class A
                                {
                                    enum State
                                    {
                                        Ok = 0,
                                        Error = 1,
                                        Unknown = 2
                                    };
                                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task Basic_NoDiagnostic_NoPrefixAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""
                                Class A
                                    Private Enum State
                                        Ok = 0
                                        Err = 1
                                        Unknown = 2
                                    End Enum
                                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CSharp_Diagnostic_EachValuePrefixedAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                                class A
                                {
                                    enum State
                                    {
                                        StateOk = 0,
                                        StateError = 1,
                                        StateUnknown = 2
                                    };
                                }
                """, TestContext.CancellationToken,
                GetCSharpResultAt(6, 25, "State"),
                GetCSharpResultAt(7, 25, "State"),
                GetCSharpResultAt(8, 25, "State"));
        }

        [TestMethod]
        public async Task Basic_Diagnostic_EachValuePrefixedAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""

                                Class A
                                    Private Enum State
                                        StateOk = 0
                                        StateErr = 1
                                        StateUnknown = 2
                                    End Enum
                                End Class

                """, TestContext.CancellationToken,
                GetBasicResultAt(4, 25, "State"),
                GetBasicResultAt(5, 25, "State"),
                GetBasicResultAt(6, 25, "State"));
        }

        [TestMethod]
        public async Task CSharp_NoDiagnostic_HalfOfValuesPrefixedAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                                class A
                                {
                                    enum State
                                    {
                                        Ok = 0,
                                        StateError = 1,
                                        StateUnknown = 2,
                                        Invalid = 3
                                    };
                                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CSharp_Diagnostic_ThreeOfFourValuesPrefixedAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                                class A
                                {
                                    enum State
                                    {
                                        StateOk = 0,
                                        StateError = 1,
                                        StateUnknown = 2,
                                        Invalid = 3
                                    };
                                }
                """, TestContext.CancellationToken,
                GetCSharpResultAt(6, 25, "State"),
                GetCSharpResultAt(7, 25, "State"),
                GetCSharpResultAt(8, 25, "State"));
        }

        [TestMethod]
        public async Task CSharp_Diagnostic_PrefixCaseDiffersAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                                class A
                                {
                                    enum State
                                    {
                                        stateOk = 0
                                    };
                                }
                """, TestContext.CancellationToken,
                GetCSharpResultAt(6, 25, "State"));
        }

        [TestMethod]
        public async Task CSharp_NoDiagnostic_EmptyEnumAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                                class A
                                {
                                    enum State
                                    {
                                    };
                                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        // No data
        [DataRow("")]
        // Invalid option
        [DataRow("dotnet_code_quality.CA1712.enum_values_prefix_trigger = invalid")]
        [DataRow("dotnet_code_quality.CA1712.enum_values_prefix_trigger = AnyEnumValue, AllEnumValues")]
        // Valid options
        [DataRow("dotnet_code_quality.CA1712.enum_values_prefix_trigger = AnyEnumValue")]
        [DataRow("dotnet_code_quality.CA1712.enum_values_prefix_trigger = AllEnumValues")]
        [DataRow("dotnet_code_quality.CA1712.enum_values_prefix_trigger = Heuristic")]
        public async Task AllValuesPrefixed_DiagnosticAsync(string editorConfigText)
        {
            await new VerifyCS.Test
            {
                TestState =
                {
                    Sources =
                    {
                        """

                                            class A
                                            {
                                                enum State
                                                {
                                                    StateOk = 0,
                                                    StateError = 1,
                                                    StateUnknown = 2,
                                                    StateInvalid = 3
                                                }
                                            }
                            """
                    },
                    AnalyzerConfigFiles = { ("/.editorconfig", $"""
                        root = true

                        [*]
                        {editorConfigText}

                        """) },
                    ExpectedDiagnostics =
                    {
                        GetCSharpResultAt(6, 25, "State"),
                        GetCSharpResultAt(7, 25, "State"),
                        GetCSharpResultAt(8, 25, "State"),
                        GetCSharpResultAt(9, 25, "State"),
                    }
                }
            }.RunAsync(TestContext.CancellationToken);

            await new VerifyVB.Test
            {
                TestState =
                {
                    Sources =
                    {
                        """

                                            Class A
                                                Enum State
                                                    StateOk = 0
                                                    StateError = 1
                                                    StateUnknown = 2
                                                    StateInvalid = 3
                                                End Enum
                                            End Class
                            """
                    },
                    AnalyzerConfigFiles = { ("/.editorconfig", $"""
                        root = true

                        [*]
                        {editorConfigText}

                        """) },
                    ExpectedDiagnostics =
                    {
                        GetBasicResultAt(4, 25, "State"),
                        GetBasicResultAt(5, 25, "State"),
                        GetBasicResultAt(6, 25, "State"),
                        GetBasicResultAt(7, 25, "State"),
                    }
                }
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        // No data
        [DataRow("")]
        // Invalid option
        [DataRow("dotnet_code_quality.CA1712.enum_values_prefix_trigger = invalid")]
        // Valid options
        [DataRow("dotnet_code_quality.CA1712.enum_values_prefix_trigger = AnyEnumValue")]
        [DataRow("dotnet_code_quality.CA1712.enum_values_prefix_trigger = AllEnumValues")]
        [DataRow("dotnet_code_quality.CA1712.enum_values_prefix_trigger = Heuristic")]
        public async Task OneOfFourValuesPrefixed_DiagnosticAsync(string editorConfigText)
        {
            var csharpTest = new VerifyCS.Test
            {
                TestState =
                {
                    Sources =
                    {
                        """

                                            class A
                                            {
                                                enum State
                                                {
                                                    StateOk = 0,
                                                    Error = 1,
                                                    Unknown = 2,
                                                    Invalid = 3
                                                }
                                            }
                            """
                    },
                    AnalyzerConfigFiles = { ("/.editorconfig", $"""
                        root = true

                        [*]
                        {editorConfigText}

                        """) },
                }
            };

            if (editorConfigText.EndsWith("AnyEnumValue", StringComparison.OrdinalIgnoreCase))
            {
                csharpTest.ExpectedDiagnostics.Add(GetCSharpResultAt(6, 25, "State"));
            }

            await csharpTest.RunAsync(TestContext.CancellationToken);

            var vbTest = new VerifyVB.Test
            {
                TestState =
                {
                    Sources =
                    {
                        """

                                            Class A
                                                Enum State
                                                    StateOk = 0
                                                    [Error] = 1
                                                    Unknown = 2
                                                    Invalid = 3
                                                End Enum
                                            End Class
                            """
                    },
                    AnalyzerConfigFiles = { ("/.editorconfig", $"""
                        root = true

                        [*]
                        {editorConfigText}

                        """) },
                }
            };

            if (editorConfigText.EndsWith("AnyEnumValue", StringComparison.OrdinalIgnoreCase))
            {
                vbTest.ExpectedDiagnostics.Add(GetBasicResultAt(4, 25, "State"));
            }

            await vbTest.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        // No data
        [DataRow("")]
        // Invalid option
        [DataRow("dotnet_code_quality.CA1712.enum_values_prefix_trigger = invalid")]
        // Valid options
        [DataRow("dotnet_code_quality.CA1712.enum_values_prefix_trigger = AnyEnumValue")]
        [DataRow("dotnet_code_quality.CA1712.enum_values_prefix_trigger = AllEnumValues")]
        [DataRow("dotnet_code_quality.CA1712.enum_values_prefix_trigger = Heuristic")]
        public async Task ThreeOfFourValuesPrefixed_DiagnosticAsync(string editorConfigText)
        {
            var csharpTest = new VerifyCS.Test
            {
                TestState =
                {
                    Sources =
                    {
                        """

                                            class A
                                            {
                                                enum State
                                                {
                                                    StateOk = 0,
                                                    StateError = 1,
                                                    StateUnknown = 2,
                                                    Invalid = 3
                                                }
                                            }
                            """
                    },
                    AnalyzerConfigFiles = { ("/.editorconfig", $"""
                        root = true

                        [*]
                        {editorConfigText}

                        """) },
                }
            };

            if (!editorConfigText.EndsWith("AllEnumValues", StringComparison.OrdinalIgnoreCase))
            {
                csharpTest.ExpectedDiagnostics.AddRange(
                    new[]
                    {
                        GetCSharpResultAt(6, 25, "State"),
                        GetCSharpResultAt(7, 25, "State"),
                        GetCSharpResultAt(8, 25, "State"),
                    });
            }

            await csharpTest.RunAsync(TestContext.CancellationToken);

            var vbTest = new VerifyVB.Test
            {
                TestState =
                {
                    Sources =
                    {
                        """

                                            Class A
                                                Enum State
                                                    StateOk = 0
                                                    StateError = 1
                                                    StateUnknown = 2
                                                    Invalid = 3
                                                End Enum
                                            End Class
                            """
                    },
                    AnalyzerConfigFiles = { ("/.editorconfig", $"""
                        root = true

                        [*]
                        {editorConfigText}

                        """) },
                }
            };

            if (!editorConfigText.EndsWith("AllEnumValues", StringComparison.OrdinalIgnoreCase))
            {
                vbTest.ExpectedDiagnostics.AddRange(
                    new[]
                    {
                        GetBasicResultAt(4, 25, "State"),
                        GetBasicResultAt(5, 25, "State"),
                        GetBasicResultAt(6, 25, "State"),
                    });
            }

            await vbTest.RunAsync(TestContext.CancellationToken);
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
