// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using Microsoft.CodeAnalysis.Testing;
using Test.Utilities;
using VerifyCS = Test.Utilities.CSharpCodeFixVerifier<
    Microsoft.CodeQuality.Analyzers.QualityGuidelines.AssigningSymbolAndItsMemberInSameStatement,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;

namespace Microsoft.CodeQuality.Analyzers.UnitTests.QualityGuidelines
{
    [TestClass]
    public class AssigningSymbolAndItsMemberInSameStatementTests
    {
        public TestContext TestContext { get; set; }

        [TestMethod]
        public async Task CSharpReassignLocalVariableAndReferToItsFieldAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                public class C
                {
                    public C Field;
                }

                public class Test
                {
                    public void Method()
                    {
                        C a = new C(), b = new C();
                        a.Field = a = b;
                    }
                }

                """, TestContext.CancellationToken,
            GetCSharpResultAt(12, 9, "a", "Field"));
        }

        [TestMethod]
        public async Task CSharpReassignLocalVariableAndReferToItsPropertyAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                public class C
                {
                    public C Property { get; set; }
                }

                public class Test
                {
                    public void Method()
                    {
                        C a = new C(), b = new C(), c;
                        a.Property = c = a = b;
                    }
                }

                """, TestContext.CancellationToken,
            GetCSharpResultAt(12, 9, "a", "Property"));
        }

        [TestMethod]
        public async Task CSharpReassignLocalVariablesPropertyAndReferToItsPropertyAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                public class C
                {
                    public C Property { get; set; }
                }

                public class Test
                {
                    public void Method()
                    {
                        C a = new C(), b = new C();
                        a.Property.Property = a.Property = b;
                    }
                }

                """, TestContext.CancellationToken,
            GetCSharpResultAt(12, 9, "a.Property", "Property"));
        }

        [TestMethod]
        public async Task CSharpReassignLocalVariableAndItsPropertyAndReferToItsPropertyAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                public class C
                {
                    public C Property { get; set; }
                }

                public class Test
                {
                    public void Method()
                    {
                        C a = new C(), b = new C();
                        a.Property.Property = a.Property = a = b;
                    }
                }

                """, TestContext.CancellationToken,
            GetCSharpResultAt(12, 9, "a.Property", "Property"),
            GetCSharpResultAt(12, 31, "a", "Property"));
        }

        [TestMethod]
        public async Task CSharpReferToFieldOfReferenceTypeLocalVariableAfterItsReassignmentAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                public class C
                {
                    public C Field;
                }

                public class Test
                {
                    static C x, y;

                    public void Method()
                    {
                        x.Field = x = y;
                    }
                }

                """, TestContext.CancellationToken,
            GetCSharpResultAt(13, 9, "x", "Field"));
        }

        [TestMethod]
        public async Task CSharpReassignGlobalVariableAndReferToItsFieldAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                public class C
                {
                    public C Property { get; set; }
                }

                public class Test
                {
                    static C x, y;

                    public void Method()
                    {
                        x.Property.Property = x.Property = y;
                    }
                }

                """, TestContext.CancellationToken,
            GetCSharpResultAt(13, 9, "x.Property", "Property"));
        }

        [TestMethod]
        public async Task CSharpReassignGlobalVariableAndItsPropertyAndReferToItsPropertyAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                public class C
                {
                    public C Property { get; set; }
                }

                public class Test
                {
                    static C x, y;

                    public void Method()
                    {
                        x.Property.Property = x.Property = x = y;
                    }
                }

                """, TestContext.CancellationToken,
            GetCSharpResultAt(13, 9, "x.Property", "Property"),
            GetCSharpResultAt(13, 31, "x", "Property"));
        }

        [TestMethod]
        public async Task CSharpReassignGlobalPropertyAndItsPropertyAndReferToItsPropertyAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                public class C
                {
                    public C Property { get; set; }
                }

                public class Test
                {
                    static C x { get; set; }
                    static C y { get; set; }

                    public void Method()
                    {
                        x.Property.Property = x.Property = x = y;
                    }
                }

                """, TestContext.CancellationToken,
            GetCSharpResultAt(14, 9, "x.Property", "Property"),
            GetCSharpResultAt(14, 31, "x", "Property"));
        }

        [TestMethod]
        public async Task CSharpReassignSecondLocalVariableAndReferToItsPropertyOfFirstVariableAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                public class C
                {
                    public C Property { get; set; }
                }

                public class Test
                {
                    public void Method()
                    {
                        C a = new C(), b;
                        a.Property = b = a;
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CSharpReassignPropertyOfFirstLocalVariableWithSecondAndReferToPropertyOfSecondVariableAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                public class C
                {
                    public C Property { get; set; }
                }

                public class Test
                {
                    public void Method()
                    {
                        C a = new C(), b = new C(), c;
                        b.Property.Property = a.Property = b;
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CSharpReassignPropertyOfFirstLocalVariableWithThirdAndReferToPropertyOfSecondVariableAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                public class C
                {
                    public C Property { get; set; }
                }

                public class Test
                {
                    public void Method()
                    {
                        C a = new C(), b = new C(), c = new C();
                        b.Property.Property = a.Property = c;
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CSharpReassignMethodParameterAndReferToItsPropertyAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                public class C
                {
                    public C Property { get; set; }
                }

                public class Test
                {
                    public void Method(C b)
                    {
                        C a = new C();
                        b.Property = b = a;
                    }
                }

                """, TestContext.CancellationToken,
            GetCSharpResultAt(12, 9, "b", "Property"));
        }

        [TestMethod]
        public async Task CSharpReassignLocalValueTypeVariableAndReferToItsFieldAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                public struct S
                {
                    public S {|CS0523:Field|};
                }

                public class Test
                {
                    public void Method()
                    {
                        S a, b = new S();
                        a.Field = a = b;
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CSharpReassignLocalValueTypeVariableAndReferToItsPropertyAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                public struct S
                {
                    public S Property { get => default; set { } }
                }

                public class Test
                {
                    public void Method()
                    {
                        S a, b = new S();
                        a.Property = a = b;
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CSharpAssignmentInCodeWithOperationNoneAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                public struct Test
                {
                    public System.IntPtr PtrField;
                    public unsafe void Method(Test a, Test *b)
                    {
                        b->PtrField = a.PtrField;
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        [WorkItem(2889, "https://github.com/dotnet/roslyn-analyzers/issues/2889")]
        public async Task CSharpAssignmentLocalReferenceOperationAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                public static class Class1
                {
                    public static void SomeMethod()
                    {
                        var u = new System.UriBuilder();
                        u.Host = u.Path = string.Empty;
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
