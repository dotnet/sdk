// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Testing;
using VerifyCS = Test.Utilities.CSharpCodeFixVerifier<
    Microsoft.NetCore.Analyzers.Tasks.DoNotSetApartmentStateOfRunningThread,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;
using VerifyVB = Test.Utilities.VisualBasicCodeFixVerifier<
    Microsoft.NetCore.Analyzers.Tasks.DoNotSetApartmentStateOfRunningThread,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;

namespace Microsoft.NetCore.Analyzers.Tasks.UnitTests
{
    [TestClass]
    public class DoNotSetApartmentStateOfRunningThreadTests
    {
        public TestContext TestContext { get; set; }

        [TestMethod]
        [DataRow("STAThread")]
        [DataRow("STAThreadAttribute")]
        [DataRow("System.STAThread")]
        public async Task STAThreadOnAsyncMain_ReportsDiagnostic_CS(string attribute)
        {
            await VerifyCSConsoleAppAsync($$"""
                using System;
                using System.Threading.Tasks;

                class Program
                {
                    [{|CA2029:{{attribute}}|}]
                    static async Task Main()
                    {
                        await Task.Yield();
                    }
                }
                """);
        }

        [TestMethod]
        public async Task STAThreadOnAsyncMethod_ReportsDiagnostic_CS()
        {
            await VerifyCSAsync("""
                using System;
                using System.Threading.Tasks;

                class C
                {
                    [{|CA2029:STAThread|}]
                    async Task M()
                    {
                        await Task.Yield();
                    }

                    [{|CA2029:STAThread|}]
                    async void N()
                    {
                        await Task.Yield();
                    }
                }
                """);
        }

        [TestMethod]
        public async Task STAThreadOnMethodThatIsNotTheEntryPoint_ReportsDiagnostic_CS()
        {
            await VerifyCSConsoleAppAsync("""
                using System;

                class Program
                {
                    [STAThread]
                    static void Main()
                    {
                    }

                    [{|CA2029:STAThread|}]
                    static void Run()
                    {
                    }
                }
                """);
        }

        [TestMethod]
        public async Task STAThreadOnBenchmark_NoDiagnostic_CS()
        {
            await VerifyCSConsoleAppAsync("""
                using System;
                using System.Threading.Tasks;
                using BenchmarkDotNet.Attributes;

                namespace BenchmarkDotNet.Attributes
                {
                    class BenchmarkAttribute : Attribute { }
                }

                class Program
                {
                    static void Main()
                    {
                    }

                    [Benchmark, STAThread]
                    public void Run()
                    {
                    }

                    [STAThread]
                    [Benchmark]
                    public async Task RunAsync() => await Task.Yield();

                    [{|CA2029:STAThread|}]
                    public void Other()
                    {
                    }
                }
                """);
        }

        [TestMethod]
        [DataRow("Task", "Task.CompletedTask")]
        [DataRow("Task<int>", "Task.FromResult(0)")]
        public async Task STAThreadOnTaskReturningMain_ReportsDiagnostic_CS(string returnType, string value)
        {
            await VerifyCSConsoleAppAsync($$"""
                using System;
                using System.Threading.Tasks;

                class Program
                {
                    [{|CA2029:STAThread|}]
                    static {{returnType}} Main() => {{value}};
                }
                """);
        }

        [TestMethod]
        [DataRow("[STAThread] static int Main() => 0;")]
        [DataRow("[STAThread] static partial void Main(); static partial void Main() { }")]
        [DataRow("static partial void Main(); [STAThread] static partial void Main() { }")]
        public async Task STAThreadOnSynchronousMain_NoDiagnostic_CS(string main)
        {
            await VerifyCSConsoleAppAsync($$"""
                using System;

                partial class Program
                {
                    {{main}}
                }
                """);
        }

        [TestMethod]
        [DataRow("[{|CA2029:STAThread|}] partial void M(); async partial void M() => await Task.Yield();")]
        [DataRow("partial void M(); [{|CA2029:STAThread|}] async partial void M() => await Task.Yield();")]
        public async Task STAThreadOnPartialAsyncMethod_ReportsOnce_CS(string method)
        {
            await VerifyCSAsync($$"""
                using System;
                using System.Threading.Tasks;

                partial class C
                {
                    {{method}}
                }
                """);
        }

        [TestMethod]
        public async Task STAThreadOnLocalFunctionAndLambda_ReportsDiagnostic_CS()
        {
            await VerifyCSConsoleAppAsync("""
                using System;
                using System.Threading.Tasks;

                class Program
                {
                    [STAThread]
                    static void Main()
                    {
                        [{|CA2029:STAThread|}]
                        async Task LocalAsync() => await Task.Yield();

                        [{|CA2029:STAThread|}]
                        void Local() { }

                        Func<Task> lambda = [{|CA2029:STAThread|}] async () => await Task.Yield();
                    }
                }
                """, LanguageVersion.CSharp10);
        }

        [TestMethod]
        public async Task STAThread_MessageNamesTheMethod_CS()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                using System.Threading.Tasks;

                class C
                {
                    [{|#0:STAThread|}]
                    async Task M() => await Task.Yield();
                }
                """, TestContext.CancellationToken,
                VerifyCS.Diagnostic(DoNotSetApartmentStateOfRunningThread.AttributeRule).WithLocation(0).WithArguments("M"));
        }

        [TestMethod]
        public async Task STAThreadOnSynchronousMethodInLibrary_NoDiagnostic_CS()
        {
            await VerifyCSAsync("""
                using System;

                class C
                {
                    [STAThread]
                    static void Main()
                    {
                    }

                    [STAThread]
                    void Run()
                    {
                    }
                }
                """);
        }

        [TestMethod]
        public async Task SetApartmentStateOnCurrentThreadInAsyncMethod_ReportsDiagnostic_CS()
        {
            await VerifyCSAsync("""
                using System.Threading;
                using System.Threading.Tasks;

                class C
                {
                    async Task M()
                    {
                        {|CA2029:Thread.CurrentThread.SetApartmentState(ApartmentState.STA)|};
                        {|CA2029:Thread.CurrentThread.SetApartmentState(ApartmentState.MTA)|};
                        _ = {|CA2029:Thread.CurrentThread.TrySetApartmentState(ApartmentState.STA)|};
                        await Task.Yield();
                    }
                }
                """);
        }

        [TestMethod]
        public async Task SetApartmentStateOnCurrentThreadInAsyncLambdaAndLocalFunction_ReportsDiagnostic_CS()
        {
            await VerifyCSAsync("""
                using System;
                using System.Threading;
                using System.Threading.Tasks;

                class C
                {
                    void M()
                    {
                        Func<Task> lambda = async () =>
                        {
                            {|CA2029:Thread.CurrentThread.SetApartmentState(ApartmentState.MTA)|};
                            await Task.Yield();
                        };

                        async Task LocalFunction()
                        {
                            {|CA2029:Thread.CurrentThread.SetApartmentState(ApartmentState.MTA)|};
                            await Task.Yield();
                        }
                    }
                }
                """);
        }

        [TestMethod]
        public async Task SetApartmentStateToSTAOnCurrentThread_ReportsDiagnostic_CS()
        {
            await VerifyCSAsync("""
                using System;
                using System.Threading;

                class C
                {
                    void M()
                    {
                        {|CA2029:Thread.CurrentThread.SetApartmentState(ApartmentState.STA)|};
                        {|CA2029:Thread.CurrentThread.SetApartmentState(state: ApartmentState.STA)|};
                        _ = {|CA2029:Thread.CurrentThread.TrySetApartmentState(ApartmentState.STA)|};
                        Action action = () => {|CA2029:Thread.CurrentThread.SetApartmentState(ApartmentState.STA)|};
                    }
                }
                """);
        }

        [TestMethod]
        public async Task SetApartmentStateOnCurrentThreadToOtherValue_NoDiagnostic_CS()
        {
            await VerifyCSAsync("""
                using System.Threading;

                class C
                {
                    void M(ApartmentState state)
                    {
                        Thread.CurrentThread.SetApartmentState(ApartmentState.MTA);
                        Thread.CurrentThread.SetApartmentState(state);
                        _ = Thread.CurrentThread.TrySetApartmentState(ApartmentState.Unknown);
                    }
                }
                """);
        }

        [TestMethod]
        public async Task SetApartmentStateToSTAAfterUnknown_NoDiagnostic_CS()
        {
            await VerifyCSAsync("""
                using System;
                using System.Threading;

                class C
                {
                    void M()
                    {
                        Thread.CurrentThread.SetApartmentState(ApartmentState.Unknown);
                        Thread.CurrentThread.SetApartmentState(ApartmentState.STA);
                    }

                    bool N() => Thread.CurrentThread.TrySetApartmentState(ApartmentState.Unknown) && Thread.CurrentThread.TrySetApartmentState(ApartmentState.STA);

                    Action O() => () =>
                    {
                        Thread.CurrentThread.SetApartmentState(ApartmentState.Unknown);
                        Thread.CurrentThread.SetApartmentState(ApartmentState.STA);
                    };
                }
                """);
        }

        [TestMethod]
        public async Task SetApartmentStateToUnknownElsewhere_ReportsDiagnostic_CS()
        {
            await VerifyCSAsync("""
                using System;
                using System.Threading;
                using System.Threading.Tasks;

                class C
                {
                    void OnAnotherThread(Thread thread)
                    {
                        thread.SetApartmentState(ApartmentState.Unknown);
                        {|CA2029:Thread.CurrentThread.SetApartmentState(ApartmentState.STA)|};
                    }

                    void InALambda()
                    {
                        Action reset = () => Thread.CurrentThread.SetApartmentState(ApartmentState.Unknown);
                        {|CA2029:Thread.CurrentThread.SetApartmentState(ApartmentState.STA)|};
                    }

                    async Task InAnAsyncMethod()
                    {
                        {|CA2029:Thread.CurrentThread.SetApartmentState(ApartmentState.Unknown)|};
                        {|CA2029:Thread.CurrentThread.SetApartmentState(ApartmentState.STA)|};
                        await Task.Yield();
                    }
                }
                """);
        }

        [TestMethod]
        public async Task SetApartmentStateOnNewThread_NoDiagnostic_CS()
        {
            await VerifyCSAsync("""
                using System.Threading;
                using System.Threading.Tasks;

                class C
                {
                    void M()
                    {
                        var thread = new Thread(() => { });
                        thread.SetApartmentState(ApartmentState.STA);
                        thread.Start();
                    }

                    async Task N()
                    {
                        var thread = new Thread(() => { });
                        thread.SetApartmentState(ApartmentState.STA);
                        _ = thread.TrySetApartmentState(ApartmentState.STA);
                        thread.Start();
                        await Task.Yield();
                    }
                }
                """);
        }

        [TestMethod]
        public async Task SetApartmentStateInTopLevelStatementsWithAwait_ReportsDiagnostic_CS()
        {
            await VerifyCSConsoleAppAsync("""
                using System.Threading;
                using System.Threading.Tasks;

                {|CA2029:Thread.CurrentThread.SetApartmentState(ApartmentState.MTA)|};
                await Task.Yield();
                """, LanguageVersion.CSharp9);
        }

        [TestMethod]
        public async Task SetApartmentStateInTopLevelStatementsWithoutAwait_ReportsOnlySTA_CS()
        {
            await VerifyCSConsoleAppAsync("""
                using System.Threading;

                {|CA2029:Thread.CurrentThread.SetApartmentState(ApartmentState.STA)|};
                Thread.CurrentThread.SetApartmentState(ApartmentState.MTA);
                """, LanguageVersion.CSharp9);
        }

        [TestMethod]
        public async Task SetApartmentStateToSTAAfterUnknownInTopLevelStatements_NoDiagnostic_CS()
        {
            await VerifyCSConsoleAppAsync("""
                using System.Threading;

                Thread.CurrentThread.SetApartmentState(ApartmentState.Unknown);
                Thread.CurrentThread.SetApartmentState(ApartmentState.STA);
                """, LanguageVersion.CSharp9);
        }

        [TestMethod]
        public async Task STAThread_VB()
        {
            await VerifyVBAsync("""
                Imports System
                Imports System.Threading.Tasks

                Class C
                    <{|CA2029:STAThread|}>
                    Async Function M() As Task
                        Await Task.Yield()
                    End Function

                    <STAThread>
                    Shared Sub Main()
                    End Sub

                    <STAThread>
                    Sub Run()
                    End Sub
                End Class
                """);
        }

        [TestMethod]
        public async Task SetApartmentStateOnCurrentThread_VB()
        {
            await VerifyVBAsync("""
                Imports System.Threading
                Imports System.Threading.Tasks

                Class C
                    Async Function M() As Task
                        {|CA2029:Thread.CurrentThread.SetApartmentState(ApartmentState.MTA)|}
                        Await Task.Yield()
                    End Function

                    Sub N()
                        {|CA2029:Thread.CurrentThread.SetApartmentState(ApartmentState.STA)|}
                        Thread.CurrentThread.SetApartmentState(ApartmentState.MTA)
                    End Sub
                End Class
                """);
        }

        [TestMethod]
        public async Task STAThreadInConsoleApp_VB()
        {
            await VerifyVBAsync("""
                Imports System
                Imports System.Threading.Tasks

                Class Program
                    <STAThread>
                    Shared Function Main() As Integer
                        Return 0
                    End Function

                    <{|CA2029:STAThread|}>
                    Shared Function Run() As Task
                        Return Task.CompletedTask
                    End Function

                    <{|CA2029:STAThread|}>
                    Partial Private Shared Sub Changed()
                    End Sub

                    Private Shared Async Sub Changed()
                        Await Task.Yield()
                    End Sub
                End Class
                """, OutputKind.ConsoleApplication);
        }

        [TestMethod]
        public async Task STAThreadOnBenchmark_NoDiagnostic_VB()
        {
            await VerifyVBAsync("""
                Imports System
                Imports BenchmarkDotNet.Attributes

                Namespace BenchmarkDotNet.Attributes
                    Class BenchmarkAttribute
                        Inherits Attribute
                    End Class
                End Namespace

                Class Program
                    Shared Sub Main()
                    End Sub

                    <Benchmark, STAThread>
                    Public Sub Run()
                    End Sub

                    <{|CA2029:STAThread|}>
                    Public Sub Other()
                    End Sub
                End Class
                """, OutputKind.ConsoleApplication);
        }

        [TestMethod]
        public async Task SetApartmentStateToSTAAfterUnknown_VB()
        {
            await VerifyVBAsync("""
                Imports System
                Imports System.Threading

                Class C
                    Sub M()
                        Thread.CurrentThread.SetApartmentState(ApartmentState.Unknown)
                        Thread.CurrentThread.SetApartmentState(ApartmentState.STA)
                    End Sub

                    Sub N()
                        Dim reset As Action = Sub() Thread.CurrentThread.SetApartmentState(ApartmentState.Unknown)
                        {|CA2029:Thread.CurrentThread.SetApartmentState(ApartmentState.STA)|}
                    End Sub
                End Class
                """);
        }

        private Task VerifyCSConsoleAppAsync(string source, LanguageVersion languageVersion = LanguageVersion.CSharp7_3)
            => VerifyCSAsync(source, OutputKind.ConsoleApplication, languageVersion);

        private Task VerifyCSAsync(string source, OutputKind outputKind = OutputKind.DynamicallyLinkedLibrary, LanguageVersion languageVersion = LanguageVersion.CSharp7_3)
            => new VerifyCS.Test
            {
                TestState =
                {
                    OutputKind = outputKind,
                    Sources = { source },
                },
                LanguageVersion = languageVersion,
                MarkupOptions = MarkupOptions.UseFirstDescriptor,
            }.RunAsync(TestContext.CancellationToken);

        private Task VerifyVBAsync(string source, OutputKind outputKind = OutputKind.DynamicallyLinkedLibrary)
            => new VerifyVB.Test
            {
                TestState =
                {
                    OutputKind = outputKind,
                    Sources = { source },
                },
                MarkupOptions = MarkupOptions.UseFirstDescriptor,
            }.RunAsync(TestContext.CancellationToken);
    }
}
