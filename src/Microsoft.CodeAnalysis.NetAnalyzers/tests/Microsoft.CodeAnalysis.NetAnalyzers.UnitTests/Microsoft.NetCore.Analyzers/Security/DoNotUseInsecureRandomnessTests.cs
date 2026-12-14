// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using Microsoft.CodeAnalysis.Testing;
using VerifyCS = Test.Utilities.CSharpSecurityCodeFixVerifier<
    Microsoft.NetCore.Analyzers.Security.DoNotUseInsecureRandomness,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;
using VerifyVB = Test.Utilities.VisualBasicSecurityCodeFixVerifier<
    Microsoft.NetCore.Analyzers.Security.DoNotUseInsecureRandomness,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;

namespace Microsoft.NetCore.Analyzers.Security.UnitTests
{
    [TestClass]
    public class DoNotUseInsecureRandomnessTests
    {
        public TestContext TestContext { get; set; }

        [TestMethod]
        public async Task Test_UsingMethodNext_OfRandom_DiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;

                class TestClass
                {
                    public void TestMethod(Random random)
                    {
                        var sensitiveVariable = random.Next();
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(8, 33, "Random"));

            await VerifyVB.VerifyAnalyzerAsync("""

                Imports System

                class TestClass
                    public Sub TestMethod(random As Random)
                        Dim sensitiveVariable As Integer
                        sensitiveVariable = random.Next()
                    End Sub
                End Class
                """, TestContext.CancellationToken,
            GetBasicResultAt(7, 29, "Random"));
        }

        [TestMethod]
        public async Task Test_UsingMethodNextDouble_OfRandom_DiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;

                class TestClass
                {
                    public void TestMethod(Random random)
                    {
                        var sensitiveVariable = random.NextDouble();
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(8, 33, "Random"));

            await VerifyVB.VerifyAnalyzerAsync("""

                Imports System

                class TestClass
                    public Sub TestMethod(random As Random)
                        Dim sensitiveVariable As Integer
                        sensitiveVariable = random.NextDouble()
                    End Sub
                End Class
                """, TestContext.CancellationToken,
            GetBasicResultAt(7, 29, "Random"));
        }

        [TestMethod]
        public async Task Test_UsingMethodGetHashCode_OfObject_NoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;

                class TestClass
                {
                    public void TestMethod(Random random)
                    {
                        var hashCode = random.GetHashCode();
                    }
                }
                """, TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System

                class TestClass
                    public Sub TestMethod(random As Random)
                        Dim hashCode As Integer
                        hashCode = random.GetHashCode()
                    End Sub
                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task Test_UsingConstructor_OfRandom_NoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;

                class TestClass
                {
                    public void TestMethod()
                    {
                        var random = new Random();
                    }
                }
                """, TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System

                class TestClass
                    public Sub TestMethod
                        Dim random As New Random
                    End Sub
                End Class
                """, TestContext.CancellationToken);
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
