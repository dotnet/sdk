// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using Microsoft.CodeAnalysis.Testing;
using VerifyCS = Test.Utilities.CSharpCodeFixVerifier<
    Microsoft.CodeQuality.Analyzers.QualityGuidelines.DoNotRaiseExceptionsInExceptionClausesAnalyzer,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;
using VerifyVB = Test.Utilities.VisualBasicCodeFixVerifier<
    Microsoft.CodeQuality.Analyzers.QualityGuidelines.DoNotRaiseExceptionsInExceptionClausesAnalyzer,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;

namespace Microsoft.CodeQuality.Analyzers.QualityGuidelines.UnitTests
{
    [TestClass]
    public class DoNotRaiseExceptionsInExceptionClausesTests
    {
        public TestContext TestContext { get; set; }

        [TestMethod]
        public async Task CSharpSimpleCaseAsync()
        {
            var code = """

                using System;

                public class Test
                {
                    public void Method()
                    {
                        try
                        {
                            throw new Exception();
                        }
                        catch (ArgumentException e)
                        {
                            throw new Exception();
                        }
                        catch
                        {
                            throw new Exception();
                        }
                        finally
                        {
                            throw new Exception();
                        }
                    }
                }

                """;
            await VerifyCS.VerifyAnalyzerAsync(code, TestContext.CancellationToken,
                GetCSharpResultAt(22, 13));
        }

        [TestMethod]
        public async Task BasicSimpleCaseAsync()
        {
            var code = """

                Imports System

                Public Class Test
                    Public Sub Method()
                        Try
                            Throw New Exception()
                        Catch e As ArgumentException
                            Throw New Exception()
                        Catch
                            Throw New Exception()
                        Finally
                            Throw New Exception()
                        End Try
                    End Sub
                End Class

                """;
            await VerifyVB.VerifyAnalyzerAsync(code, TestContext.CancellationToken,
                GetBasicResultAt(13, 13));
        }

        [TestMethod]
        public async Task CSharpNestedFinallyAsync()
        {
            var code = """

                using System;

                public class Test
                {
                    public static void Main()
                    {
                        try
                        {
                        }
                        finally
                        {
                            try
                            {
                                throw new Exception();
                            }
                            catch
                            {
                                throw new Exception();
                            }
                            finally
                            {
                                throw new Exception();
                            }
                            throw new Exception();
                        }
                    }
                }

                """;
            await VerifyCS.VerifyAnalyzerAsync(code, TestContext.CancellationToken,
                GetCSharpResultAt(15, 17),
                GetCSharpResultAt(19, 17),
                GetCSharpResultAt(23, 17),
                GetCSharpResultAt(25, 13));
        }

        [TestMethod]
        public async Task BasicNestedFinallyAsync()
        {
            var code = """

                Imports System

                Public Class Test
                    Public Sub Method()
                        Try
                        Finally
                            Try
                                Throw New Exception()
                            Catch
                                Throw New Exception()
                            Finally
                                Throw New Exception()
                            End Try
                            Throw New Exception()
                        End Try
                    End Sub
                End Class

                """;
            await VerifyVB.VerifyAnalyzerAsync(code, TestContext.CancellationToken,
                GetBasicResultAt(9, 17),
                GetBasicResultAt(11, 17),
                GetBasicResultAt(13, 17),
                GetBasicResultAt(15, 13));
        }

        private static DiagnosticResult GetCSharpResultAt(int line, int column)
#pragma warning disable RS0030 // Do not use banned APIs
            => VerifyCS.Diagnostic()
                .WithLocation(line, column);
#pragma warning restore RS0030 // Do not use banned APIs

        private static DiagnosticResult GetBasicResultAt(int line, int column)
#pragma warning disable RS0030 // Do not use banned APIs
            => VerifyVB.Diagnostic()
                .WithLocation(line, column);
#pragma warning restore RS0030 // Do not use banned APIs
    }
}