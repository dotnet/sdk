// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using Microsoft.CodeAnalysis.Testing;
using Test.Utilities;
using VerifyCS = Test.Utilities.CSharpSecurityCodeFixVerifier<
    Microsoft.NetCore.Analyzers.Security.DoNotSetSwitch,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;
using VerifyVB = Test.Utilities.VisualBasicSecurityCodeFixVerifier<
    Microsoft.NetCore.Analyzers.Security.DoNotSetSwitch,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;

namespace Microsoft.NetCore.Analyzers.Security.UnitTests
{
    [TestClass]
    public class DoNotDisableUsingServicePointManagerSecurityProtocolsTests
    {
        public TestContext TestContext { get; set; }

        [TestMethod]
        public async Task DocSample1_CSharp_ViolationAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;

                public class ExampleClass
                {
                    public void ExampleMethod()
                    {
                        // CA5378 violation
                        AppContext.SetSwitch("Switch.System.ServiceModel.DisableUsingServicePointManagerSecurityProtocols", true);
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(9, 9, "SetSwitch"));
        }

        [TestMethod]
        public async Task DocSample1_VB_ViolationAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""

                Imports System

                Public Class ExampleClass
                    Public Sub ExampleMethod()
                        ' CA5378 violation
                        AppContext.SetSwitch("Switch.System.ServiceModel.DisableUsingServicePointManagerSecurityProtocols", true)
                    End Sub
                End Class
                """, TestContext.CancellationToken,
            GetBasicResultAt(7, 9, "SetSwitch"));
        }

        [TestMethod]
        public async Task DocSample1_CSharp_SolutionAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;

                public class ExampleClass
                {
                    public void ExampleMethod()
                    {
                        AppContext.SetSwitch("Switch.System.ServiceModel.DisableUsingServicePointManagerSecurityProtocols", false);
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task DocSample1_VB_SolutionAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System

                Public Class ExampleClass
                    Public Sub ExampleMethod()
                        AppContext.SetSwitch("Switch.System.ServiceModel.DisableUsingServicePointManagerSecurityProtocols", false)
                    End Sub
                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task TestBoolDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;

                class TestClass
                {
                    public void TestMethod()
                    {
                        AppContext.SetSwitch("Switch.System.ServiceModel.DisableUsingServicePointManagerSecurityProtocols", true);
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(8, 9, "SetSwitch"));
        }

        [TestMethod]
        public async Task TestEquationDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;

                class TestClass
                {
                    public void TestMethod()
                    {
                        AppContext.SetSwitch("Switch.System.ServiceModel.DisableUsingServicePointManagerSecurityProtocols", 1 + 2 == 3);
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(8, 9, "SetSwitch"));
        }

        [TestMethod]
        public async Task TestConditionalOperatorDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;

                class TestClass
                {
                    public void TestMethod()
                    {
                        AppContext.SetSwitch("Switch.System.ServiceModel.DisableUsingServicePointManagerSecurityProtocols", 1 == 1 ? true : false);
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(8, 9, "SetSwitch"));
        }

        [TestMethod]
        public async Task TestWithConstantSwitchNameDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;

                class TestClass
                {
                    public void TestMethod()
                    {
                        const string constSwitchName = "Switch.System.ServiceModel.DisableUsingServicePointManagerSecurityProtocols";
                        AppContext.SetSwitch(constSwitchName, true);
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(9, 9, "SetSwitch"));
        }

        [TestMethod]
        public async Task TestBoolNoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;

                class TestClass
                {
                    public void TestMethod()
                    {
                        AppContext.SetSwitch("Switch.System.ServiceModel.DisableUsingServicePointManagerSecurityProtocols", false);
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task TestEquationNoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;

                class TestClass
                {
                    public void TestMethod()
                    {
                        AppContext.SetSwitch("Switch.System.ServiceModel.DisableUsingServicePointManagerSecurityProtocols", 1 + 2 != 3);
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task TestConditionalOperatorNoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;

                class TestClass
                {
                    public void TestMethod()
                    {
                        AppContext.SetSwitch("Switch.System.ServiceModel.DisableUsingServicePointManagerSecurityProtocols", 1 == 1 ? false : true);
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task TestSwitchNameNullNoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;

                class TestClass
                {
                    public void TestMethod()
                    {
                        AppContext.SetSwitch(null, true);
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        [TestProperty(Traits.DataflowAnalysis, Traits.Dataflow.ValueContentAnalysis)]
        public async Task TestSwitchNameVariableNoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;

                class TestClass
                {
                    public void TestMethod()
                    {
                        string switchName = "Switch.System.ServiceModel.DisableUsingServicePointManagerSecurityProtocols";
                        AppContext.SetSwitch(switchName, true);
                    }
                }
                """, TestContext.CancellationToken,
                GetCSharpResultAt(9, 9, "SetSwitch"));
        }

        //Ideally, we would generate a diagnostic in this case.
        [TestMethod]
        public async Task TestBoolParseNoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;

                class TestClass
                {
                    public void TestMethod()
                    {
                        AppContext.SetSwitch("Switch.System.ServiceModel.DisableUsingServicePointManagerSecurityProtocols", bool.Parse("true"));
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        [DataRow("")]
        [DataRow("dotnet_code_quality.excluded_symbol_names = ExampleMethod")]
        [DataRow("dotnet_code_quality.CA5378.excluded_symbol_names = ExampleMethod")]
        [DataRow("dotnet_code_quality.CA5378.excluded_symbol_names = ExampleMet*")]
        [DataRow("dotnet_code_quality.dataflow.excluded_symbol_names = ExampleMethod")]
        public async Task EditorConfigConfiguration_ExcludedSymbolNamesWithValueOptionAsync(string editorConfigText)
        {
            var test = new VerifyCS.Test
            {
                TestState =
                {
                    Sources =
                    {
                        """

                            using System;

                            public class ExampleClass
                            {
                                public void ExampleMethod()
                                {
                                    // CA5378 violation
                                    AppContext.SetSwitch("Switch.System.ServiceModel.DisableUsingServicePointManagerSecurityProtocols", true);
                                }
                            }
                            """
                    },
                    AnalyzerConfigFiles = { ("/.editorconfig", $"""
                        root = true

                        [*]
                        {editorConfigText}

                        """) }
                },
            };

            if (editorConfigText.Length == 0)
            {
                test.ExpectedDiagnostics.Add(GetCSharpResultAt(9, 9, "SetSwitch"));
            }

            await test.RunAsync(TestContext.CancellationToken);
        }

        private static DiagnosticResult GetCSharpResultAt(int line, int column, params string[] arguments)
#pragma warning disable RS0030 // Do not use banned APIs
            => VerifyCS.Diagnostic(DoNotSetSwitch.DoNotDisableSpmSecurityProtocolsRule)
                .WithLocation(line, column)
#pragma warning restore RS0030 // Do not use banned APIs
                .WithArguments(arguments);

        private static DiagnosticResult GetBasicResultAt(int line, int column, params string[] arguments)
#pragma warning disable RS0030 // Do not use banned APIs
            => VerifyVB.Diagnostic(DoNotSetSwitch.DoNotDisableSpmSecurityProtocolsRule)
                .WithLocation(line, column)
#pragma warning restore RS0030 // Do not use banned APIs
                .WithArguments(arguments);
    }
}
