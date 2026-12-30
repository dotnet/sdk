// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using Test.Utilities;
using VerifyCS = Test.Utilities.CSharpCodeFixVerifier<
    Microsoft.CodeQuality.Analyzers.QualityGuidelines.RethrowToPreserveStackDetailsAnalyzer,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;
using VerifyVB = Test.Utilities.VisualBasicCodeFixVerifier<
    Microsoft.CodeQuality.Analyzers.QualityGuidelines.RethrowToPreserveStackDetailsAnalyzer,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;

namespace Microsoft.CodeQuality.Analyzers.QualityGuidelines.UnitTests
{
    [TestClass]
    public class RethrowToPreserveStackDetailsTests
    {
        public TestContext TestContext { get; set; }

        [TestMethod]
        public async Task CA2200_NoDiagnosticsForRethrowAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;

                class Program
                {
                    void CatchAndRethrowImplicitly()
                    {
                        try
                        {
                            throw new ArithmeticException();
                        }
                        catch (ArithmeticException e)
                        {
                            throw;
                        }
                    }
                }
                """, TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System
                Class Program
                    Sub CatchAndRethrowExplicitly()
                        Try
                            Throw New ArithmeticException()
                        Catch ex As Exception
                            Throw
                        End Try
                    End Sub
                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA2200_NoDiagnosticsForThrowAnotherExceptionAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;

                class Program
                {
                    void CatchAndRethrowExplicitly()
                    {
                        try
                        {
                            throw new ArithmeticException();
                            throw new Exception();
                        }
                        catch (ArithmeticException e)
                        {
                            var i = new Exception();
                            throw i;
                        }
                    }
                }
                """, TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System
                Class Program
                    Sub CatchAndRethrowExplicitly()
                        Try
                            Throw New ArithmeticException()
                            Throw New Exception()
                        Catch ex As Exception
                            Dim i As New Exception()
                            Throw i
                        End Try
                    End Sub
                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        [WorkItem(4280, "https://github.com/dotnet/roslyn-analyzers/issues/4280")]
        public async Task CA2200_NoDiagnosticsForThrowAnotherExceptionInWhenClauseAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                public abstract class C
                {
                    public void M()
                    {
                        try
                        {
                        }
                        catch (Exception ex) when (Map(ex, out Exception mappedEx))
                        {
                            throw mappedEx;
                        }
                    }
                    protected abstract bool Map(Exception ex, out Exception ex2);
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        [WorkItem(4280, "https://github.com/dotnet/roslyn-analyzers/issues/4280")]
        public async Task CA2200_NoDiagnosticsForThrowAnotherExceptionInWhenClauseWithoutVariableDeclaratorAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;

                public abstract class C
                {
                    public void M()
                    {
                        try
                        {
                        }
                        catch (Exception) when (Map(out Exception ex))
                        {
                            throw ex;
                        }
                    }

                    protected abstract bool Map(out Exception ex);
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        [DataRow(CodeAnalysis.CSharp.LanguageVersion.CSharp7)]
        [DataRow(CodeAnalysis.CSharp.LanguageVersion.CSharp10)]
        public async Task CA2200_DiagnosticForThrowCaughtExceptionAsync(Microsoft.CodeAnalysis.CSharp.LanguageVersion languageVersion)
        {
            await new VerifyCS.Test
            {
                TestCode = """
                    using System;

                    class Program
                    {
                        void CatchAndRethrowExplicitly()
                        {
                            try
                            {
                                ThrowException();
                            }
                            catch (ArithmeticException e)
                            {
                                [|throw e;|]
                            }
                        }

                        void ThrowException()
                        {
                            throw new ArithmeticException();
                        }
                    }
                    """,
                LanguageVersion = languageVersion,
            }.RunAsync(TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System
                Class Program
                    Sub CatchAndRethrowExplicitly()

                        Try
                            Throw New ArithmeticException()
                        Catch e As ArithmeticException
                            [|Throw e|]
                        End Try
                    End Sub
                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA2200_NoDiagnosticsForThrowCaughtReassignedExceptionAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;

                class Program
                {
                    void CatchAndRethrowExplicitlyReassigned()
                    {
                        try
                        {
                            ThrowException();
                        }
                        catch (SystemException e)
                        {
                            e = new ArithmeticException();
                            throw e;
                        }
                    }

                    void ThrowException()
                    {
                        throw new SystemException();
                    }
                }
                """, TestContext.CancellationToken);
            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System
                Class Program
                    Sub CatchAndRethrowExplicitly()

                        Try
                            Throw New Exception()
                        Catch e As Exception
                            e = New ArithmeticException()
                            Throw e
                        End Try
                    End Sub
                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA2200_NoDiagnosticsForEmptyBlockAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;

                class Program
                {
                    void CatchAndRethrowExplicitlyReassigned()
                    {
                        try
                        {
                            ThrowException();
                        }
                        catch (SystemException e)
                        {

                        }
                    }

                    void ThrowException()
                    {
                        throw new SystemException();
                    }
                }
                """, TestContext.CancellationToken);
            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System
                Class Program
                    Sub CatchAndRethrowExplicitly()

                        Try
                            Throw New Exception()
                        Catch e As Exception

                        End Try
                    End Sub
                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA2200_NoDiagnosticsForThrowCaughtExceptionInAnotherScopeAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;

                class Program
                {
                    void CatchAndRethrowExplicitly()
                    {
                        try
                        {
                            ThrowException();
                        }
                        catch (ArithmeticException e)
                        {
                            [|throw e;|]
                        }
                    }

                    void ThrowException()
                    {
                        throw new ArithmeticException();
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA2200_SingleDiagnosticForThrowCaughtExceptionInSpecificScopeAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System
                Class Program
                    Sub CatchAndRethrowExplicitly()

                        Try
                            Throw New ArithmeticException()
                        Catch e As ArithmeticException
                            [|Throw e|]
                        Catch e As Exception
                            [|Throw e|]
                        End Try
                    End Sub
                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA2200_MultipleDiagnosticsForThrowCaughtExceptionAtMultiplePlacesAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;

                class Program
                {
                    void CatchAndRethrowExplicitly()
                    {
                        try
                        {
                            ThrowException();
                        }
                        catch (ArithmeticException e)
                        {
                            [|throw e;|]
                        }
                        catch (Exception e)
                        {
                            [|throw e;|]
                        }
                    }

                    void ThrowException()
                    {
                        throw new ArithmeticException();
                    }
                }
                """, TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System
                Class Program
                    Sub CatchAndRethrowExplicitly()

                        Try
                            Throw New ArithmeticException()
                        Catch e As ArithmeticException
                            [|Throw e|]
                        Catch e As Exception
                            [|Throw e|]
                        End Try
                    End Sub
                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA2200_NoDiagnosticForThrowOuterCaughtExceptionAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;

                class Program
                {
                    void CatchAndRethrowExplicitly()
                    {
                        try
                        {
                            throw new ArithmeticException();
                        }
                        catch (ArithmeticException e)
                        {
                            try
                            {
                                throw new ArithmeticException();
                            }
                            catch (ArithmeticException i)
                            {
                                throw e;
                            }
                        }
                    }
                }
                """, TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System
                Class Program
                    Sub CatchAndRethrowExplicitly()

                        Try
                            Throw New ArithmeticException()
                        Catch e As ArithmeticException
                            Try
                                Throw New ArithmeticException()
                            Catch ex As Exception
                                Throw e
                            End Try
                        End Try
                    End Sub
                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA2200_NoDiagnosticsForNestingWithCompileErrorsAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;

                class Program
                {
                    void CatchAndRethrowExplicitly()
                    {
                        try
                        {
                            try
                            {
                                throw new ArithmeticException();
                            }
                            catch (ArithmeticException e)
                            {
                                throw;
                            }
                            catch ({|CS0160:ArithmeticException|})
                            {
                                try
                                {
                                    throw new ArithmeticException();
                                }
                                catch (ArithmeticException i)
                                {
                                    throw {|CS0103:e|};
                                }
                            }
                        }
                        catch (Exception e)
                        {
                            throw;
                        }
                    }
                }
                """, TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System
                Class Program
                    Sub CatchAndRethrowExplicitly()
                        Try
                            Try
                                Throw New ArithmeticException()
                            Catch ex As ArithmeticException
                                Throw
                            Catch i As ArithmeticException
                                Try
                                    Throw New ArithmeticException()
                                Catch e As Exception
                                    Throw {|BC30451:ex|}
                                End Try
                            End Try
                        Catch ex As Exception
                            Throw
                        End Try
                    End Sub
                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA2200_NoDiagnosticsForCatchWithoutIdentifierAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;

                class Program
                {
                    void CatchAndRethrow(Exception exception)
                    {
                        try
                        {
                        }
                        catch (Exception)
                        {
                            var finalException = new InvalidOperationException("aaa", exception);
                            throw finalException;
                        }
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        [WorkItem(2167, "https://github.com/dotnet/roslyn-analyzers/issues/2167")]
        public async Task CA2200_NoDiagnosticsForCatchWithoutArgumentAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;

                class Program
                {
                    void CatchAndRethrow(Exception exception)
                    {
                        try
                        {
                        }
                        catch
                        {
                            var finalException = new InvalidOperationException("aaa", exception);
                            throw finalException;
                        }
                    }
                }
                """, TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System
                Class Program
                    Sub CatchAndRethrow(exception As Exception)
                        Try

                        Catch
                            Dim finalException = new InvalidOperationException("aaa", exception)
                            Throw finalException
                        End Try
                    End Sub
                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA2200_DiagnosticsForThrowCaughtExceptionInLocalMethodAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;

                class Program
                {
                    void CatchAndRethrowExplicitly()
                    {
                        try
                        {
                        }
                        catch (Exception e)
                        {
                            DoThrow();

                            void DoThrow()
                            {
                                throw e;
                            }
                        }
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA2200_NoDiagnosticsForThrowCaughtExceptionInLocalMethodAfterReassignmentAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;

                class Program
                {
                    void CatchAndRethrowExplicitly()
                    {
                        try
                        {
                        }
                        catch (Exception e)
                        {
                            e = new ArgumentException();
                            DoThrow();

                            void DoThrow()
                            {
                                throw e; // This should not fire.
                            }
                        }
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA2200_NoDiagnosticsForThrowCaughtExceptionInActionOrFuncAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;

                class Program
                {
                    void CatchAndRethrowExplicitly()
                    {
                        try
                        {
                        }
                        catch (Exception e)
                        {
                            Action DoThrowAction = () =>
                            {
                                throw e;
                            };

                            Func<int> DoThrowFunc = () =>
                            {
                                throw e;
                            };


                            DoThrowAction();
                            var result = DoThrowFunc();
                        }
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA2200_NoDiagnosticsForThrowVariableAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;

                class Program
                {
                    void M()
                    {
                        var e = new ArithmeticException();
                        throw e;
                    }
                }
                """, TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System
                Class Program
                    Sub M()
                        Dim e = New ArithmeticException()
                        Throw e
                    End Sub
                End Class
                """, TestContext.CancellationToken);
        }
    }
}
