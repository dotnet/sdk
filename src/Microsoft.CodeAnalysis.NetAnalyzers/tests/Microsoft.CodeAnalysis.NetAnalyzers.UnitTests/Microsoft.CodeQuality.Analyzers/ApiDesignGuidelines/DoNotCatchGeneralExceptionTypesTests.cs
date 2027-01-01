// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis.Testing;
using Microsoft.CodeQuality.Analyzers.ApiDesignGuidelines;
using Test.Utilities;
using VerifyCS = Test.Utilities.CSharpCodeFixVerifier<
    Microsoft.CodeQuality.Analyzers.ApiDesignGuidelines.DoNotCatchGeneralExceptionTypesAnalyzer,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;
using VerifyVB = Test.Utilities.VisualBasicCodeFixVerifier<
    Microsoft.CodeQuality.Analyzers.ApiDesignGuidelines.DoNotCatchGeneralExceptionTypesAnalyzer,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;

namespace Microsoft.ApiDesignGuidelines.Analyzers.UnitTests
{
    [TestClass]
    public class DoNotCatchGeneralExceptionTypesTests
    {
        [TestMethod, WorkItem(3748, "https://github.com/dotnet/roslyn-analyzers/issues/3748")]
        public async Task CSharp_ReturningFaultedTaskPropagatesTheCaughtExceptionAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                using System.Threading.Tasks;

                class C
                {
                    public Task Propagate()
                    {
                        try { return Work(); }
                        catch (Exception ex) { return Task.FromException(ex); }
                    }

                    public Task ReplaceException()
                    {
                        try { return Work(); }
                        [|catch|] (Exception) { return Task.FromException(new InvalidOperationException()); }
                    }

                    private static Task Work() => throw new InvalidOperationException();
                }
                """);
        }

        [TestMethod, WorkItem(3748, "https://github.com/dotnet/roslyn-analyzers/issues/3748")]
        public async Task Basic_ReturningFaultedTaskPropagatesTheCaughtExceptionAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System
                Imports System.Threading.Tasks

                Class C
                    Public Function Propagate() As Task(Of Integer)
                        Try
                            Return Work()
                        Catch ex As Exception
                            Return Task.FromException(Of Integer)(ex)
                        End Try
                    End Function

                    Public Function SwallowConditionally(propagate As Boolean) As Task(Of Integer)
                        Try
                            Return Work()
                        [|Catch|] ex As Exception
                            If propagate Then Return Task.FromException(Of Integer)(ex)
                            Return Task.FromResult(0)
                        End Try
                    End Function

                    Private Shared Function Work() As Task(Of Integer)
                        Throw New InvalidOperationException()
                    End Function
                End Class
                """);
        }

        [TestMethod, WorkItem(3748, "https://github.com/dotnet/roslyn-analyzers/issues/3748")]
        public async Task CSharp_ReturningFaultedTaskAfterOtherStatementsPropagatesTheCaughtExceptionAsync()
        {
            await new VerifyCS.Test
            {
                ReferenceAssemblies = ReferenceAssemblies.Net.Net50,
                TestCode = """
                    using System;
                    using System.Threading.Tasks;

                    class C
                    {
                        public Task LogThenPropagate()
                        {
                            try { return Work(); }
                            catch (Exception ex)
                            {
                                Log(ex);
                                return Task.FromException(ex);
                            }
                        }

                        public ValueTask PropagateValueTask()
                        {
                            try { return new ValueTask(Work()); }
                            catch (Exception ex) { return ValueTask.FromException(ex); }
                        }

                        public ValueTask<int> PropagateGenericValueTask()
                        {
                            try { return new ValueTask<int>(0); }
                            catch (Exception ex)
                            {
                                Log(ex);
                                return ValueTask.FromException<int>(ex);
                            }
                        }

                        public Task SwallowConditionally(bool propagate)
                        {
                            try { return Work(); }
                            [|catch|] (Exception ex)
                            {
                                if (!propagate) return Task.CompletedTask;
                                return Task.FromException(ex);
                            }
                        }

                        public Task LogWithLambdaThenPropagate()
                        {
                            try { return Work(); }
                            catch (Exception ex)
                            {
                                Log(() => ex.Message);
                                return Task.FromException(ex);
                            }
                        }

                        public Task SwallowInRetryLoop()
                        {
                            for (int attempt = 0; ; attempt++)
                            {
                                try { return Work(); }
                                [|catch|] (Exception ex)
                                {
                                    if (attempt < 3) continue;
                                    return Task.FromException(ex);
                                }
                            }
                        }

                        private static void Log(Exception ex) { }

                        private static void Log(Func<string> message) { }

                        private static Task Work() => throw new InvalidOperationException();
                    }
                    """,
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod]
        public async Task CSharp_ReturningFaultedTaskFromAsyncLambdaDoesNotPropagateTheCaughtExceptionAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                using System.Threading.Tasks;

                class C
                {
                    public Func<Task<Task>> CreateCallback() => async () =>
                    {
                        try { return await WorkAsync(); }
                        [|catch|] (Exception ex) { return Task.FromException(ex); }
                    };

                    private static Task<Task> WorkAsync() => throw new InvalidOperationException();
                }
                """);
        }

        [TestMethod]
        public async Task Basic_ReturningFaultedTaskFromAsyncMethodDoesNotPropagateTheCaughtExceptionAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System
                Imports System.Threading.Tasks

                Class C
                    Public Async Function M() As Task(Of Task)
                        Try
                            Return Await WorkAsync()
                        [|Catch|] ex As Exception
                            Return Task.FromException(ex)
                        End Try
                    End Function

                    Private Shared Function WorkAsync() As Task(Of Task)
                        Throw New InvalidOperationException()
                    End Function
                End Class
                """);
        }

        [TestMethod]
        public async Task CSharp_Diagnostic_GeneralCatchAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync(@"
            using System;
            using System.IO;

            namespace TestNamespace
            {
                class TestClass
                {
                    public static void TestMethod()
                    {
                        try 
                        {
                            FileStream fileStream = new FileStream(""name"", FileMode.Create);
                        }
                        catch (IOException e)
                        {
                        }
                        [|catch|]
                        {
                        }
                    }
                }
            }");
        }

        [TestMethod]
        public async Task Basic_Diagnostic_GeneralCatchAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync(@"
            Imports System.IO

            Namespace TestNamespace
                Class TestClass
                    Public Shared Sub TestMethod()
                        Try
                            Dim fileStream As New FileStream(""name"", FileMode.Create)
                        Catch e As IOException
                        [|Catch|]
                        End Try
                    End Sub
                End Class
            End Namespace
            ");
        }

        [TestMethod]
        public async Task CSharp_Diagnostic_GeneralCatchInGetAccessorAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync(@"
            using System;
            using System.IO;

            namespace TestNamespace
            {
                class TestClass
                {
                    public int TestProperty
                    {
                        get
                        {
                            try
                            {
                                FileStream fileStream = new FileStream(""name"", FileMode.Create);
                            }
                            catch (IOException e)
                            {
                            }
                            [|catch|]
                            {
                            }
                            return 0;
                        }
                    }
                }
            }");
        }

        [TestMethod]
        public async Task Basic_Diagnostic_GeneralCatchInGetAccessorAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync(@"
            Imports System.IO

            Namespace TestNamespace
                Class TestClass
                    Public ReadOnly Property X() As Integer
                        Get
                            Try
                                Dim fileStream As New FileStream(""name"", FileMode.Create)
                            Catch e As IOException
                            [|Catch|]
                            End Try
                            Return 0
                        End Get
                    End Property
                End Class
            End Namespace
            ");
        }

        [TestMethod]
        public async Task CSharp_NoDiagnostic_GeneralCatchRethrowAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync(@"
            using System;
            using System.IO;

            namespace TestNamespace
            {
                class TestClass
                {
                    public static void TestMethod()
                    {
                        try 
                        {
                            FileStream fileStream = new FileStream(""name"", FileMode.Create);
                        }
                        catch (IOException e)
                        {
                        }
                        catch
                        {
                            throw;
                        }
                    }
                }
            }");
        }

        [TestMethod]
        public async Task Basic_NoDiagnostic_GeneralCatchRethrowAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync(@"
            Imports System.IO

            Namespace TestNamespace
                Class TestClass
                    Public Shared Sub TestMethod()
                        Try
                            Dim fileStream As New FileStream(""name"", FileMode.Create)
                        Catch e As IOException
                        Catch
                            Throw
                        End Try
                    End Sub
                End Class
            End Namespace
            ");
        }

        [TestMethod]
        public async Task CSharp_NoDiagnostic_GeneralCatchThrowNewAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync(@"
            using System;
            using System.IO;

            namespace TestNamespace
            {
                class TestClass
                {
                    public static void TestMethod()
                    {
                        try 
                        {
                            FileStream fileStream = new FileStream(""name"", FileMode.Create);
                        }
                        catch (IOException e)
                        {
                        }
                        catch
                        {
                            throw new NotImplementedException();
                        }
                    }
                }
            }");
        }

        [TestMethod]
        public async Task Basic_NoDiagnostic_GeneralCatchThrowNewAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync(@"
            Imports System.IO

            Namespace TestNamespace
                Class TestClass
                    Public Shared Sub TestMethod()
                        Try
                            Dim fileStream As New FileStream(""name"", FileMode.Create)
                        Catch e As IOException
                        Catch
                            Throw New System.NotImplementedException()
                        End Try
                    End Sub
                End Class
            End Namespace
            ");
        }

        [TestMethod]
        public async Task CSharp_Diagnostic_GeneralCatchWithRethrowFromSpecificCatchAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync(@"
            using System;
            using System.IO;

            namespace TestNamespace
            {
                class TestClass
                {
                    public static void TestMethod()
                    {
                        try 
                        {
                            FileStream fileStream = new FileStream(""name"", FileMode.Create);
                        }
                        catch (IOException e)
                        {
                            throw;
                        }
                        [|catch|]
                        {
                        }
                    }
                }
            }");
        }

        [TestMethod]
        public async Task Basic_Diagnostic_GeneralCatchWithRethrowFromSpecificCatchAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync(@"
            Imports System.IO

            Namespace TestNamespace
                Class TestClass
                    Public Shared Sub TestMethod()
                        Try
                            Dim fileStream As New FileStream(""name"", FileMode.Create)
                        Catch e As IOException
                            Throw
                        [|Catch|]
                        End Try
                    End Sub
                End Class
            End Namespace
            ");
        }

        [TestMethod]
        public async Task CSharp_Diagnostic_GenericExceptionAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync(@"
            using System;
            using System.IO;

            namespace TestNamespace
            {
                class TestClass
                {
                    public static void TestMethod()
                    {
                        try 
                        {
                            FileStream fileStream = new FileStream(""name"", FileMode.Create);
                        }
                        [|catch|] (Exception e)
                        {
                        }
                    }
                }
            }");
        }

        [TestMethod]
        public async Task Basic_Diagnostic_GenericExceptionAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync(@"
            Imports System
            Imports System.IO

            Namespace TestNamespace
                Class TestClass
                    Public Shared Sub TestMethod()
                        Try
                            Dim fileStream As New FileStream(""name"", FileMode.Create)
                        [|Catch|] e As Exception
                        End Try
                    End Sub
                End Class
            End Namespace
            ");
        }

        [TestMethod]
        public async Task CSharp_NoDiagnostic_GenericExceptionRethrownAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync(@"
            using System;
            using System.IO;

            namespace TestNamespace
            {
                class TestClass
                {
                    public static void TestMethod()
                    {
                        try 
                        {
                            FileStream fileStream = new FileStream(""name"", FileMode.Create);
                        }
                        catch (Exception e)
                        {
                            throw e;
                        }
                    }
                }
            }");
        }

        [TestMethod]
        public async Task Basic_NoDiagnostic_GenericExceptionRethrownAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync(@"
            Imports System
            Imports System.IO

            Namespace TestNamespace
                Class TestClass
                    Public Shared Sub TestMethod()
                        Try
                            Dim fileStream As New FileStream(""name"", FileMode.Create)
                        Catch e As Exception
                            Throw e
                        End Try
                    End Sub
                End Class
            End Namespace
            ");
        }

        [TestMethod]
        public async Task CSharp_NoDiagnostic_ThrowNewWrappedAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync(@"
            using System;
            using System.IO;

            namespace TestNamespace
            {
                class TestClass
                {
                    public static void TestMethod()
                    {
                        try 
                        {
                            FileStream fileStream = new FileStream(""name"", FileMode.Create);
                        }
                        catch (Exception e)
                        {
                            throw new AggregateException(e);
                        }
                    }
                }
            }");
        }

        [TestMethod]
        public async Task Basic_NoDiagnostic_ThrowNewWrappedAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync(@"
            Imports System
            Imports System.IO

            Namespace TestNamespace
                Class TestClass
                    Public Shared Sub TestMethod()
                        Try
                            Dim fileStream As New FileStream(""name"", FileMode.Create)
                        Catch e As Exception
                            Throw New AggregateException(e)
                        End Try
                    End Sub
                End Class
            End Namespace
            ");
        }

        [TestMethod]
        public async Task CSharp_Diagnostic_SystemExceptionAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync(@"
            using System;
            using System.IO;

            namespace TestNamespace
            {
                class TestClass
                {
                    public static void TestMethod()
                    {
                        try 
                        {
                            FileStream fileStream = new FileStream(""name"", FileMode.Create);
                        }
                        [|catch|] (SystemException e)
                        {
                        }
                    }
                }
            }");
        }

        [TestMethod]
        public async Task Basic_Diagnostic_SystemExceptionAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync(@"
            Imports System.IO

            Namespace TestNamespace
                Class TestClass
                    Public Shared Sub TestMethod()
                        Try
                            Dim fileStream As New FileStream(""name"", FileMode.Create)
                        [|Catch|] e As System.Exception
                        End Try
                    End Sub
                End Class
            End Namespace
            ");
        }

        [TestMethod]
        public async Task CSharp_Diagnostic_GeneralCatchWithFilterAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync(@"
            using System;
            using System.IO;
            namespace TestNamespace
            {
                class TestClass
                {
                    public static void TestMethod()
                    {
                        try 
                        {
                            FileStream fileStream = new FileStream(""name"", FileMode.Create);
                        }
                        [|catch|] when (true)
                        {
                        }
                    }
                }
            }");
        }

        [TestMethod]
        public async Task Basic_Diagnostic_GeneralCatchWithFilterAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync(@"
            Imports System.IO
            Namespace TestNamespace
                Class TestClass
                    Public Shared Sub TestMethod()
                        Try
                            Dim fileStream As New FileStream(""name"", FileMode.Create)
                        [|Catch|] When True
                        End Try
                    End Sub
                End Class
            End Namespace
            ");
        }

        [TestMethod]
        public async Task CSharp_Diagnostic_GenericExceptionWithoutVariableWithFilterAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync(@"
            using System;
            using System.IO;
            namespace TestNamespace
            {
                class TestClass
                {
                    public static void TestMethod()
                    {
                        try 
                        {
                            FileStream fileStream = new FileStream(""name"", FileMode.Create);
                        }
                        [|catch|] (Exception) when (true)
                        {
                        }
                    }
                }
            }");
        }

        [TestMethod]
        public async Task CSharp_NoDiagnostic_GenericExceptionWithVariableWithFilterAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync(@"
            using System;
            using System.IO;
            namespace TestNamespace
            {
                class TestClass
                {
                    public static void TestMethod()
                    {
                        try 
                        {
                            FileStream fileStream = new FileStream(""name"", FileMode.Create);
                        }
                        catch (Exception e) when (true)
                        {
                        }
                    }
                }
            }");
        }

        [TestMethod]
        public async Task Basic_NoDiagnostic_GenericExceptionWithVariableWithFilterAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync(@"
            Imports System
            Imports System.IO
            Namespace TestNamespace
                Class TestClass
                    Public Shared Sub TestMethod()
                        Try
                            Dim fileStream As New FileStream(""name"", FileMode.Create)
                        Catch e As Exception When True
                        End Try
                    End Sub
                End Class
            End Namespace
            ");
        }

        [TestMethod]
        public async Task CSharp_Diagnostic_GeneralCatchInLambdaExpressionAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync(@"
            using System;
            using System.IO;

            namespace TestNamespace
            {
                class TestClass
                {
                    public static void TestMethod()
                    {
                        Action action = () =>
                        {
                            try
                            {
                                FileStream fileStream = new FileStream(""name"", FileMode.Create);
                            }
                            [|catch|]
                            {
                            }
                        };
                    }
                }
            }");
        }

        [TestMethod]
        public async Task Basic_Diagnostic_GeneralCatchInLambdaExpressionAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync(@"
            Imports System
            Imports System.IO

            Namespace TestNamespace
                Class TestClass
                    Public Shared Sub TestMethod()
                        Dim action As Action = Function() 
                            Try
                                Dim fileStream As New FileStream(""name"", FileMode.Create)
                            [|Catch|]
                            End Try
                        End Function
                    End Sub
                End Class
            End Namespace
            ");

            await VerifyVB.VerifyAnalyzerAsync(@"
            Imports System
            Imports System.IO

            Namespace TestNamespace
                Class TestClass
                    Public Shared Function TestMethod() As Double
                        Dim action As Action = Function() 
                            Try
                                Dim fileStream As New FileStream(""name"", FileMode.Create)
                            [|Catch|]
                            End Try
                            Return 0
                        End Function
                    End Function
                End Class
            End Namespace
            ");
        }

        [TestMethod, WorkItem(2518, "https://github.com/dotnet/roslyn-analyzers/issues/2518")]
        public async Task CSharp_NoDiagnostic_SpecificExceptionWithoutVariableAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync(@"
            using System;

            public class Class1
            {
                void M()
                {
                    try
                    {
                    }
                    catch (OperationCanceledException)
                    {
                        // Comment
                    }
                }
            }");
        }

        [TestMethod]
        [WorkItem(2713, "https://github.com/dotnet/roslyn-analyzers/issues/2713")]
        // No configuration - validate no diagnostics in default configuration
        [DataRow("")]
        // Match by type name
        [DataRow("dotnet_code_quality.disallowed_symbol_names = NullReferenceException")]
        // Setting only for Rule ID
        [DataRow("dotnet_code_quality." + DoNotCatchGeneralExceptionTypesAnalyzer.RuleId + ".disallowed_symbol_names = NullReferenceException")]
        // Match by type documentation ID
        [DataRow(@"dotnet_code_quality.disallowed_symbol_names = T:System.NullReferenceException")]
        public async Task EditorConfigConfiguration_DisallowedExceptionTypesAsync(string editorConfigText)
        {
            await new VerifyCS.Test
            {
                TestState =
                {
                    Sources =
                    {
                        $@"
class Test
{{
    void M1(string param)
    {{
        try {{ }}
        {(editorConfigText.Length > 0 ? "[|catch|]" : "catch")} (System.NullReferenceException ex) {{ }}
    }}
}}"
                    },
                    AnalyzerConfigFiles = { ("/.editorconfig", $@"root = true

[*]
{editorConfigText}
") }
                },
            }.RunAsync(CancellationToken.None);

            await new VerifyVB.Test
            {
                TestState =
                {
                    Sources =
                    {
                        $@"
Class Test
    Private Sub M1(param As String)
        Try
        {(editorConfigText.Length > 0 ? "[|Catch|]" : "Catch")} ex As System.NullReferenceException
        End Try
    End Sub
End Class"
                    },
                    AnalyzerConfigFiles = { ("/.editorconfig", $@"root = true

[*]
{editorConfigText}
") }
                }
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod, WorkItem(3211, "https://github.com/dotnet/roslyn-analyzers/issues/3211")]
        // No configuration - validate no diagnostics in default configuration
        [DataRow("")]
        // Check with exact method signature
        [DataRow("dotnet_code_quality.CA1031.excluded_symbol_names = M:SomeNamespace.Test.M1(System.String)")]
        [DataRow("dotnet_code_quality.excluded_symbol_names = M:SomeNamespace.Test.M1(System.String)")]
        // Check with wildcard method signature
        [DataRow("dotnet_code_quality.CA1031.excluded_symbol_names = M:SomeNamespace.Test.M*")]
        [DataRow("dotnet_code_quality.excluded_symbol_names = M:SomeNamespace.Test.M*")]
        // Check with exact type signature
        [DataRow("dotnet_code_quality.CA1031.excluded_symbol_names = T:SomeNamespace.Test")]
        [DataRow("dotnet_code_quality.excluded_symbol_names = T:SomeNamespace.Test")]
        // Check with wildcard type signature
        [DataRow("dotnet_code_quality.CA1031.excluded_symbol_names = T:SomeNamespace.Tes*")]
        [DataRow("dotnet_code_quality.excluded_symbol_names = T:SomeNamespace.Tes*")]
        // Check with exact namespace signature
        [DataRow("dotnet_code_quality.CA1031.excluded_symbol_names = N:SomeNamespace")]
        [DataRow("dotnet_code_quality.excluded_symbol_names = N:SomeNamespace")]
        // Check with wildcard namespace signature
        [DataRow("dotnet_code_quality.CA1031.excluded_symbol_names = N:Some*")]
        [DataRow("dotnet_code_quality.excluded_symbol_names = N:Some*")]
        // Check with match all signature
        [DataRow("dotnet_code_quality.CA1031.excluded_symbol_names = M1")]
        [DataRow("dotnet_code_quality.excluded_symbol_names = Test")]
        // Check with wildcard signature
        [DataRow("dotnet_code_quality.CA1031.excluded_symbol_names = M1*")]
        [DataRow("dotnet_code_quality.excluded_symbol_names = Tes*")]
        public async Task CA1031_EditorConfig_ExcludedSymbolNamesAsync(string editorConfigText)
        {
            await new VerifyCS.Test
            {
                TestState =
                {
                    Sources =
                    {
                        @"
namespace SomeNamespace
{
    class Test
    {
        void M1(string param)
        {
            try { }"
            + (editorConfigText.Length == 0 ? "[|catch|]" : "catch") + @" (System.Exception ex) { }
        }
    }
}"
                    },
                    AnalyzerConfigFiles = { ("/.editorconfig", $@"root = true

[*]
{editorConfigText}
") }
                },
            }.RunAsync(CancellationToken.None);

            await new VerifyVB.Test
            {
                TestState =
                {
                    Sources =
                    {
                        $@"
Namespace SomeNamespace
    Class Test
        Private Sub M1(param As String)
            Try
            {(editorConfigText.Length == 0 ? "[|Catch|]" : "Catch")} ex As System.Exception
            End Try
        End Sub
    End Class
End Namespace"
                    },
                    AnalyzerConfigFiles = { ("/.editorconfig", $@"root = true

[*]
{editorConfigText}
") }
                }
            }.RunAsync(CancellationToken.None);
        }
    }
}