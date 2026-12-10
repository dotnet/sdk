// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using Microsoft.CodeAnalysis.Testing;
using VerifyCS = Test.Utilities.CSharpCodeFixVerifier<
    Microsoft.NetCore.Analyzers.Runtime.DoNotRaiseReservedExceptionTypesAnalyzer,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;
using VerifyVB = Test.Utilities.VisualBasicCodeFixVerifier<
    Microsoft.NetCore.Analyzers.Runtime.DoNotRaiseReservedExceptionTypesAnalyzer,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;

namespace Microsoft.NetCore.Analyzers.Runtime.UnitTests
{
    [TestClass]
    public class DoNotRaiseReservedExceptionTypesTests
    {
        public TestContext TestContext { get; set; }

        [TestMethod]
        public async Task CreateSystemNotImplementedExceptionAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;

                namespace TestNamespace
                {
                    class TestClass
                    {
                        private static void TestMethod()
                        {
                            throw new NotImplementedException();
                        }
                    }
                }
                """, TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System

                Namespace TestNamespace
                	Class TestClass
                		Private Shared Sub TestMethod()
                            Throw New NotImplementedException()
                		End Sub
                	End Class
                End Namespace
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CreateSystemExceptionAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;

                namespace TestNamespace
                {
                    class TestClass
                    {
                        private static void TestMethod()
                        {
                            throw new Exception();
                        }
                    }
                }
                """, TestContext.CancellationToken,
            GetTooGenericCSharpResultAt(10, 19, "System.Exception"));

            await VerifyVB.VerifyAnalyzerAsync("""

                Imports System

                Namespace TestNamespace
                	Class TestClass
                		Private Shared Sub TestMethod()
                            Throw New Exception()
                		End Sub
                	End Class
                End Namespace
                """, TestContext.CancellationToken,
            GetTooGenericBasicResultAt(7, 19, "System.Exception"));
        }

        [TestMethod]
        public async Task CreateSystemStackOverflowExceptionAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;

                namespace TestNamespace
                {
                    class TestClass
                    {
                        private static void TestMethod()
                        {
                            throw new StackOverflowException();
                        }
                    }
                }
                """, TestContext.CancellationToken,
            GetReservedCSharpResultAt(10, 19, "System.StackOverflowException"));

            await VerifyVB.VerifyAnalyzerAsync("""

                Imports System

                Namespace TestNamespace
                	Class TestClass
                		Private Shared Sub TestMethod()
                            Throw New StackOverflowException()
                		End Sub
                	End Class
                End Namespace
                """, TestContext.CancellationToken,
            GetReservedBasicResultAt(7, 19, "System.StackOverflowException"));
        }

        private DiagnosticResult GetTooGenericCSharpResultAt(int line, int column, string callee)
#pragma warning disable RS0030 // Do not use banned APIs
            => VerifyCS.Diagnostic(DoNotRaiseReservedExceptionTypesAnalyzer.TooGenericRule)
                .WithLocation(line, column)
#pragma warning restore RS0030 // Do not use banned APIs
                .WithArguments(callee);

        private DiagnosticResult GetTooGenericBasicResultAt(int line, int column, string callee)
#pragma warning disable RS0030 // Do not use banned APIs
            => VerifyVB.Diagnostic(DoNotRaiseReservedExceptionTypesAnalyzer.TooGenericRule)
                .WithLocation(line, column)
#pragma warning restore RS0030 // Do not use banned APIs
                .WithArguments(callee);

        private DiagnosticResult GetReservedCSharpResultAt(int line, int column, string callee)
#pragma warning disable RS0030 // Do not use banned APIs
           => VerifyCS.Diagnostic(DoNotRaiseReservedExceptionTypesAnalyzer.ReservedRule)
               .WithLocation(line, column)
#pragma warning restore RS0030 // Do not use banned APIs
               .WithArguments(callee);

        private DiagnosticResult GetReservedBasicResultAt(int line, int column, string callee)
#pragma warning disable RS0030 // Do not use banned APIs
            => VerifyVB.Diagnostic(DoNotRaiseReservedExceptionTypesAnalyzer.ReservedRule)
                .WithLocation(line, column)
#pragma warning restore RS0030 // Do not use banned APIs
                .WithArguments(callee);
    }
}