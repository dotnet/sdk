// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Immutable;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Testing;
using VerifyCS = Test.Utilities.CSharpCodeFixVerifier<
    Microsoft.CodeQuality.Analyzers.ApiDesignGuidelines.DoNotDirectlyAwaitATaskAnalyzer,
    Microsoft.CodeQuality.CSharp.Analyzers.ApiDesignGuidelines.CSharpDoNotDirectlyAwaitATaskFixer>;
using VerifyVB = Test.Utilities.VisualBasicCodeFixVerifier<
    Microsoft.CodeQuality.Analyzers.ApiDesignGuidelines.DoNotDirectlyAwaitATaskAnalyzer,
    Microsoft.CodeQuality.Analyzers.ApiDesignGuidelines.DoNotDirectlyAwaitATaskFixer>;

namespace Microsoft.CodeQuality.Analyzers.ApiDesignGuidelines.UnitTests
{
    [TestClass]
    public class DoNotDirectlyAwaitATaskTests
    {
        [TestMethod]
        [WorkItem(1962, "https://github.com/dotnet/roslyn-analyzers/issues/1962")]
        [DataRow("Task")]
        [DataRow("Task<int>")]
        [DataRow("ValueTask")]
        [DataRow("ValueTask<int>")]
        public async Task CSharpSimpleAwaitTaskAsync(string typeName)
        {
            var code = $@"
using System.Threading.Tasks;

public class C
{{
    public async Task M()
    {{
        {typeName} t = default;
        await [|t|];
    }}
}}
";
            string fixedCode(bool configureAwait) => $@"
using System.Threading.Tasks;

public class C
{{
    public async Task M()
    {{
        {typeName} t = default;
        await t.ConfigureAwait({(configureAwait ? "true" : "false")});
    }}
}}
";

            await new VerifyCS.Test
            {
                TestState = { Sources = { code } },
                FixedState = { Sources = { fixedCode(configureAwait: false) } },
                CodeActionIndex = 0,
                CodeActionEquivalenceKey = nameof(MicrosoftCodeQualityAnalyzersResources.AppendConfigureAwaitFalse),
            }.RunAsync(CancellationToken.None);

            await new VerifyCS.Test
            {
                TestState = { Sources = { code } },
                FixedState = { Sources = { fixedCode(configureAwait: true) } },
                CodeActionIndex = 1,
                CodeActionEquivalenceKey = nameof(MicrosoftCodeQualityAnalyzersResources.AppendConfigureAwaitTrue),
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod]
        public async Task CSharpSimpleAwaitTaskWithTriviaAsync()
        {
            var code = @"
using System.Threading.Tasks;

public class C
{
    public async Task M()
    {
        Task t = null;
        await /*leading */ [|t|] /*trailing*/; //Shouldn't matter
    }
}
";
            var fixedCode = @"
using System.Threading.Tasks;

public class C
{
    public async Task M()
    {
        Task t = null;
        await /*leading */ t.ConfigureAwait(false) /*trailing*/; //Shouldn't matter
    }
}
";
            await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
        }

        [TestMethod, WorkItem(57450, "https://github.com/dotnet/sdk/issues/57450")]
        public Task CSharpAsyncDisposable_UsingExpressionAsync()
        {
            static string Source(string resource, string nestedAwait) => $$"""
                using System;
                using System.Runtime.CompilerServices;
                using System.Threading.Tasks;

                public struct PatternDisposable
                {
                    public ConfiguredValueTaskAwaitable DisposeAsync() => default;
                }

                public class C
                {
                    public async Task M<T>(IAsyncDisposable resource, Task<T> pending, T synchronous)
                        where T : IAsyncDisposable, IDisposable
                    {
                        await using ({{resource}} /* keep */) { }
                        await using ({{nestedAwait}}) { }
                        await using (resource.ConfigureAwait(false)) { }
                        await using ((IAsyncDisposable)null) { }
                        await using (new PatternDisposable()) { }
                        using (synchronous) { }
                    }
                }
                """;

            return new VerifyCS.Test
            {
                TestCode = Source("[|resource|]", "[|await [|pending|]|]"),
                FixedCode = Source("resource.ConfigureAwait(false)", "(await pending.ConfigureAwait(false)).ConfigureAwait(false)"),
                LanguageVersion = LanguageVersion.CSharp8,
                ReferenceAssemblies = ReferenceAssemblies.Net.Net80,
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod, WorkItem(57450, "https://github.com/dotnet/sdk/issues/57450")]
        [DataRow("", "System.Threading.Tasks.TaskAsyncEnumerableExtensions", "System.Threading.Tasks.TaskAsyncEnumerableExtensions.ConfigureAwait(choice ? resource : other, false)")]
        [DataRow("using System.Threading.Tasks;", "TaskAsyncEnumerableExtensions", "(choice ? resource : other).ConfigureAwait(false)")]
        public Task CSharpAsyncDisposable_UsingExpressionWithUnavailableOrShadowedExtensionAsync(string tasksImport, string extensionClass, string fixedConditional)
        {
            string Source(string resource, string conditional) => $$"""
                using System;
                {{tasksImport}}

                public class Resource : IAsyncDisposable
                {
                    public System.Threading.Tasks.ValueTask DisposeAsync() => default;
                    public int ConfigureAwait(bool _) => 0;
                }

                public class C
                {
                    public async System.Threading.Tasks.Task M(Resource resource, IAsyncDisposable other, bool choice)
                    {
                        await using ({{resource}}) { }
                        await using ({{conditional}}) { }
                    }
                }
                """;

            return new VerifyCS.Test
            {
                TestCode = Source("[|resource|]", "[|choice ? resource : other|]"),
                FixedCode = Source($"{extensionClass}.ConfigureAwait(resource, false)", fixedConditional),
                LanguageVersion = LanguageVersion.CSharp8,
                ReferenceAssemblies = ReferenceAssemblies.Net.Net80,
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod, WorkItem(57450, "https://github.com/dotnet/sdk/issues/57450")]
        public Task CSharpAsyncDisposable_UsingExpressionThatCanBeNull_NoFixAsync()
        {
            static string Source(string resource, string coalesced, string checkedNullable) => $$"""
                using System;
                using System.Threading.Tasks;

                public struct S : IAsyncDisposable
                {
                    public ValueTask DisposeAsync() => default;
                }

                public class C
                {
                    public IAsyncDisposable Resource { get; }

                    public async Task M(IAsyncDisposable resource, object service, C other, S? maybe, bool owns)
                    {
                        await using ({{resource}}) { }
                        await using ([|service as IAsyncDisposable|]) { }
                        await using ([|other?.Resource|]) { }
                        await using ([|maybe|]) { }
                        await using ([|owns ? resource : null|]) { }
                        await using ({{coalesced}}) { }
                    }

                #nullable enable
                    public async Task WithNullableAnnotations(IAsyncDisposable? nullable)
                    {
                        await using ([|nullable|]) { }
                        if (nullable is not null)
                        {
                            await using ({{checkedNullable}}) { }
                        }
                    }
                }
                """;

            return new VerifyCS.Test
            {
                TestCode = Source("[|resource|]", "[|(service as IAsyncDisposable) ?? resource|]", "[|nullable|]"),
                FixedState =
                {
                    MarkupHandling = MarkupMode.Allow,
                    Sources = { Source("resource.ConfigureAwait(false)", "((service as IAsyncDisposable) ?? resource).ConfigureAwait(false)", "nullable.ConfigureAwait(false)") },
                },
                NumberOfFixAllIterations = -2,
                LanguageVersion = LanguageVersion.CSharp9,
                ReferenceAssemblies = ReferenceAssemblies.Net.Net80,
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod]
        [WorkItem(4888, "https://github.com/dotnet/roslyn-analyzers/issues/4888")]
        public async Task CSharpAsyncDisposableAsync()
        {
            var code = @"
using System;
using System.Threading.Tasks;

public class C
{
    private static IAsyncDisposable Create() => throw null;
    private static Task<IAsyncDisposable> CreateAsync() => throw null;

    public async Task M1()
    {
        await using var resource = [|Create()|];
    }

    public async Task M2()
    {
        await using var resource = [|await [|CreateAsync()|]|];
    }

    public async Task M3()
    {
        await using (var resource = [|Create()|])
        {
        }
    }

    public async Task M4()
    {
        await using (var resource = [|await [|CreateAsync()|]|])
        {
        }
    }
}
";
            var fixedCode = @"
using System;
using System.Threading.Tasks;

public class C
{
    private static IAsyncDisposable Create() => throw null;
    private static Task<IAsyncDisposable> CreateAsync() => throw null;

    public async Task M1()
    {
        var resource = Create();
        await using var resourceConfigured = resource.ConfigureAwait(false);
    }

    public async Task M2()
    {
        var resource = await CreateAsync().ConfigureAwait(false);
        await using var resourceConfigured = resource.ConfigureAwait(false);
    }

    public async Task M3()
    {
        {
            var resource = Create();
            await using (resource.ConfigureAwait(false))
            {
            }
        }
    }

    public async Task M4()
    {
        {
            var resource = await CreateAsync().ConfigureAwait(false);
            await using (resource.ConfigureAwait(false))
            {
            }
        }
    }
}
";

            await new VerifyCS.Test
            {
                ReferenceAssemblies = ReferenceAssemblies.Default.AddPackages(
                    ImmutableArray.Create(new PackageIdentity("Microsoft.Bcl.AsyncInterfaces", "5.0.0"))),
                LanguageVersion = LanguageVersion.CSharp8,
                TestCode = code,
                FixedCode = fixedCode,
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod]
        [WorkItem(6880, "https://github.com/dotnet/roslyn-analyzers/issues/6880")]
        public async Task CSharpAsyncDisposalFixPreservesResourceTypeAsync()
        {
            const string Source = """
                using System;
                using System.IO;
                using System.Threading.Tasks;

                public class C
                {
                    public async Task Block()
                    {
                        await using (var stream = [|File.OpenRead("example")|])
                        {
                            stream.ReadByte();
                        }
                    }

                    public async Task Declaration()
                    {
                        await using FileStream stream = [|File.OpenRead("example")|];
                        stream.ReadByte();
                        int streamConfigured = 0;
                        Console.WriteLine(streamConfigured);
                    }
                }
                """;
            const string Fixed = """
                using System;
                using System.IO;
                using System.Threading.Tasks;

                public class C
                {
                    public async Task Block()
                    {
                        {
                            var stream = File.OpenRead("example");
                            await using (stream.ConfigureAwait(false))
                            {
                                stream.ReadByte();
                            }
                        }
                    }

                    public async Task Declaration()
                    {
                        FileStream stream = File.OpenRead("example");
                        await using var streamConfigured_ = stream.ConfigureAwait(false);
                        stream.ReadByte();
                        int streamConfigured = 0;
                        Console.WriteLine(streamConfigured);
                    }
                }
                """;

            await new VerifyCS.Test
            {
                LanguageVersion = LanguageVersion.CSharp8,
                ReferenceAssemblies = ReferenceAssemblies.Net.Net90,
                TestCode = Source,
                FixedCode = Fixed,
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod]
        public async Task CSharpAsyncDisposalFixAcceptsReadOnlyStructAsync()
        {
            const string Source = """
                using System;
                using System.Threading.Tasks;

                public readonly struct Scope : IAsyncDisposable
                {
                    public ValueTask DisposeAsync() => default;
                    public void Use() { }
                }

                public class C
                {
                    private static Scope Create() => default;

                    public async Task Declaration()
                    {
                        await using var scope = [|Create()|];
                        scope.Use();
                    }
                }
                """;
            const string Fixed = """
                using System;
                using System.Threading.Tasks;

                public readonly struct Scope : IAsyncDisposable
                {
                    public ValueTask DisposeAsync() => default;
                    public void Use() { }
                }

                public class C
                {
                    private static Scope Create() => default;

                    public async Task Declaration()
                    {
                        var scope = Create();
                        await using var scopeConfigured = scope.ConfigureAwait(false);
                        scope.Use();
                    }
                }
                """;

            await new VerifyCS.Test
            {
                LanguageVersion = LanguageVersion.CSharp8,
                ReferenceAssemblies = ReferenceAssemblies.Net.Net90,
                TestCode = Source,
                FixedCode = Fixed,
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod]
        public async Task CSharpAsyncDisposalFixRejectsMutableStructAsync()
        {
            const string Source = """
                using System;
                using System.Threading.Tasks;

                public struct Scope : IAsyncDisposable
                {
                    public ValueTask DisposeAsync() => default;
                }

                public class C
                {
                    private static Scope Create() => default;

                    public async Task Declaration()
                    {
                        await using var scope = [|Create()|];
                    }
                }
                """;

            await new VerifyCS.Test
            {
                LanguageVersion = LanguageVersion.CSharp8,
                ReferenceAssemblies = ReferenceAssemblies.Net.Net90,
                TestCode = Source,
                FixedState = { Sources = { Source }, MarkupHandling = MarkupMode.Allow },
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod]
        public async Task CSharpAsyncDisposalDoesNotReplaceDifferentDisposePatternAsync()
        {
            const string Source = """
                using System;
                using System.Threading.Tasks;

                public class C : IAsyncDisposable
                {
                    public Task DisposeAsync() => Task.CompletedTask;
                    ValueTask IAsyncDisposable.DisposeAsync() => default;

                    public static async Task M()
                    {
                        await using var disposable = [|new C()|];
                        await using ([|new C()|]) { }
                    }
                }
                """;
            await new VerifyCS.Test
            {
                LanguageVersion = LanguageVersion.CSharp8,
                ReferenceAssemblies = ReferenceAssemblies.Net.Net90,
                TestCode = Source,
                FixedState = { Sources = { Source }, MarkupHandling = MarkupMode.Allow },
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod]
        [WorkItem(1962, "https://github.com/dotnet/roslyn-analyzers/issues/1962")]
        [DataRow("Task")]
        [DataRow("Task(Of Integer)")]
        [DataRow("ValueTask")]
        [DataRow("ValueTask(Of Integer)")]
        public async Task BasicSimpleAwaitTaskAsync(string typeName)
        {
            var code = $@"
Imports System.Threading.Tasks

Public Class C
    Public Async Function M() As Task
        Dim t As {typeName}
        Await [|t|]
    End Function
End Class
";
            string fixedCode(bool configureAwait) => $@"
Imports System.Threading.Tasks

Public Class C
    Public Async Function M() As Task
        Dim t As {typeName}
        Await t.ConfigureAwait({(configureAwait ? "True" : "False")})
    End Function
End Class
";

            await new VerifyVB.Test
            {
                TestState = { Sources = { code } },
                FixedState = { Sources = { fixedCode(configureAwait: false) } },
                CodeActionIndex = 0,
                CodeActionEquivalenceKey = nameof(MicrosoftCodeQualityAnalyzersResources.AppendConfigureAwaitFalse),
            }.RunAsync(CancellationToken.None);

            await new VerifyVB.Test
            {
                TestState = { Sources = { code } },
                FixedState = { Sources = { fixedCode(configureAwait: true) } },
                CodeActionIndex = 1,
                CodeActionEquivalenceKey = nameof(MicrosoftCodeQualityAnalyzersResources.AppendConfigureAwaitTrue),
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod]
        public async Task BasicSimpleAwaitTaskWithTriviaAsync()
        {
            var code = @"
Imports System.Threading.Tasks

Public Class C
    Public Async Function M() As Task
        Dim t As Task
        Await      [|t|] ' trailing
    End Function
End Class
";

            var fixedCode = @"
Imports System.Threading.Tasks

Public Class C
    Public Async Function M() As Task
        Dim t As Task
        Await      t.ConfigureAwait(False) ' trailing
    End Function
End Class
";
            await VerifyVB.VerifyCodeFixAsync(code, fixedCode);
        }

        [TestMethod]
        public async Task CSharpNoDiagnosticAsync()
        {
            var code = @"
using System;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;

public class C
{
    public async Task M()
    {
        Task t = null;
        await t.ConfigureAwait(false);

        Task<int> tg = null;
        await tg.ConfigureAwait(false);

        ValueTask vt = default;
        await vt.ConfigureAwait(false);

        ValueTask<int> vtg = default;
        await vtg.ConfigureAwait(false);

        SomeAwaitable s = null;
        await s;

        await{|CS1525:;|} // No Argument
    }
}

public class SomeAwaitable
{
    public SomeAwaiter GetAwaiter()
    {
        throw new NotImplementedException();
    }
}

public class SomeAwaiter : INotifyCompletion
{
    public bool IsCompleted => true;

    public void OnCompleted(Action continuation)
    {
    }

    public void GetResult()
    {
    }
}
";
            await VerifyCS.VerifyCodeFixAsync(code, code);
        }

        [TestMethod]
        public async Task BasicNoDiagnosticAsync()
        {
            var code = @"
Imports System
Imports System.Runtime.CompilerServices
Imports System.Threading.Tasks

Public Class C
    Public Async Function M() As Task
        Dim t As Task = Nothing
        Await t.ConfigureAwait(False)

        Dim tg As Task(Of Integer) = Nothing
        Await tg.ConfigureAwait(False)

        Dim vt As ValueTask
        Await vt.ConfigureAwait(False)

        Dim vtg As ValueTask(Of Integer) = Nothing
        Await vtg.ConfigureAwait(False)

        Dim s As SomeAwaitable = Nothing
        Await s

        Await {|BC30201:|}'No Argument
    End Function
End Class

Public Class SomeAwaitable
    Public Function GetAwaiter As SomeAwaiter
        Throw New NotImplementedException()
    End Function
End Class

Public Class SomeAwaiter
    Implements INotifyCompletion
    Public ReadOnly Property IsCompleted() As Boolean
	    Get
		    Throw New NotImplementedException()
	    End Get
    End Property

    Public Sub OnCompleted(continuation As Action) Implements INotifyCompletion.OnCompleted
    End Sub

    Public Sub GetResult()
    End Sub
End Class
";
            await VerifyVB.VerifyCodeFixAsync(code, code);
        }

        [TestMethod]
        public async Task CSharpAwaitAwaitTaskAsync()
        {
            var code = @"
using System.Threading.Tasks;

public class C
{
    public async Task M()
    {
        Task<Task> t = null;
        await [|await [|t|]|]; // both have warnings.
        await [|await t.ConfigureAwait(false)|]; // outer await is wrong.
        await (await [|t|]).ConfigureAwait(false); // inner await is wrong.
        await (await t.ConfigureAwait(false)).ConfigureAwait(false); // both correct.

        ValueTask<ValueTask> vt = default;
        await [|await [|vt|]|]; // both have warnings.
        await [|await vt.ConfigureAwait(false)|]; // outer await is wrong.
        await (await [|vt|]).ConfigureAwait(false); // inner await is wrong.
        await (await vt.ConfigureAwait(false)).ConfigureAwait(false); // both correct.
    }
}
";

            var fixedCode = @"
using System.Threading.Tasks;

public class C
{
    public async Task M()
    {
        Task<Task> t = null;
        await (await t.ConfigureAwait(false)).ConfigureAwait(false); // both have warnings.
        await (await t.ConfigureAwait(false)).ConfigureAwait(false); // outer await is wrong.
        await (await t.ConfigureAwait(false)).ConfigureAwait(false); // inner await is wrong.
        await (await t.ConfigureAwait(false)).ConfigureAwait(false); // both correct.

        ValueTask<ValueTask> vt = default;
        await (await vt.ConfigureAwait(false)).ConfigureAwait(false); // both have warnings.
        await (await vt.ConfigureAwait(false)).ConfigureAwait(false); // outer await is wrong.
        await (await vt.ConfigureAwait(false)).ConfigureAwait(false); // inner await is wrong.
        await (await vt.ConfigureAwait(false)).ConfigureAwait(false); // both correct.
    }
}
";

            await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
        }

        [TestMethod]
        public async Task BasicAwaitAwaitTaskAsync()
        {
            var code = @"
Imports System.Threading.Tasks

Public Class C
    Public Async Function M() As Task
        Dim t As Task(Of Task)
        Await [|Await [|t|]|] ' both have warnings.
        Await [|Await t.ConfigureAwait(False)|] ' outer await is wrong.
        Await (Await [|t|]).ConfigureAwait(False) ' inner await is wrong.
        Await (Await t.ConfigureAwait(False)).ConfigureAwait(False) ' both correct.

        Dim vt As ValueTask(Of ValueTask)
        Await [|Await [|vt|]|] ' both have warnings.
        Await [|Await vt.ConfigureAwait(False)|] ' outer await is wrong.
        Await (Await [|vt|]).ConfigureAwait(False) ' inner await is wrong.
        Await (Await vt.ConfigureAwait(False)).ConfigureAwait(False) ' both correct.
    End Function
End Class
";
            var fixedCode = @"
Imports System.Threading.Tasks

Public Class C
    Public Async Function M() As Task
        Dim t As Task(Of Task)
        Await (Await t.ConfigureAwait(False)).ConfigureAwait(False) ' both have warnings.
        Await (Await t.ConfigureAwait(False)).ConfigureAwait(False) ' outer await is wrong.
        Await (Await t.ConfigureAwait(False)).ConfigureAwait(False) ' inner await is wrong.
        Await (Await t.ConfigureAwait(False)).ConfigureAwait(False) ' both correct.

        Dim vt As ValueTask(Of ValueTask)
        Await (Await vt.ConfigureAwait(False)).ConfigureAwait(False) ' both have warnings.
        Await (Await vt.ConfigureAwait(False)).ConfigureAwait(False) ' outer await is wrong.
        Await (Await vt.ConfigureAwait(False)).ConfigureAwait(False) ' inner await is wrong.
        Await (Await vt.ConfigureAwait(False)).ConfigureAwait(False) ' both correct.
    End Function
End Class
";

            await VerifyVB.VerifyCodeFixAsync(code, fixedCode);
        }

        [TestMethod]
        public async Task CSharpComplexAwaitTaskAsync()
        {
            var code = @"
using System;
using System.Threading.Tasks;

public class C
{
    public async Task M()
    {
        int x = 10 + await [|GetTask()|];
        Func<Task<int>> a = async () => await [|GetTask()|];
        Console.WriteLine(await [|GetTask()|]);
    }

    public Task<int> GetTask() { throw new NotImplementedException(); }
}
";
            var fixedCode = @"
using System;
using System.Threading.Tasks;

public class C
{
    public async Task M()
    {
        int x = 10 + await GetTask().ConfigureAwait(false);
        Func<Task<int>> a = async () => await GetTask().ConfigureAwait(false);
        Console.WriteLine(await GetTask().ConfigureAwait(false));
    }

    public Task<int> GetTask() { throw new NotImplementedException(); }
}
";

            await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
        }

        [TestMethod]
        public async Task BasicComplexAwaitTaskAsync()
        {
            var code = @"
Imports System
Imports System.Threading.Tasks

Public Class C
    Public Async Function M() As Task
        Dim x As Integer = 10 + Await [|GetTask()|]
        Dim a As Func(Of Task(Of Integer)) = Async Function() Await [|GetTask()|]
        Console.WriteLine(Await [|GetTask()|])
    End Function
    Public Function GetTask() As Task(Of Integer)
        Throw New NotImplementedException()
    End Function
End Class
";
            var fixedCode = @"
Imports System
Imports System.Threading.Tasks

Public Class C
    Public Async Function M() As Task
        Dim x As Integer = 10 + Await GetTask().ConfigureAwait(False)
        Dim a As Func(Of Task(Of Integer)) = Async Function() Await GetTask().ConfigureAwait(False)
        Console.WriteLine(Await GetTask().ConfigureAwait(False))
    End Function
    Public Function GetTask() As Task(Of Integer)
        Throw New NotImplementedException()
    End Function
End Class
";

            await VerifyVB.VerifyCodeFixAsync(code, fixedCode);
        }

        [TestMethod, WorkItem(1953, "https://github.com/dotnet/roslyn-analyzers/issues/1953")]
        public async Task CSharpAsyncVoidMethod_DiagnosticAsync()
        {
            var code = @"
using System.Threading.Tasks;

public class C
{
    private Task t;
    public async void M()
    {
        await [|M1Async()|];
    }

    private async Task M1Async()
    {
        await t.ConfigureAwait(false);
    }
}";
            var fixedCode = @"
using System.Threading.Tasks;

public class C
{
    private Task t;
    public async void M()
    {
        await M1Async().ConfigureAwait(false);
    }

    private async Task M1Async()
    {
        await t.ConfigureAwait(false);
    }
}";

            await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
        }

        [TestMethod, WorkItem(1953, "https://github.com/dotnet/roslyn-analyzers/issues/1953")]
        [DataRow("dotnet_code_quality.exclude_async_void_methods = true")]
        [DataRow("dotnet_code_quality.CA2007.exclude_async_void_methods = true")]
        public async Task CSharpAsyncVoidMethod_AnalyzerOption_NoDiagnosticAsync(string editorConfigText)
        {
            var code = @"
using System.Threading.Tasks;

public class C
{
    private Task t;
    public async void M()
    {
        await M1Async();
    }

    private async Task M1Async()
    {
        await t.ConfigureAwait(false);
    }
}";
            await new VerifyCS.Test
            {
                TestState =
                {
                    Sources = { code },
                    AnalyzerConfigFiles = { ("/.editorconfig", $@"root = true

[*]
{editorConfigText}
") }
                }
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod, WorkItem(1953, "https://github.com/dotnet/roslyn-analyzers/issues/1953")]
        [DataRow("dotnet_code_quality.exclude_async_void_methods = false")]
        [DataRow("dotnet_code_quality.CA2007.exclude_async_void_methods = false")]
        public async Task CSharpAsyncVoidMethod_AnalyzerOption_DiagnosticAsync(string editorConfigText)
        {
            var code = @"
using System.Threading.Tasks;

public class C
{
    private Task t;
    public async void M()
    {
        await [|M1Async()|];
    }

    private async Task M1Async()
    {
        await t.ConfigureAwait(false);
    }
}";
            var fixedCode = @"
using System.Threading.Tasks;

public class C
{
    private Task t;
    public async void M()
    {
        await M1Async().ConfigureAwait(false);
    }

    private async Task M1Async()
    {
        await t.ConfigureAwait(false);
    }
}";

            await new VerifyCS.Test
            {
                TestState =
                {
                    Sources = { code },
                    AnalyzerConfigFiles = { ("/.editorconfig", $@"root = true

[*]
{editorConfigText}
") }
                },
                FixedState =
                {
                    Sources = { fixedCode },
                },
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod, WorkItem(1953, "https://github.com/dotnet/roslyn-analyzers/issues/1953")]
        [DataRow("", true)]
        [DataRow("dotnet_code_quality.output_kind = ConsoleApplication", false)]
        [DataRow("dotnet_code_quality.CA2007.output_kind = ConsoleApplication, WindowsApplication", false)]
        [DataRow("dotnet_code_quality.output_kind = DynamicallyLinkedLibrary", true)]
        [DataRow("dotnet_code_quality.CA2007.output_kind = ConsoleApplication, DynamicallyLinkedLibrary", true)]
        public async Task CSharpSimpleAwaitTask_AnalyzerOption_OutputKindAsync(string editorConfigText, bool isExpectingDiagnostic)
        {
            var csharpTest = new VerifyCS.Test
            {
                TestState =
                {
                    Sources =
                    {
                         @"
using System.Threading.Tasks;

public class C
{
    public async Task M()
    {
        Task t = null;
        await {|#0:t|};
    }
}
"
                    },
                    AnalyzerConfigFiles = { ("/.editorconfig", $@"root = true

[*]
{editorConfigText}
") }
                }
            };

            if (isExpectingDiagnostic)
            {
                csharpTest.ExpectedDiagnostics.Add(VerifyCS.Diagnostic().WithLocation(0));
            }

            await csharpTest.RunAsync(CancellationToken.None);
        }

        [TestMethod, WorkItem(2393, "https://github.com/dotnet/roslyn-analyzers/issues/2393")]
        public async Task CSharpSimpleAwaitTaskInLocalFunctionAsync()
        {
            var code = @"
using System.Threading.Tasks;

public class C
{
    public void M()
    {
        async Task CoreAsync()
        {
            Task t = null;
            await [|t|];
        }
    }
}
";
            var fixedCode = @"
using System.Threading.Tasks;

public class C
{
    public void M()
    {
        async Task CoreAsync()
        {
            Task t = null;
            await t.ConfigureAwait(false);
        }
    }
}
";

            await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
        }

        [TestMethod, WorkItem(6652, "https://github.com/dotnet/roslyn-analyzers/issues/6652")]
        public Task CsharpAwaitIAsyncEnumerable_DiagnosticAsync()
        {
            return new VerifyCS.Test
            {
                TestCode = @"
using System.Collections.Generic;
using System.Threading.Tasks;

public class C
{
	public async Task Test(IAsyncEnumerable<int> enumerable)
	{
		await foreach(var i in [|enumerable|])
		{
		}
	}
}",
                FixedCode = @"
using System.Collections.Generic;
using System.Threading.Tasks;

public class C
{
	public async Task Test(IAsyncEnumerable<int> enumerable)
	{
		await foreach(var i in enumerable.ConfigureAwait(false))
		{
		}
	}
}",
                LanguageVersion = LanguageVersion.CSharp8
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod, WorkItem(6652, "https://github.com/dotnet/roslyn-analyzers/issues/6652")]
        [DataRow("true")]
        [DataRow("false")]
        public Task CsharpAwaitIAsyncEnumerable_NoDiagnosticAsync(string continueOnCapturedContext)
        {
            return new VerifyCS.Test
            {
                TestCode = @$"
using System.Collections.Generic;
using System.Threading.Tasks;

public class C
{{
	public async Task Test(IAsyncEnumerable<int> enumerable)
	{{
		await foreach(var i in enumerable.ConfigureAwait({continueOnCapturedContext}))
		{{
		}}
	}}
}}",
                LanguageVersion = LanguageVersion.CSharp8
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod, WorkItem(6652, "https://github.com/dotnet/roslyn-analyzers/issues/6652")]
        public Task CsharpForEachEnumerable_NoDiagnosticAsync()
        {
            return new VerifyCS.Test
            {
                TestCode = @"
using System.Collections.Generic;
using System.Threading.Tasks;

public class C
{
	public void Test(IEnumerable<int> enumerable)
	{
		foreach(var i in enumerable)
		{
		}
	}
}",
                LanguageVersion = LanguageVersion.CSharp8
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod, WorkItem(53461, "https://github.com/dotnet/sdk/issues/53461")]
        public Task CSharpNoDiagnosticForPatternBasedAwaitUsing_UsingStatement()
        {
            return new VerifyCS.Test
            {
                TestCode = """
                    using System.Runtime.CompilerServices;
                    using System.Threading.Tasks;

                    public struct CustomAsyncDisposable
                    {
                        public ConfiguredValueTaskAwaitable DisposeAsync() => default;
                    }

                    public static class Class
                    {
                        public static async Task Test()
                        {
                            await using (var cad = new CustomAsyncDisposable())
                            {
                            }
                        }
                    }
                    """,
                LanguageVersion = LanguageVersion.CSharp8
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod, WorkItem(53461, "https://github.com/dotnet/sdk/issues/53461")]
        public Task CSharpNoDiagnosticForPatternBasedAwaitUsing_UsingDeclaration()
        {
            return new VerifyCS.Test
            {
                TestCode = """
                    using System.Runtime.CompilerServices;
                    using System.Threading.Tasks;

                    public struct CustomAsyncDisposable
                    {
                        public ConfiguredValueTaskAwaitable DisposeAsync() => default;
                    }

                    public static class Class
                    {
                        public static async Task Test()
                        {
                            await using var cad = new CustomAsyncDisposable();
                        }
                    }
                    """,
                LanguageVersion = LanguageVersion.CSharp8
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod, WorkItem(53461, "https://github.com/dotnet/sdk/issues/53461")]
        public Task CSharpNoDiagnosticForPatternBasedAwaitForEach()
        {
            return new VerifyCS.Test
            {
                TestCode = """
                    using System.Runtime.CompilerServices;
                    using System.Threading.Tasks;

                    public struct CustomAsyncEnumerable<T>
                    {
                        public ConfiguredCancelableAsyncEnumerable<T>.Enumerator GetAsyncEnumerator() => default;
                    }

                    public static class Class
                    {
                        public static async Task Test()
                        {
                            await foreach (var i in new CustomAsyncEnumerable<int>())
                            {
                            }
                        }
                    }
                    """,
                LanguageVersion = LanguageVersion.CSharp8
            }.RunAsync(CancellationToken.None);
        }
    }
}
