// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using Microsoft.CodeAnalysis.Testing;
using Test.Utilities;
using VerifyCS = Test.Utilities.CSharpCodeFixVerifier<
    Microsoft.NetCore.CSharp.Analyzers.Runtime.CSharpForwardCancellationTokenToInvocationsAnalyzer,
    Microsoft.NetCore.CSharp.Analyzers.Runtime.CSharpForwardCancellationTokenToInvocationsFixer>;
using VerifyVB = Test.Utilities.VisualBasicCodeFixVerifier<
    Microsoft.NetCore.VisualBasic.Analyzers.Runtime.BasicForwardCancellationTokenToInvocationsAnalyzer,
    Microsoft.NetCore.VisualBasic.Analyzers.Runtime.BasicForwardCancellationTokenToInvocationsFixer>;

namespace Microsoft.NetCore.Analyzers.Runtime.UnitTests
{
    [TestClass]
    public class ForwardCancellationTokenToInvocationsTests
    {
        public TestContext TestContext { get; set; }

        #region No Diagnostic - C#

        [TestMethod]
        public async Task CS_NoDiagnostic_NoParentToken_AsyncNoTokenAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    async void M()
                    {
                        await MethodAsync();
                    }
                    Task MethodAsync() => Task.CompletedTask;
                }

                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CS_NoDiagnostic_NoParentToken_SyncNoTokenAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                class C
                {
                    void M()
                    {
                        MyMethod();
                    }
                    void MyMethod() {}
                }

                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CS_NoDiagnostic_NoParentToken_TokenDefaultAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    async void M()
                    {
                        await MethodAsync();
                    }
                    Task MethodAsync(CancellationToken c = default) => Task.CompletedTask;
                }

                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CS_NoDiagnostic_NoTokenAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    async void M(CancellationToken ct)
                    {
                        await MethodAsync();
                    }
                    Task MethodAsync() => Task.CompletedTask;
                }

                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CS_NoDiagnostic_OverloadArgumentsDontMatchAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    async void M(CancellationToken ct)
                    {
                        await MethodAsync(5, "Hello world");
                    }
                    Task MethodAsync(int i, string s) => Task.CompletedTask;
                    Task MethodAsync(int i, CancellationToken ct) => Task.CompletedTask;
                }

                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CS_NoDiagnostic_Overload_AlreadyPassingTokenAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    async void M(CancellationToken ct)
                    {
                        await MethodAsync(ct);
                    }
                    Task MethodAsync() => Task.CompletedTask;
                    Task MethodAsync(CancellationToken c) => Task.CompletedTask;
                }

                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CS_NoDiagnostic_Default_AlreadyPassingTokenAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System.Threading;
                class C
                {
                    void M(CancellationToken ct)
                    {
                        Method(ct);
                    }
                    void Method(CancellationToken c = default) {}
                }

                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CS_NoDiagnostic_PassingTokenFromSourceAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    async void M(CancellationToken ct)
                    {
                        CancellationTokenSource cts = new CancellationTokenSource();
                        await MethodAsync(cts.Token);
                    }
                    Task MethodAsync() => Task.CompletedTask;
                    Task MethodAsync(CancellationToken c) => Task.CompletedTask;
                }

                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CS_NoDiagnostic_PassingExplicitDefaultAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    async void M(CancellationToken ct)
                    {
                        await MethodAsync(default);
                    }
                    Task MethodAsync() => Task.CompletedTask;
                    Task MethodAsync(CancellationToken c) => Task.CompletedTask;
                }

                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CS_NoDiagnostic_PassingExplicitDefaultCancellationTokenAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    async void M(CancellationToken ct)
                    {
                        await MethodAsync(default(CancellationToken));
                    }
                    Task MethodAsync() => Task.CompletedTask;
                    Task MethodAsync(CancellationToken c) => Task.CompletedTask;
                }

                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CS_NoDiagnostic_PassingExplicitCancellationTokenNoneAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    async void M(CancellationToken ct)
                    {
                        await MethodAsync(CancellationToken.None);
                    }
                    Task MethodAsync() => Task.CompletedTask;
                    Task MethodAsync(CancellationToken c) => Task.CompletedTask;
                }

                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CS_NoDiagnostic_OverloadTokenNotLastParameterAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    async void M(CancellationToken ct)
                    {
                        await MethodAsync();
                    }
                    Task MethodAsync() => Task.CompletedTask;
                    Task MethodAsync(int x, CancellationToken ct, string s) => Task.CompletedTask;
                }

                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CS_NoDiagnostic_OverloadWithMultipleTokensAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    async void M(CancellationToken ct)
                    {
                        await MethodAsync();
                    }
                    Task MethodAsync() => Task.CompletedTask;
                    Task MethodAsync(CancellationToken c1, CancellationToken ct2) => Task.CompletedTask;
                }

                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CS_NoDiagnostic_OverloadWithMultipleTokensSeparatedAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    async void M(CancellationToken ct)
                    {
                        await MethodAsync();
                    }
                    Task MethodAsync() => Task.CompletedTask;
                    Task MethodAsync(int x, CancellationToken c1, string s, CancellationToken ct2) => Task.CompletedTask;
                }

                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CS_NoDiagnostic_NamedTokenUnorderedAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    async void M(CancellationToken ct)
                    {
                        await MethodAsync(s: "Hello world", c: CancellationToken.None, x: 5);
                    }
                    Task MethodAsync(int x, string s, CancellationToken c) => Task.CompletedTask;
                }

                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CS_NoDiagnostic_Overload_NamedTokenUnorderedAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    async void M(CancellationToken ct)
                    {
                        await MethodAsync(s: "Hello world", c: CancellationToken.None, x: 5);
                    }
                    Task MethodAsync(int x, string s) => Task.CompletedTask;
                    Task MethodAsync(int x, string s, CancellationToken c) => Task.CompletedTask;
                }

                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CS_NoDiagnostic_CancellationTokenSource_ParamsUsed_OrderAsync()
        {
            /*
            CancellationTokenSource has 3 different overloads that take CancellationToken arguments.
            We should detect if a ct is passed and not offer a diagnostic, because it's considered one of the `params`.

            public class CancellationTokenSource : IDisposable
            {
                public static CancellationTokenSource CreateLinkedTokenSource(CancellationToken token);
                public static CancellationTokenSource CreateLinkedTokenSource(CancellationToken token1, CancellationToken token2);
                public static CancellationTokenSource CreateLinkedTokenSource(params CancellationToken[] tokens);
            }
            */
            await CS8VerifyAnalyzerAsync("""
                using System.Threading;
                class C
                {
                    void M(CancellationToken ct)
                    {
                        CTS.Method(ct); // Don't diagnose
                    }
                }
                class CTS
                {
                    public static void Method(CancellationToken token){}
                    public static void Method(CancellationToken token1, CancellationToken token2){}
                    public static void Method(params CancellationToken[] tokens){}
                }

                """);
        }

        [TestMethod]
        public async Task CS_NoDiagnostic_ExtensionMethodTakesTokenAsync()
        {
            // The extension method is in another class, make sure the object mc is not substituted with the static class name
            string originalCode = """
                using System;
                using System.Threading;
                class C
                {
                    public void M(CancellationToken ct)
                    {
                        MyClass mc = new MyClass();
                        mc.MyMethod();
                    }
                }
                public class MyClass
                {
                    public void MyMethod() { }
                }
                public static class Extensions
                {
                    public static void MyMethod(this MyClass mc, CancellationToken c) { }
                }

                """;
            await CS8VerifyAnalyzerAsync(originalCode);
        }

        [TestMethod]
        [WorkItem(3786, "https://github.com/dotnet/roslyn-analyzers/issues/3786")]
        public async Task CS_NoDiagnostic_ParametersDifferMoreThanOneAsync()
        {
            await CS8VerifyAnalyzerAsync("""
                using System;
                using System.Threading;
                class C
                {
                    void MyMethod(int i) {}
                    void MyMethod(int i, bool b) {}
                    void MyMethod(int i, bool b, CancellationToken c) {}

                    public void M(CancellationToken ct)
                    {
                        MyMethod(1);
                    }
                }

                """);
        }

        [TestMethod]
        [WorkItem(3786, "https://github.com/dotnet/roslyn-analyzers/issues/3786")]
        public async Task CS_NoDiagnostic_LambdaAndExtensionMethod_NoTokenInLambdaAsync()
        {
            // Only for local methods will we look for the ct in the top-most ancestor
            // For anonymous methods we will only look in the immediate ancestor
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                using System.Threading;
                public static class Extensions
                {
                    public static void Extension(this bool b, Action<int> action) {}
                    public static void MyMethod(this int i, CancellationToken c = default) {}
                }
                class C
                {
                    public void M(CancellationToken ct)
                    {
                        bool b = false;
                        b.Extension((j) =>
                        {
                            j.MyMethod();
                        });
                    }
                }

                """, TestContext.CancellationToken);
        }

        [TestMethod]
        [WorkItem(3786, "https://github.com/dotnet/roslyn-analyzers/issues/3786")]
        public async Task CS_NoDiagnostic_AnonymousDelegateAndExtensionMethod_NoTokenInAnonymousDelegateAsync()
        {
            // Only for local methods will we look for the ct in the top-most ancestor
            // For anonymous methods we will only look in the immediate ancestor
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                using System.Threading;
                public static class Extensions
                {
                    public delegate void MyDelegate(int i);
                    public static void Extension(this bool b, MyDelegate d) {}
                    public static void MyMethod(this int i, CancellationToken c = default) {}
                }
                class C
                {
                    public void M(CancellationToken ct)
                    {
                        bool b = false;
                        b.Extension((int j) =>
                        {
                            j.MyMethod();
                        });
                    }
                }

                """, TestContext.CancellationToken);
        }

        [TestMethod]
        [WorkItem(4985, "https://github.com/dotnet/roslyn-analyzers/issues/4985")]
        public async Task CS_NoDiagnostic_ReturnTypesDifferAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                using System.Threading;
                using System.Threading.Tasks;

                class P
                {
                    static void M1(string s, CancellationToken cancellationToken)
                    {
                        var result = M2(s);
                    }

                    static Task M2(string s) { throw new NotImplementedException(); }

                    static int M2(string s, CancellationToken cancellationToken) { throw new NotImplementedException(); }
                }

                """, TestContext.CancellationToken);
        }

        [TestMethod]
        [WorkItem(5965, "https://github.com/dotnet/roslyn-analyzers/issues/5965")]
        public async Task CS_ArgList()
        {
            var source = """
                using System;
                using System.Threading;
                using System.Threading.Tasks;
                class P
                {
                    static void M1(string s, CancellationToken cancellationToken, __arglist)
                    {
                        var result = M2(s, __arglist(0));
                    }
                    static Task M2(string s, __arglist) { throw new NotImplementedException(); }
                    static int M2(string s, CancellationToken cancellationToken, __arglist) { throw new NotImplementedException(); }
                }
                """;
            await VerifyCS.VerifyCodeFixAsync(source, source, TestContext.CancellationToken);
        }

        [TestMethod]
        [WorkItem(6819, "https://github.com/dotnet/roslyn-analyzers/issues/6819")]
        public async Task ObsoleteOverload()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                using System.Threading;

                class Test
                {
                    public void Main(CancellationToken token)
                    {
                        Run();
                    }

                    public void Run() {}

                    [Obsolete]
                    public void Run(CancellationToken token) {}
                }
                """, TestContext.CancellationToken);
        }

        #endregion

        #region Diagnostics with no fix = C#

        [TestMethod]
        public async Task CS_AnalyzerOnlyDiagnostic_OverloadWithNamedParametersUnorderedAsync()
        {
            // This is a special case that will get a diagnostic but will not get a fix
            // because the fixer does not currently have a way to know the overload's ct parameter name
            // If the ct argument got added at the end without a name, compilation would fail with:
            // CA8323: Named argument 'z' is used out-of-position but is followed by an unnamed argument
            string originalCode = """
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    Task M(CancellationToken ct)
                    {
                        return [|MethodAsync|](z: "Hello world", x: 5, y: true);
                    }
                    Task MethodAsync(int x, bool y = default, string z = "") => Task.CompletedTask;
                    Task MethodAsync(int x, bool y = default, string z = "", CancellationToken c = default) => Task.CompletedTask;
                }

                """;
            await VerifyCS.VerifyAnalyzerAsync(originalCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CS_AnalyzerOnlyDiagnostic_CancellationTokenSource_ParamsEmptyAsync()
        {
            /*
            CancellationTokenSource has 3 different overloads that take CancellationToken arguments.
            When no ct is passed, because the overload that takes one instance is not setting a default value, then the analyzer considers it the `params`.

            public class CancellationTokenSource : IDisposable
            {
                public static CancellationTokenSource CreateLinkedTokenSource(CancellationToken token);
                public static CancellationTokenSource CreateLinkedTokenSource(CancellationToken token1, CancellationToken token2);
                public static CancellationTokenSource CreateLinkedTokenSource(params CancellationToken[] tokens);
            }

            In C#, the invocation for a static method includes the type and the dot
            */
            string originalCode = """
                using System.Threading;
                class C
                {
                    void M(CancellationToken ct)
                    {
                        CancellationTokenSource cts = [|CancellationTokenSource.CreateLinkedTokenSource|]();
                    }
                }

                """;
            await CS8VerifyAnalyzerAsync(originalCode);
        }

        [TestMethod]
        [WorkItem(3786, "https://github.com/dotnet/roslyn-analyzers/issues/3786")]
        public async Task CS_AnalyzerOnlyDiagnostic_StaticLocalMethodAsync()
        {
            // Local static functions are available in C# >= 8.0
            // The user should fix convert the static local method into a non-static local method,
            // or pass `default` or `CancellationToken.None` manually
            string originalCode = """
                using System;
                using System.Threading;
                class C
                {
                    public static void MyMethod(int i, CancellationToken c = default) {}
                    public void M(CancellationToken ct)
                    {
                        LocalStaticMethod();
                        static void LocalStaticMethod()
                        {
                            [|MyMethod|](5);
                        }
                    }
                }

                """;
            await CS8VerifyAnalyzerAsync(originalCode);
        }

        [TestMethod]
        [WorkItem(3786, "https://github.com/dotnet/roslyn-analyzers/issues/3786")]
        public async Task CS_AnalyzerOnlyDiagnostic_LocalMethod_InsideOf_StaticLocalMethod_TokenInTopParentAsync()
        {
            // Local static functions are available in C# >= 8.0
            // The user should fix convert the static local method into a non-static local method,
            // or pass `default` or `CancellationToken.None` manually
            string originalCode = """
                using System;
                using System.Threading;
                class C
                {
                    public static void MyMethod(int i, CancellationToken c = default) {}
                    public void M(CancellationToken ct)
                    {
                        LocalStaticMethod();
                        static void LocalStaticMethod()
                        {
                            LocalMethod();
                            void LocalMethod()
                            {
                                [|MyMethod|](5);
                            }
                        }
                    }
                }

                """;
            await CS8VerifyAnalyzerAsync(originalCode);
        }

        #endregion

        #region Diagnostics with fix = C#

        [TestMethod]
        public async Task CS_Diagnostic_Class_TokenDefaultAsync()
        {
            string originalCode = """
                using System.Threading;
                class C
                {
                    void M(CancellationToken ct)
                    {
                        [|MyMethod|]();
                    }
                    int MyMethod(CancellationToken c = default) => 1;
                }

                """;
            string fixedCode = """
                using System.Threading;
                class C
                {
                    void M(CancellationToken ct)
                    {
                        MyMethod(ct);
                    }
                    int MyMethod(CancellationToken c = default) => 1;
                }

                """;
            await VerifyCS.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CS_Diagnostic_Class_TokenDefault_WithConfigureAwaitAsync()
        {
            string originalCode = """
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    async void M(CancellationToken ct)
                    {
                        await [|MethodAsync|]().ConfigureAwait(false);
                    }
                    Task MethodAsync(CancellationToken c = default) => Task.CompletedTask;
                }

                """;
            string fixedCode = """
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    async void M(CancellationToken ct)
                    {
                        await MethodAsync(ct).ConfigureAwait(false);
                    }
                    Task MethodAsync(CancellationToken c = default) => Task.CompletedTask;
                }

                """;
            await VerifyCS.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CS_Diagnostic_NoAwaitAsync()
        {
            string originalCode = """
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    void M(CancellationToken ct)
                    {
                        [|MethodAsync|]();
                    }
                    Task MethodAsync(CancellationToken c = default) => Task.CompletedTask;
                }

                """;
            string fixedCode = """
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    void M(CancellationToken ct)
                    {
                        MethodAsync(ct);
                    }
                    Task MethodAsync(CancellationToken c = default) => Task.CompletedTask;
                }

                """;
            await VerifyCS.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CS_Diagnostic_SaveTaskAsync()
        {
            string originalCode = """
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    void M(CancellationToken ct)
                    {
                        Task t = [|MethodAsync|]();
                    }
                    Task MethodAsync(CancellationToken c = default) => Task.CompletedTask;
                }

                """;
            string fixedCode = """
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    void M(CancellationToken ct)
                    {
                        Task t = MethodAsync(ct);
                    }
                    Task MethodAsync(CancellationToken c = default) => Task.CompletedTask;
                }

                """;
            await VerifyCS.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CS_Diagnostic_ClassStaticMethod_TokenDefaultAsync()
        {
            string originalCode = """
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    async void M(CancellationToken ct)
                    {
                        await [|MethodAsync|]();
                    }
                    static Task MethodAsync(CancellationToken c = default) => Task.CompletedTask;
                }

                """;
            string fixedCode = """
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    async void M(CancellationToken ct)
                    {
                        await MethodAsync(ct);
                    }
                    static Task MethodAsync(CancellationToken c = default) => Task.CompletedTask;
                }

                """;
            await VerifyCS.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CS_Diagnostic_ClassStaticMethod_TokenDefault_WithConfigureAwaitAsync()
        {
            string originalCode = """
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    async void M(CancellationToken ct)
                    {
                        await [|MethodAsync|]().ConfigureAwait(false);
                    }
                    static Task MethodAsync(CancellationToken c = default) => Task.CompletedTask;
                }

                """;
            string fixedCode = """
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    async void M(CancellationToken ct)
                    {
                        await MethodAsync(ct).ConfigureAwait(false);
                    }
                    static Task MethodAsync(CancellationToken c = default) => Task.CompletedTask;
                }

                """;
            await VerifyCS.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CS_Diagnostic_OtherClass_TokenDefaultAsync()
        {
            string originalCode = """
                using System.Threading;
                class C
                {
                    void M(CancellationToken ct)
                    {
                        O o = new O();
                        [|o.MyMethod|]();
                    }
                }
                class O
                {
                    public int MyMethod(CancellationToken c = default) => 1;
                }

                """;
            string fixedCode = """
                using System.Threading;
                class C
                {
                    void M(CancellationToken ct)
                    {
                        O o = new O();
                        o.MyMethod(ct);
                    }
                }
                class O
                {
                    public int MyMethod(CancellationToken c = default) => 1;
                }

                """;
            await VerifyCS.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CS_Diagnostic_OtherClass_TokenDefault_WithConfigureAwaitAsync()
        {
            string originalCode = """
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    async void M(CancellationToken ct)
                    {
                        O o = new O();
                        await [|o.MethodAsync|]();
                    }
                }
                class O
                {
                    public Task MethodAsync() => Task.CompletedTask;
                    public Task MethodAsync(CancellationToken c) => Task.CompletedTask;
                }

                """;
            string fixedCode = """
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    async void M(CancellationToken ct)
                    {
                        O o = new O();
                        await o.MethodAsync(ct);
                    }
                }
                class O
                {
                    public Task MethodAsync() => Task.CompletedTask;
                    public Task MethodAsync(CancellationToken c) => Task.CompletedTask;
                }

                """;
            await VerifyCS.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CS_Diagnostic_OtherClassStaticMethod_TokenDefaultAsync()
        {
            // The invocation for a static method includes the type and the dot
            string originalCode = """
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    async void M(CancellationToken ct)
                    {
                        await [|O.MethodAsync|]();
                    }
                }
                class O
                {
                    public static Task MethodAsync(CancellationToken c = default) => Task.CompletedTask;
                }

                """;
            string fixedCode = """
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    async void M(CancellationToken ct)
                    {
                        await O.MethodAsync(ct);
                    }
                }
                class O
                {
                    public static Task MethodAsync(CancellationToken c = default) => Task.CompletedTask;
                }

                """;
            await VerifyCS.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CS_Diagnostic_OtherClassStaticMethod_TokenDefault_WithConfigureAwaitAsync()
        {
            // The invocation for a static method includes the type and the dot
            string originalCode = """
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    async void M(CancellationToken ct)
                    {
                        await [|O.MethodAsync|]();
                    }
                }
                class O
                {
                    static public Task MethodAsync() => Task.CompletedTask;
                    static public Task MethodAsync(CancellationToken c) => Task.CompletedTask;
                }

                """;
            string fixedCode = """
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    async void M(CancellationToken ct)
                    {
                        await O.MethodAsync(ct);
                    }
                }
                class O
                {
                    static public Task MethodAsync() => Task.CompletedTask;
                    static public Task MethodAsync(CancellationToken c) => Task.CompletedTask;
                }

                """;
            await VerifyCS.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CS_Diagnostic_Struct_TokenDefaultAsync()
        {
            string originalCode = """
                using System.Threading;
                using System.Threading.Tasks;
                struct S
                {
                    async void M(CancellationToken ct)
                    {
                        await [|MethodAsync|]();
                    }
                    Task MethodAsync(CancellationToken c = default) => Task.CompletedTask;
                }

                """;
            string fixedCode = """
                using System.Threading;
                using System.Threading.Tasks;
                struct S
                {
                    async void M(CancellationToken ct)
                    {
                        await MethodAsync(ct);
                    }
                    Task MethodAsync(CancellationToken c = default) => Task.CompletedTask;
                }

                """;
            await VerifyCS.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CS_Diagnostic_Struct_TokenDefault_WithConfigureAwaitAsync()
        {
            string originalCode = """
                using System.Threading;
                using System.Threading.Tasks;
                struct S
                {
                    async void M(CancellationToken ct)
                    {
                        await [|MethodAsync|]().ConfigureAwait(false);
                    }
                    Task MethodAsync(CancellationToken c = default) => Task.CompletedTask;
                }

                """;
            string fixedCode = """
                using System.Threading;
                using System.Threading.Tasks;
                struct S
                {
                    async void M(CancellationToken ct)
                    {
                        await MethodAsync(ct).ConfigureAwait(false);
                    }
                    Task MethodAsync(CancellationToken c = default) => Task.CompletedTask;
                }

                """;
            await VerifyCS.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CS_Diagnostic_OverloadTokenAsync()
        {
            string originalCode = """
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    async void M(CancellationToken ct)
                    {
                        await [|MethodAsync|]();
                    }
                    Task MethodAsync() => Task.CompletedTask;
                    Task MethodAsync(CancellationToken c) => Task.CompletedTask;
                }

                """;
            string fixedCode = """
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    async void M(CancellationToken ct)
                    {
                        await MethodAsync(ct);
                    }
                    Task MethodAsync() => Task.CompletedTask;
                    Task MethodAsync(CancellationToken c) => Task.CompletedTask;
                }

                """;
            await VerifyCS.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CS_Diagnostic_OverloadToken_WithConfigureAwaitAsync()
        {
            string originalCode = """
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    async void M(CancellationToken ct)
                    {
                        await [|MethodAsync|]().ConfigureAwait(true);
                    }
                    Task MethodAsync() => Task.CompletedTask;
                    Task MethodAsync(CancellationToken c) => Task.CompletedTask;
                }

                """;
            string fixedCode = """
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    async void M(CancellationToken ct)
                    {
                        await MethodAsync(ct).ConfigureAwait(true);
                    }
                    Task MethodAsync() => Task.CompletedTask;
                    Task MethodAsync(CancellationToken c) => Task.CompletedTask;
                }

                """;
            await VerifyCS.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CS_Diagnostic_OverloadTokenDefaultAsync()
        {
            string originalCode = """
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    async void M(CancellationToken ct)
                    {
                        await [|MethodAsync|]();
                    }
                    Task MethodAsync() => Task.CompletedTask;
                    Task MethodAsync(CancellationToken c = default) => Task.CompletedTask;
                }

                """;
            string fixedCode = """
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    async void M(CancellationToken ct)
                    {
                        await MethodAsync(ct);
                    }
                    Task MethodAsync() => Task.CompletedTask;
                    Task MethodAsync(CancellationToken c = default) => Task.CompletedTask;
                }

                """;
            await VerifyCS.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CS_Diagnostic_OverloadTokenDefault_WithConfigureAwaitAsync()
        {
            string originalCode = """
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    async void M(CancellationToken ct)
                    {
                        await [|MethodAsync|]().ConfigureAwait(false);
                    }
                    Task MethodAsync() => Task.CompletedTask;
                    Task MethodAsync(CancellationToken c = default) => Task.CompletedTask;
                }

                """;
            string fixedCode = """
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    async void M(CancellationToken ct)
                    {
                        await MethodAsync(ct).ConfigureAwait(false);
                    }
                    Task MethodAsync() => Task.CompletedTask;
                    Task MethodAsync(CancellationToken c = default) => Task.CompletedTask;
                }

                """;
            await VerifyCS.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CS_Diagnostic_OverloadsArgumentsMatchAsync()
        {
            string originalCode = """
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    async void M(CancellationToken ct)
                    {
                        await [|MethodAsync|](5, "Hello world");
                    }
                    Task MethodAsync() => Task.CompletedTask;
                    Task MethodAsync(CancellationToken c) => Task.CompletedTask;
                    Task MethodAsync(int x, string s) => Task.CompletedTask;
                    Task MethodAsync(int x, string s, CancellationToken ct) => Task.CompletedTask;
                }

                """;
            string fixedCode = """
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    async void M(CancellationToken ct)
                    {
                        await MethodAsync(5, "Hello world", ct);
                    }
                    Task MethodAsync() => Task.CompletedTask;
                    Task MethodAsync(CancellationToken c) => Task.CompletedTask;
                    Task MethodAsync(int x, string s) => Task.CompletedTask;
                    Task MethodAsync(int x, string s, CancellationToken ct) => Task.CompletedTask;
                }

                """;
            await VerifyCS.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CS_Diagnostic_OverloadsArgumentsMatch_WithConfigureAwaitAsync()
        {
            string originalCode = """
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    async void M(CancellationToken ct)
                    {
                        await [|MethodAsync|](5, "Hello world").ConfigureAwait(true);
                    }
                    Task MethodAsync() => Task.CompletedTask;
                    Task MethodAsync(CancellationToken c) => Task.CompletedTask;
                    Task MethodAsync(int x, string s) => Task.CompletedTask;
                    Task MethodAsync(int x, string s, CancellationToken ct) => Task.CompletedTask;
                }

                """;
            string fixedCode = """
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    async void M(CancellationToken ct)
                    {
                        await MethodAsync(5, "Hello world", ct).ConfigureAwait(true);
                    }
                    Task MethodAsync() => Task.CompletedTask;
                    Task MethodAsync(CancellationToken c) => Task.CompletedTask;
                    Task MethodAsync(int x, string s) => Task.CompletedTask;
                    Task MethodAsync(int x, string s, CancellationToken ct) => Task.CompletedTask;
                }

                """;
            await VerifyCS.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CS_Diagnostic_ActionDelegateAwaitAsync()
        {
            string originalCode = """
                using System;
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    void M(CancellationToken ct)
                    {
                        Action<CancellationToken> a = async (CancellationToken token) => await [|MethodAsync|]();
                        a(ct);
                    }
                    Task MethodAsync() => Task.CompletedTask;
                    Task MethodAsync(CancellationToken c) => Task.CompletedTask;
                }

                """;
            string fixedCode = """
                using System;
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    void M(CancellationToken ct)
                    {
                        Action<CancellationToken> a = async (CancellationToken token) => await MethodAsync(token);
                        a(ct);
                    }
                    Task MethodAsync() => Task.CompletedTask;
                    Task MethodAsync(CancellationToken c) => Task.CompletedTask;
                }

                """;
            await VerifyCS.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CS_Diagnostic_ActionDelegateNoAwaitAsync()
        {
            string originalCode = """
                using System;
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    void M(CancellationToken ct)
                    {
                        Action<CancellationToken> a = (CancellationToken c) => [|MethodAsync|]();
                        a(ct);
                    }
                    Task MethodAsync() => Task.CompletedTask;
                    Task MethodAsync(CancellationToken c) => Task.CompletedTask;
                }

                """;
            string fixedCode = """
                using System;
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    void M(CancellationToken ct)
                    {
                        Action<CancellationToken> a = (CancellationToken c) => MethodAsync(c);
                        a(ct);
                    }
                    Task MethodAsync() => Task.CompletedTask;
                    Task MethodAsync(CancellationToken c) => Task.CompletedTask;
                }

                """;
            await VerifyCS.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CS_Diagnostic_ActionDelegateAwait_WithConfigureAwaitAsync()
        {
            string originalCode = """
                using System;
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    void M(CancellationToken ct)
                    {
                        Action<CancellationToken> a = async (CancellationToken token) => await [|MethodAsync|]().ConfigureAwait(false);
                        a(ct);
                    }
                    Task MethodAsync() => Task.CompletedTask;
                    Task MethodAsync(CancellationToken c) => Task.CompletedTask;
                }

                """;
            string fixedCode = """
                using System;
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    void M(CancellationToken ct)
                    {
                        Action<CancellationToken> a = async (CancellationToken token) => await MethodAsync(token).ConfigureAwait(false);
                        a(ct);
                    }
                    Task MethodAsync() => Task.CompletedTask;
                    Task MethodAsync(CancellationToken c) => Task.CompletedTask;
                }

                """;
            await VerifyCS.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CS_Diagnostic_FuncDelegateAwaitAsync()
        {
            string originalCode = """
                using System;
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    void M(CancellationToken ct)
                    {
                        Func<CancellationToken, Task<bool>> f = async (CancellationToken token) =>
                        {
                            await [|MethodAsync|]();
                            return true;
                        };
                        f(ct);
                    }
                    Task MethodAsync() => Task.CompletedTask;
                    Task MethodAsync(CancellationToken c) => Task.CompletedTask;
                }

                """;
            string fixedCode = """
                using System;
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    void M(CancellationToken ct)
                    {
                        Func<CancellationToken, Task<bool>> f = async (CancellationToken token) =>
                        {
                            await MethodAsync(token);
                            return true;
                        };
                        f(ct);
                    }
                    Task MethodAsync() => Task.CompletedTask;
                    Task MethodAsync(CancellationToken c) => Task.CompletedTask;
                }

                """;
            await VerifyCS.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CS_Diagnostic_FuncDelegateAwait_WithConfigureAwaitAsync()
        {
            string originalCode = """
                using System;
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    void M(CancellationToken ct)
                    {
                        Func<CancellationToken, Task<bool>> f = async (CancellationToken token) =>
                        {
                            await [|MethodAsync|]().ConfigureAwait(true);
                            return true;
                        };
                        f(ct);
                    }
                    Task MethodAsync() => Task.CompletedTask;
                    Task MethodAsync(CancellationToken c) => Task.CompletedTask;
                }

                """;
            string fixedCode = """
                using System;
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    void M(CancellationToken ct)
                    {
                        Func<CancellationToken, Task<bool>> f = async (CancellationToken token) =>
                        {
                            await MethodAsync(token).ConfigureAwait(true);
                            return true;
                        };
                        f(ct);
                    }
                    Task MethodAsync() => Task.CompletedTask;
                    Task MethodAsync(CancellationToken c) => Task.CompletedTask;
                }

                """;
            await VerifyCS.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CS_Diagnostic_FuncDelegateAwaitOutsideAsync()
        {
            string originalCode = """
                using System;
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    async void M(CancellationToken ct)
                    {
                        Func<CancellationToken, Task> f = (CancellationToken c) => [|MethodAsync|]();
                        await f(ct);
                    }
                    Task MethodAsync() => Task.CompletedTask;
                    Task MethodAsync(CancellationToken c) => Task.CompletedTask;
                }

                """;
            string fixedCode = """
                using System;
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    async void M(CancellationToken ct)
                    {
                        Func<CancellationToken, Task> f = (CancellationToken c) => MethodAsync(c);
                        await f(ct);
                    }
                    Task MethodAsync() => Task.CompletedTask;
                    Task MethodAsync(CancellationToken c) => Task.CompletedTask;
                }

                """;
            await VerifyCS.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CS_Diagnostic_NestedFunctionAwaitAsync()
        {
            string originalCode = """
                using System;
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    void M(CancellationToken ct)
                    {
                        async void LocalMethod(CancellationToken token)
                        {
                            await [|MethodAsync|]();
                        }
                        LocalMethod(ct);
                    }
                    Task MethodAsync() => Task.CompletedTask;
                    Task MethodAsync(CancellationToken c) => Task.CompletedTask;
                }

                """;
            string fixedCode = """
                using System;
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    void M(CancellationToken ct)
                    {
                        async void LocalMethod(CancellationToken token)
                        {
                            await MethodAsync(token);
                        }
                        LocalMethod(ct);
                    }
                    Task MethodAsync() => Task.CompletedTask;
                    Task MethodAsync(CancellationToken c) => Task.CompletedTask;
                }

                """;
            await VerifyCS.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CS_Diagnostic_NestedFunctionNoAwaitAsync()
        {
            string originalCode = """
                using System;
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    void M(CancellationToken ct)
                    {
                        void LocalMethod(CancellationToken token)
                        {
                            [|MethodAsync|]();
                        }
                        LocalMethod(ct);
                    }
                    Task MethodAsync() => Task.CompletedTask;
                    Task MethodAsync(CancellationToken c) => Task.CompletedTask;
                }

                """;
            string fixedCode = """
                using System;
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    void M(CancellationToken ct)
                    {
                        void LocalMethod(CancellationToken token)
                        {
                            MethodAsync(token);
                        }
                        LocalMethod(ct);
                    }
                    Task MethodAsync() => Task.CompletedTask;
                    Task MethodAsync(CancellationToken c) => Task.CompletedTask;
                }

                """;
            await VerifyCS.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CS_Diagnostic_NestedFunctionAwaitOutsideAsync()
        {
            string originalCode = """
                using System;
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    async void M(CancellationToken ct)
                    {
                        Task LocalMethod(CancellationToken token)
                        {
                            return [|MethodAsync|]();
                        }
                        await LocalMethod(ct);
                    }
                    Task MethodAsync() => Task.CompletedTask;
                    Task MethodAsync(CancellationToken c) => Task.CompletedTask;
                }

                """;
            string fixedCode = """
                using System;
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    async void M(CancellationToken ct)
                    {
                        Task LocalMethod(CancellationToken token)
                        {
                            return MethodAsync(token);
                        }
                        await LocalMethod(ct);
                    }
                    Task MethodAsync() => Task.CompletedTask;
                    Task MethodAsync(CancellationToken c) => Task.CompletedTask;
                }

                """;
            await VerifyCS.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CS_Diagnostic_NestedFunctionAwait_WithConfigureAwaitAsync()
        {
            string originalCode = """
                using System;
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    void M(CancellationToken ct)
                    {
                        async void LocalMethod(CancellationToken token)
                        {
                            await [|MethodAsync|]().ConfigureAwait(false);
                        }
                        LocalMethod(ct);
                    }
                    Task MethodAsync() => Task.CompletedTask;
                    Task MethodAsync(CancellationToken c) => Task.CompletedTask;
                }

                """;
            string fixedCode = """
                using System;
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    void M(CancellationToken ct)
                    {
                        async void LocalMethod(CancellationToken token)
                        {
                            await MethodAsync(token).ConfigureAwait(false);
                        }
                        LocalMethod(ct);
                    }
                    Task MethodAsync() => Task.CompletedTask;
                    Task MethodAsync(CancellationToken c) => Task.CompletedTask;
                }

                """;
            await VerifyCS.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CS_Diagnostic_AliasTokenInDefaultAsync()
        {
            string originalCode = """
                using System.Threading;
                using System.Threading.Tasks;
                using TokenAlias = System.Threading.CancellationToken;
                class C
                {
                    async void M(CancellationToken ct)
                    {
                        await [|MethodAsync|]();
                    }
                    Task MethodAsync(TokenAlias c = default) => Task.CompletedTask;
                }

                """;
            string fixedCode = """
                using System.Threading;
                using System.Threading.Tasks;
                using TokenAlias = System.Threading.CancellationToken;
                class C
                {
                    async void M(CancellationToken ct)
                    {
                        await MethodAsync(ct);
                    }
                    Task MethodAsync(TokenAlias c = default) => Task.CompletedTask;
                }

                """;
            await VerifyCS.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CS_Diagnostic_AliasTokenInOverloadAsync()
        {
            string originalCode = """
                using System.Threading;
                using System.Threading.Tasks;
                using TokenAlias = System.Threading.CancellationToken;
                class C
                {
                    async void M(CancellationToken ct)
                    {
                        await [|MethodAsync|]();
                    }
                    Task MethodAsync() => Task.CompletedTask;
                    Task MethodAsync(TokenAlias c) => Task.CompletedTask;
                }

                """;
            string fixedCode = """
                using System.Threading;
                using System.Threading.Tasks;
                using TokenAlias = System.Threading.CancellationToken;
                class C
                {
                    async void M(CancellationToken ct)
                    {
                        await MethodAsync(ct);
                    }
                    Task MethodAsync() => Task.CompletedTask;
                    Task MethodAsync(TokenAlias c) => Task.CompletedTask;
                }

                """;
            await VerifyCS.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CS_Diagnostic_Default_AliasTokenInMethodParameterAsync()
        {
            string originalCode = """
                using System.Threading;
                using System.Threading.Tasks;
                using TokenAlias = System.Threading.CancellationToken;
                class C
                {
                    async void M(TokenAlias ct)
                    {
                        await [|MethodAsync|]();
                    }
                    Task MethodAsync(CancellationToken c = default) => Task.CompletedTask;
                }

                """;
            string fixedCode = """
                using System.Threading;
                using System.Threading.Tasks;
                using TokenAlias = System.Threading.CancellationToken;
                class C
                {
                    async void M(TokenAlias ct)
                    {
                        await MethodAsync(ct);
                    }
                    Task MethodAsync(CancellationToken c = default) => Task.CompletedTask;
                }

                """;
            await VerifyCS.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CS_Diagnostic_Overload_AliasTokenInMethodParameterAsync()
        {
            string originalCode = """
                using System.Threading;
                using System.Threading.Tasks;
                using TokenAlias = System.Threading.CancellationToken;
                class C
                {
                    async void M(TokenAlias ct)
                    {
                        await [|MethodAsync|]();
                    }
                    Task MethodAsync() => Task.CompletedTask;
                    Task MethodAsync(CancellationToken c) => Task.CompletedTask;
                }

                """;
            string fixedCode = """
                using System.Threading;
                using System.Threading.Tasks;
                using TokenAlias = System.Threading.CancellationToken;
                class C
                {
                    async void M(TokenAlias ct)
                    {
                        await MethodAsync(ct);
                    }
                    Task MethodAsync() => Task.CompletedTask;
                    Task MethodAsync(CancellationToken c) => Task.CompletedTask;
                }

                """;
            await VerifyCS.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CS_Diagnostic_Default_AliasTokenInDefaultAndMethodParameterAsync()
        {
            string originalCode = """
                using System.Threading;
                using System.Threading.Tasks;
                using TokenAlias = System.Threading.CancellationToken;
                class C
                {
                    async void M(TokenAlias ct)
                    {
                        await [|MethodAsync|]();
                    }
                    Task MethodAsync(TokenAlias c = default) => Task.CompletedTask;
                }

                """;
            string fixedCode = """
                using System.Threading;
                using System.Threading.Tasks;
                using TokenAlias = System.Threading.CancellationToken;
                class C
                {
                    async void M(TokenAlias ct)
                    {
                        await MethodAsync(ct);
                    }
                    Task MethodAsync(TokenAlias c = default) => Task.CompletedTask;
                }

                """;
            await VerifyCS.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CS_Diagnostic_Default_WithAllDefaultParametersImplicitAsync()
        {
            string originalCode = """
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    Task M(CancellationToken ct)
                    {
                        return [|MethodAsync|]();
                    }
                    Task MethodAsync(int x = 0, bool y = false, CancellationToken c = default)
                    {
                        return Task.CompletedTask;
                    }
                }

                """;
            string fixedCode = """
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    Task M(CancellationToken ct)
                    {
                        return MethodAsync(c: ct);
                    }
                    Task MethodAsync(int x = 0, bool y = false, CancellationToken c = default)
                    {
                        return Task.CompletedTask;
                    }
                }

                """;
            await VerifyCS.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CS_Diagnostic_Default_WithSomeDefaultParametersAsync()
        {
            string originalCode = """
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    async void M(CancellationToken ct)
                    {
                        await [|MethodAsync|](5);
                    }
                    Task MethodAsync(int x, bool y = default, CancellationToken c = default) => Task.CompletedTask;
                }

                """;
            string fixedCode = """
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    async void M(CancellationToken ct)
                    {
                        await MethodAsync(5, c: ct);
                    }
                    Task MethodAsync(int x, bool y = default, CancellationToken c = default) => Task.CompletedTask;
                }

                """;
            await VerifyCS.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CS_Diagnostic_Default_WithNamedParametersAsync()
        {
            string originalCode = """
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    async void M(CancellationToken ct)
                    {
                        await [|MethodAsync|](x: 5);
                    }
                    Task MethodAsync(int x, bool y = default, CancellationToken c = default) => Task.CompletedTask;
                }

                """;
            string fixedCode = """
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    async void M(CancellationToken ct)
                    {
                        await MethodAsync(x: 5, c: ct);
                    }
                    Task MethodAsync(int x, bool y = default, CancellationToken c = default) => Task.CompletedTask;
                }

                """;
            await VerifyCS.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CS_Diagnostic_Default_WithAncestorAliasAndNamedParametersAsync()
        {
            string originalCode = """
                using System.Threading;
                using System.Threading.Tasks;
                using TokenAlias = System.Threading.CancellationToken;
                class C
                {
                    async void M(TokenAlias ct)
                    {
                        await [|MethodAsync|](x: 5);
                    }
                    Task MethodAsync(int x, bool y = default, CancellationToken c = default) => Task.CompletedTask;
                }

                """;
            string fixedCode = """
                using System.Threading;
                using System.Threading.Tasks;
                using TokenAlias = System.Threading.CancellationToken;
                class C
                {
                    async void M(TokenAlias ct)
                    {
                        await MethodAsync(x: 5, c: ct);
                    }
                    Task MethodAsync(int x, bool y = default, CancellationToken c = default) => Task.CompletedTask;
                }

                """;
            await VerifyCS.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CS_Diagnostic_Default_WithMethodArgumentAliasAndNamedParametersAsync()
        {
            string originalCode = """
                using System.Threading;
                using System.Threading.Tasks;
                using TokenAlias = System.Threading.CancellationToken;
                class C
                {
                    async void M(CancellationToken ct)
                    {
                        await [|MethodAsync|](x: 5);
                    }
                    Task MethodAsync(int x, bool y = default, TokenAlias c = default) => Task.CompletedTask;
                }

                """;
            string fixedCode = """
                using System.Threading;
                using System.Threading.Tasks;
                using TokenAlias = System.Threading.CancellationToken;
                class C
                {
                    async void M(CancellationToken ct)
                    {
                        await MethodAsync(x: 5, c: ct);
                    }
                    Task MethodAsync(int x, bool y = default, TokenAlias c = default) => Task.CompletedTask;
                }

                """;
            await VerifyCS.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CS_Diagnostic_Default_WithNamedParametersUnorderedAsync()
        {
            string originalCode = """
                using System.Threading;
                class C
                {
                    int M(CancellationToken ct)
                    {
                        return [|MyMethod|](z: "Hello world", x: 5, y: true);
                    }
                    int MyMethod(int x, bool y = default, string z = "", CancellationToken c = default) => 1;
                }

                """;
            // Notice the parameters do NOT get reordered to their official position
            string fixedCode = """
                using System.Threading;
                class C
                {
                    int M(CancellationToken ct)
                    {
                        return MyMethod(z: "Hello world", x: 5, y: true, c: ct);
                    }
                    int MyMethod(int x, bool y = default, string z = "", CancellationToken c = default) => 1;
                }

                """;
            await VerifyCS.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CS_Diagnostic_WithLockAsync()
        {
            string originalCode = """
                using System.Threading;
                class C
                {
                    private readonly object lockingObject = new object();
                    int M (CancellationToken ct)
                    {
                        int x;
                        lock (lockingObject)
                        {
                            x = [|MyMethod|](5);
                        }
                        return x;
                    }
                    int MyMethod(int x, CancellationToken c = default) => 1;
                }

                """;
            string fixedCode = """
                using System.Threading;
                class C
                {
                    private readonly object lockingObject = new object();
                    int M (CancellationToken ct)
                    {
                        int x;
                        lock (lockingObject)
                        {
                            x = MyMethod(5, ct);
                        }
                        return x;
                    }
                    int MyMethod(int x, CancellationToken c = default) => 1;
                }

                """;
            await VerifyCS.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CS_Diagnostic_DereferencePossibleNullReferenceAsync()
        {
            string originalCode = """
                #nullable enable
                using System.Threading;
                class C
                {
                    O? PossiblyNull()
                    {
                        return null;
                    }
                    void M(CancellationToken ct)
                    {
                        O? o = PossiblyNull();
                        o?.[|MyMethod|]();
                    }
                }
                class O
                {
                    public int MyMethod(CancellationToken c = default) => 1;
                }

                """;
            string fixedCode = """
                #nullable enable
                using System.Threading;
                class C
                {
                    O? PossiblyNull()
                    {
                        return null;
                    }
                    void M(CancellationToken ct)
                    {
                        O? o = PossiblyNull();
                        o?.MyMethod(ct);
                    }
                }
                class O
                {
                    public int MyMethod(CancellationToken c = default) => 1;
                }

                """;
            // Nullability is available in C# 8.0+
            await CS8VerifyCodeFixAsync(originalCode, fixedCode);
        }

        [TestMethod]
        public async Task CS_Diagnostic_WithTriviaAsync()
        {
            string originalCode = """
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    async void M(CancellationToken ct)
                    {
                        await /* Prefix1 */ [|MethodDefaultAsync|]() /* Suffix1 */;
                        await /* Prefix2 */ [|MethodOverloadAsync|]() /* Suffix2 */;
                        await /* Prefix3 */ [|MethodOverloadWithArgumentsAsync|](5 /*ArgumentComment0 */) /* Suffix3 */;
                        /* Prefix4 */ [|MethodDefault|]() /* Suffix4 */;
                        /* Prefix5 */ [|MethodOverload|]() /* Suffix5 */;
                        /* Prefix6 */ [|MethodDefaultWithArguments|](5 /* ArgumentComment1 */) /* Suffix6 */;
                        /* Prefix7 */ [|MethodOverloadWithArguments|](5 /* ArgumentComment2 */) /* Suffix7 */;
                        /* Prefix8 */ MethodOverloadWithArguments(x: /*ArgumentComment3 */ 5 /* ArgumentComment4 */, ct) /* Suffix8 */;

                    }
                    Task MethodDefaultAsync(CancellationToken c = default) => Task.CompletedTask;
                    Task MethodOverloadAsync() => Task.CompletedTask;
                    Task MethodOverloadAsync(CancellationToken c) => Task.CompletedTask;
                    Task MethodOverloadWithArgumentsAsync(int x) => Task.CompletedTask;
                    Task MethodOverloadWithArgumentsAsync(int x, CancellationToken c) => Task.CompletedTask;
                    void MethodDefault(CancellationToken c = default) {}
                    void MethodOverload() {}
                    void MethodOverload(CancellationToken c) {}
                    void MethodDefaultWithArguments(int x, CancellationToken c = default) {}
                    void MethodOverloadWithArguments(int x) {}
                    void MethodOverloadWithArguments(int x, CancellationToken c) {}
                }

                """;
            string fixedCode = """
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    async void M(CancellationToken ct)
                    {
                        await /* Prefix1 */ MethodDefaultAsync(ct) /* Suffix1 */;
                        await /* Prefix2 */ MethodOverloadAsync(ct) /* Suffix2 */;
                        await /* Prefix3 */ MethodOverloadWithArgumentsAsync(5 /*ArgumentComment0 */, ct) /* Suffix3 */;
                        /* Prefix4 */ MethodDefault(ct) /* Suffix4 */;
                        /* Prefix5 */ MethodOverload(ct) /* Suffix5 */;
                        /* Prefix6 */ MethodDefaultWithArguments(5 /* ArgumentComment1 */, ct) /* Suffix6 */;
                        /* Prefix7 */ MethodOverloadWithArguments(5 /* ArgumentComment2 */, ct) /* Suffix7 */;
                        /* Prefix8 */ MethodOverloadWithArguments(x: /*ArgumentComment3 */ 5 /* ArgumentComment4 */, ct) /* Suffix8 */;

                    }
                    Task MethodDefaultAsync(CancellationToken c = default) => Task.CompletedTask;
                    Task MethodOverloadAsync() => Task.CompletedTask;
                    Task MethodOverloadAsync(CancellationToken c) => Task.CompletedTask;
                    Task MethodOverloadWithArgumentsAsync(int x) => Task.CompletedTask;
                    Task MethodOverloadWithArgumentsAsync(int x, CancellationToken c) => Task.CompletedTask;
                    void MethodDefault(CancellationToken c = default) {}
                    void MethodOverload() {}
                    void MethodOverload(CancellationToken c) {}
                    void MethodDefaultWithArguments(int x, CancellationToken c = default) {}
                    void MethodOverloadWithArguments(int x) {}
                    void MethodOverloadWithArguments(int x, CancellationToken c) {}
                }

                """;
            await VerifyCS.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        [WorkItem(3786, "https://github.com/dotnet/roslyn-analyzers/issues/3786")]
        public async Task CS_Diagnostic_MultiNesting_TopMethodAsync()
        {
            string originalCode = """
                using System;
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    private readonly object lockingObject = new object();
                    public void TopMethod(CancellationToken c)
                    {
                        void LocalMethod()
                        {
                            bool b = false;
                            lock (lockingObject)
                            {
                                [|TokenMethod|]();
                            }
                        }
                    }
                    void TokenMethod(CancellationToken ct = default) {}
                }

                """;
            string fixedCode = """
                using System;
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    private readonly object lockingObject = new object();
                    public void TopMethod(CancellationToken c)
                    {
                        void LocalMethod()
                        {
                            bool b = false;
                            lock (lockingObject)
                            {
                                TokenMethod(c);
                            }
                        }
                    }
                    void TokenMethod(CancellationToken ct = default) {}
                }

                """;
            await VerifyCS.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        [WorkItem(3786, "https://github.com/dotnet/roslyn-analyzers/issues/3786")]
        public async Task CS_Diagnostic_MultiNesting_LocalMethodAsync()
        {
            string originalCode = """
                using System;
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    private readonly object lockingObject = new object();
                    public void TopMethod()
                    {
                        void LocalMethod(CancellationToken c)
                        {
                            bool b = false;
                            lock (lockingObject)
                            {
                                [|TokenMethod|]();
                            }
                        }
                    }
                    void TokenMethod(CancellationToken ct = default) {}
                }

                """;
            string fixedCode = """
                using System;
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    private readonly object lockingObject = new object();
                    public void TopMethod()
                    {
                        void LocalMethod(CancellationToken c)
                        {
                            bool b = false;
                            lock (lockingObject)
                            {
                                TokenMethod(c);
                            }
                        }
                    }
                    void TokenMethod(CancellationToken ct = default) {}
                }

                """;
            await VerifyCS.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        [WorkItem(3786, "https://github.com/dotnet/roslyn-analyzers/issues/3786")]
        public async Task CS_Diagnostic_LocalMethod_InsideOf_StaticLocalMethodPassingTokenAsync()
        {
            // Local static functions are available in C# >= 8.0
            string originalCode = """
                using System;
                using System.Threading;
                class C
                {
                    public static void MyMethod(int i, CancellationToken c = default) {}
                    public void M(CancellationToken c)
                    {
                        LocalStaticMethod(c);
                        static void LocalStaticMethod(CancellationToken ct)
                        {
                            LocalMethod();
                            void LocalMethod()
                            {
                                [|MyMethod|](5);
                            }
                        }
                    }
                }

                """;
            string fixedCode = """
                using System;
                using System.Threading;
                class C
                {
                    public static void MyMethod(int i, CancellationToken c = default) {}
                    public void M(CancellationToken c)
                    {
                        LocalStaticMethod(c);
                        static void LocalStaticMethod(CancellationToken ct)
                        {
                            LocalMethod();
                            void LocalMethod()
                            {
                                MyMethod(5, ct);
                            }
                        }
                    }
                }

                """;
            await CS8VerifyCodeFixAsync(originalCode, fixedCode);
        }

        [TestMethod]
        [WorkItem(4870, "https://github.com/dotnet/roslyn-analyzers/issues/4870")]
        public async Task CS_Diagnostic_GenericTypeParamOnInstanceMethodAsync()
        {
            string originalCode = """
                using System;
                using System.Threading;
                using System.Threading.Tasks;
                public class SqlDataReader
                {
                    public Task<T> GetFieldValueAsync<T>(int i, CancellationToken c = default) => Task.FromResult(default(T));
                }
                class C
                {
                    public async Task<Guid> M(SqlDataReader r, CancellationToken c)
                    {
                        return await [|r.GetFieldValueAsync<Guid>|](0);
                    }
                }

                """;
            string fixedCode = """
                using System;
                using System.Threading;
                using System.Threading.Tasks;
                public class SqlDataReader
                {
                    public Task<T> GetFieldValueAsync<T>(int i, CancellationToken c = default) => Task.FromResult(default(T));
                }
                class C
                {
                    public async Task<Guid> M(SqlDataReader r, CancellationToken c)
                    {
                        return await r.GetFieldValueAsync<Guid>(0, c);
                    }
                }

                """;
            await CS8VerifyCodeFixAsync(originalCode, fixedCode);
        }

        [TestMethod]
        [WorkItem(4870, "https://github.com/dotnet/roslyn-analyzers/issues/4870")]
        public async Task CS_Diagnostic_GenericTypeParamOnStaticMethodAsync()
        {
            string originalCode = """
                using System;
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    public static Task<T> GetFieldValueAsync<T>(int i, CancellationToken c = default) => Task.FromResult(default(T));
                    public async Task<Guid> M(CancellationToken c)
                    {
                        return await [|GetFieldValueAsync<Guid>|](0);
                    }
                }

                """;
            string fixedCode = """
                using System;
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    public static Task<T> GetFieldValueAsync<T>(int i, CancellationToken c = default) => Task.FromResult(default(T));
                    public async Task<Guid> M(CancellationToken c)
                    {
                        return await GetFieldValueAsync<Guid>(0, c);
                    }
                }

                """;
            await CS8VerifyCodeFixAsync(originalCode, fixedCode);
        }

        [TestMethod]
        [WorkItem(4870, "https://github.com/dotnet/roslyn-analyzers/issues/4870")]
        public async Task CS_Diagnostic_NullCoalescedDelegatesAsync()
        {
            string originalCode = """
                using System;
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    delegate Task F(CancellationToken c = default);
                    static Task DoF(CancellationToken c = default) => Task.CompletedTask;
                    public async Task M(CancellationToken c)
                    {
                        F f1 = null;
                        F f2 = DoF;
                        await [|(f1 ?? f2)|]();
                    }
                }

                """;
            string fixedCode = """
                using System;
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    delegate Task F(CancellationToken c = default);
                    static Task DoF(CancellationToken c = default) => Task.CompletedTask;
                    public async Task M(CancellationToken c)
                    {
                        F f1 = null;
                        F f2 = DoF;
                        await [|(f1 ?? f2)|](c);
                    }
                }

                """;
            await CS8VerifyCodeFixAsync(originalCode, fixedCode);
        }

        [TestMethod]
        [WorkItem(4870, "https://github.com/dotnet/roslyn-analyzers/issues/4870")]
        public async Task CS_Diagnostic_NullCoalescedDelegatesWithInvokeAsync()
        {
            string originalCode = """
                using System;
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    delegate Task F(CancellationToken c = default);
                    static Task DoF(CancellationToken c = default) => Task.CompletedTask;
                    public async Task M(CancellationToken c)
                    {
                        F f1 = null;
                        F f2 = DoF;
                        await [|(f1 ?? f2).Invoke|]();
                    }
                }

                """;
            string fixedCode = """
                using System;
                using System.Threading;
                using System.Threading.Tasks;
                class C
                {
                    delegate Task F(CancellationToken c = default);
                    static Task DoF(CancellationToken c = default) => Task.CompletedTask;
                    public async Task M(CancellationToken c)
                    {
                        F f1 = null;
                        F f2 = DoF;
                        await (f1 ?? f2).Invoke(c);
                    }
                }

                """;
            await CS8VerifyCodeFixAsync(originalCode, fixedCode);
        }

        [TestMethod]
        [WorkItem(4985, "https://github.com/dotnet/roslyn-analyzers/issues/4985")]
        public async Task CS_Diagnostic_ReturnTypeIsConvertableAsync()
        {
            // Local static functions are available in C# >= 8.0
            string originalCode = """
                using System;
                using System.Threading;
                using System.Threading.Tasks;

                class P
                {
                    static void M1(string s, CancellationToken cancellationToken)
                    {
                        long result = [|M2|](s);
                    }

                    static long M2(string s) { throw new NotImplementedException(); }

                    static int M2(string s, CancellationToken cancellationToken) { throw new NotImplementedException(); }
                }
                """;
            string fixedCode = """
                using System;
                using System.Threading;
                using System.Threading.Tasks;

                class P
                {
                    static void M1(string s, CancellationToken cancellationToken)
                    {
                        long result = M2(s, cancellationToken);
                    }

                    static long M2(string s) { throw new NotImplementedException(); }

                    static int M2(string s, CancellationToken cancellationToken) { throw new NotImplementedException(); }
                }
                """;
            await VerifyCS.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        [WorkItem(4985, "https://github.com/dotnet/roslyn-analyzers/issues/4985")]
        public async Task CS_SpecialCaseTaskLikeReturnTypesAsync()
        {
            // Local static functions are available in C# >= 8.0
            string originalCode = """
                using System;
                using System.Threading;
                using System.Threading.Tasks;

                class P
                {
                    static async Task M1Async(string s, CancellationToken cancellationToken)
                    {
                        int result = await [|M2|](s); // CA2016
                    }

                    static Task<int> M2(string s) { throw new NotImplementedException(); }

                    static ValueTask<int> M2(string s, CancellationToken cancellationToken) { throw new NotImplementedException(); }
                }
                """;
            string fixedCode = """
                using System;
                using System.Threading;
                using System.Threading.Tasks;

                class P
                {
                    static async Task M1Async(string s, CancellationToken cancellationToken)
                    {
                        int result = await M2(s, cancellationToken); // CA2016
                    }

                    static Task<int> M2(string s) { throw new NotImplementedException(); }

                    static ValueTask<int> M2(string s, CancellationToken cancellationToken) { throw new NotImplementedException(); }
                }
                """;
            await VerifyCS.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        [WorkItem(4842, "https://github.com/dotnet/roslyn-analyzers/issues/4842")]
        public async Task CS_ParamsArrayAsync()
        {
            string originalCode = """
                using System;
                using System.Threading;
                using System.Threading.Tasks;

                public class C{
                  public ValueTask<object> FindAsync(params object[] keyValues) => throw new NotImplementedException();
                  public ValueTask<object> FindAsync(object[] keyValues, CancellationToken cancellationToken) => throw new NotImplementedException();
                }

                public class B {
                    async Task M(string[] args, CancellationToken token)
                    {
                        var c = new C();
                        var result = await [|c.FindAsync|](5);
                    }
                }
                """;
            string fixedCode = """
                using System;
                using System.Threading;
                using System.Threading.Tasks;

                public class C{
                  public ValueTask<object> FindAsync(params object[] keyValues) => throw new NotImplementedException();
                  public ValueTask<object> FindAsync(object[] keyValues, CancellationToken cancellationToken) => throw new NotImplementedException();
                }

                public class B {
                    async Task M(string[] args, CancellationToken token)
                    {
                        var c = new C();
                        var result = await c.FindAsync(new object[] { 5 }, cancellationToken: token);
                    }
                }
                """;
            await VerifyCS.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        #endregion

        #region No Diagnostic - VB

        [TestMethod]
        public async Task VB_NoDiagnostic_NoParentToken_AsyncNoTokenAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System.Threading
                Imports System.Threading.Tasks
                Class C
                    Private Async Sub M()
                        Await MethodAsync()
                    End Sub
                    Private Function MethodAsync() As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task VB_NoDiagnostic_NoParentToken_SyncNoTokenAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""
                Class C
                    Private Sub M()
                        MyMethod()
                    End Sub
                    Private Sub MyMethod()
                    End Sub
                End Class

                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task VB_NoDiagnostic_NoParentToken_TokenDefaultAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System.Threading
                Imports System.Threading.Tasks
                Class C
                    Private Async Sub M()
                        Await MethodAsync()
                    End Sub
                    Private Function MethodAsync(ByVal Optional c As CancellationToken = Nothing) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task VB_NoDiagnostic_NoTokenAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System.Threading
                Imports System.Threading.Tasks
                Class C
                    Private Async Sub M(ByVal ct As CancellationToken)
                        Await MethodAsync()
                    End Sub
                    Private Function MethodAsync() As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task VB_NoDiagnostic_OverloadArgumentsDontMatchAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System.Threading
                Imports System.Threading.Tasks
                Class C
                    Private Async Sub M(ByVal ct As CancellationToken)
                        Await MethodAsync(5, "Hello, world")
                    End Sub
                    Private Function MethodAsync(ByVal i As Integer, ByVal s As String) As Task
                        Return Task.CompletedTask
                    End Function
                    Private Function MethodAsync(ByVal i As Integer, ByVal ct As CancellationToken) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task VB_NoDiagnostic_Overload_AlreadyPassingTokenAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System.Threading
                Imports System.Threading.Tasks
                Class C
                    Private Async Sub M(ByVal ct As CancellationToken)
                        Await MethodAsync(ct)
                    End Sub
                    Private Function MethodAsync() As Task
                        Return Task.CompletedTask
                    End Function
                    Private Function MethodAsync(ByVal c As CancellationToken) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task VB_NoDiagnostic_Default_AlreadyPassingTokenAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System.Threading
                Class C
                    Private Sub M(ByVal ct As CancellationToken)
                        Method(ct)
                    End Sub
                    Private Sub Method(ByVal Optional c As CancellationToken = Nothing)
                    End Sub
                End Class

                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task VB_NoDiagnostic_PassingTokenFromSourceAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System.Threading
                Imports System.Threading.Tasks
                Class C
                    Private Async Sub M(ByVal ct As CancellationToken)
                        Dim cts As CancellationTokenSource = New CancellationTokenSource()
                        Await MethodAsync(cts.Token)
                    End Sub
                    Private Function MethodAsync() As Task
                        Return Task.CompletedTask
                    End Function
                    Private Function MethodAsync(ByVal c As CancellationToken) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """, TestContext.CancellationToken);
        }

        // There is no default keyword in VB, must use Nothing instead.
        // The following test method covers the two cases for: `default` and `default(CancellationToken)`
        [TestMethod]
        public async Task VB_NoDiagnostic_PassingExplicitNothingAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System.Threading
                Imports System.Threading.Tasks
                Class C
                    Private Async Sub M(ByVal ct As CancellationToken)
                        Await MethodAsync(Nothing)
                    End Sub
                    Private Function MethodAsync() As Task
                        Return Task.CompletedTask
                    End Function
                    Private Function MethodAsync(ByVal c As CancellationToken) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task VB_NoDiagnostic_PassingExplicitCancellationTokenNoneAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System.Threading
                Imports System.Threading.Tasks
                Class C
                    Private Async Sub M(ByVal ct As CancellationToken)
                        Await MethodAsync(CancellationToken.None)
                    End Sub
                    Private Function MethodAsync() As Task
                        Return Task.CompletedTask
                    End Function
                    Private Function MethodAsync(ByVal c As CancellationToken) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task VB_NoDiagnostic_OverloadTokenNotLastParameterAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System.Threading
                Imports System.Threading.Tasks
                Class C
                    Private Async Sub M(ByVal ct As CancellationToken)
                        Await MethodAsync()
                    End Sub
                    Private Function MethodAsync() As Task
                        Return Task.CompletedTask
                    End Function
                    Private Function MethodAsync(ByVal x As Integer, ByVal ct As CancellationToken, ByVal s As String) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task VB_NoDiagnostic_OverloadWithMultipleTokensAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System.Threading
                Imports System.Threading.Tasks
                Class C
                    Private Async Sub M(ByVal ct As CancellationToken)
                        Await MethodAsync()
                    End Sub
                    Private Function MethodAsync() As Task
                        Return Task.CompletedTask
                    End Function
                    Private Function MethodAsync(ByVal c1 As CancellationToken, ByVal ct2 As CancellationToken) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task VB_NoDiagnostic_OverloadWithMultipleTokensSeparatedAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System.Threading
                Imports System.Threading.Tasks
                Class C
                    Private Async Sub M(ByVal ct As CancellationToken)
                        Await MethodAsync()
                    End Sub
                    Private Function MethodAsync() As Task
                        Return Task.CompletedTask
                    End Function
                    Private Function MethodAsync(ByVal x As Integer, ByVal c1 As CancellationToken, ByVal s As String, ByVal ct2 As CancellationToken) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task VB_NoDiagnostic_NamedTokenUnorderedAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System.Threading
                Imports System.Threading.Tasks
                Class C
                    Private Async Sub M(ByVal ct As CancellationToken)
                        Await MethodAsync(s:="Hello, world", c:=CancellationToken.None, x:=5)
                    End Sub
                    Private Function MethodAsync(ByVal x As Integer, ByVal s As String, ByVal c As CancellationToken) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task VB_NoDiagnostic_Overload_NamedTokenUnorderedAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System.Threading
                Imports System.Threading.Tasks
                Class C
                    Private Async Sub M(ByVal ct As CancellationToken)
                        Await MethodAsync(s:="Hello, world", c:=CancellationToken.None, x:=5)
                    End Sub
                    Private Function MethodAsync(ByVal x As Integer, ByVal s As String) As Task
                        Return Task.CompletedTask
                    End Function
                    Private Function MethodAsync(ByVal x As Integer, ByVal s As String, ByVal c As CancellationToken) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task VB_NoDiagnostic_CancellationTokenSource_ParamsUsedAsync()
        {
            /*
            CancellationTokenSource has 3 different overloads that take CancellationToken arguments.
            We should detect if a ct is passed and not offer a diagnostic, because it's considered one of the `params`.

            public class CancellationTokenSource : IDisposable
            {
                public static CancellationTokenSource CreateLinkedTokenSource(CancellationToken token);
                public static CancellationTokenSource CreateLinkedTokenSource(CancellationToken token1, CancellationToken token2);
                public static CancellationTokenSource CreateLinkedTokenSource(params CancellationToken[] tokens);
            }

            Note: Unlinke C#, in VB the invocation for a static method does not include the type and the dot.
            */
            string originalCode = """
                Imports System.Threading
                Class C
                    Private Sub M(ByVal ct As CancellationToken)
                        Dim cts As CancellationTokenSource = CancellationTokenSource.CreateLinkedTokenSource(ct)
                    End Sub
                End Class

                """;
            await VB16VerifyAnalyzerAsync(originalCode);
        }

        [TestMethod]
        public async Task VB_NoDiagnostic_ExtensionMethodTakesTokenAsync()
        {
            // The extension method is in another class, make sure the object mc is not substituted with the static class name
            string originalCode = """
                Imports System
                Imports System.Threading
                Imports System.Runtime.CompilerServices
                Class C
                    Public Sub M(ByVal ct As CancellationToken)
                        Dim mc As [MyClass] = New [MyClass]()
                        mc.MyMethod()
                    End Sub
                End Class
                Public Class [MyClass]
                    Public Sub MyMethod()
                    End Sub
                End Class
                Module Extensions
                    <Extension()>
                    Sub MyMethod(ByVal mc As [MyClass], ByVal c As CancellationToken)
                    End Sub
                End Module

                """;
            await VB16VerifyAnalyzerAsync(originalCode);
        }

        [TestMethod]
        [WorkItem(3786, "https://github.com/dotnet/roslyn-analyzers/issues/3786")]
        public async Task VB_NoDiagnostic_LambdaAndExtensionMethod_NoTokenInLambdaAsync()
        {
            // Only for local methods will we look for the ct in the top-most ancestor
            // For anonymous methods we will only look in the immediate ancestor
            string originalCode = """
                Imports System
                Imports System.Threading
                Imports System.Runtime.CompilerServices

                Module Extensions
                    <Extension()>
                    Sub Extension(ByVal b As Boolean, ByVal action As Action(Of Integer))
                    End Sub

                    <Extension()>
                    Sub MyMethod(ByVal i As Integer, ByVal Optional c As CancellationToken = Nothing)
                    End Sub
                End Module

                Class C
                    Public Sub M(ByVal ct As CancellationToken)
                        Dim b As Boolean = False
                        b.Extension(Sub(j)
                                        j.MyMethod()
                                    End Sub)
                    End Sub
                End Class

                """;
            await VerifyVB.VerifyAnalyzerAsync(originalCode, TestContext.CancellationToken);
        }

        [TestMethod]
        [WorkItem(3786, "https://github.com/dotnet/roslyn-analyzers/issues/3786")]
        public async Task VB_NoDiagnostic_AnonymousDelegateAndExtensionMethod_NoTokenInAnonymousDelegateAsync()
        {
            // Only for local methods will we look for the ct in the top-most ancestor
            // For anonymous methods we will only look in the immediate ancestor
            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System
                Imports System.Threading
                Imports System.Runtime.CompilerServices
                Module Extensions
                    Public Delegate Sub MyDelegate(ByVal i As Integer)
                    <Extension()>
                    Sub Extension(ByVal b As Boolean, ByVal d As MyDelegate)
                    End Sub
                    <Extension()>
                    Sub MyMethod(ByVal i As Integer, ByVal Optional c As CancellationToken = Nothing)
                    End Sub
                End Module
                Class C
                    Public Sub M(ByVal ct As CancellationToken)
                        Dim b As Boolean = False
                        b.Extension(Sub(ByVal j As Integer)
                                        j.MyMethod()
                                    End Sub)
                    End Sub
                End Class

                """, TestContext.CancellationToken);
        }

        [TestMethod]
        [WorkItem(4985, "https://github.com/dotnet/roslyn-analyzers/issues/4985")]
        public async Task VB_NoDiagnostic_ReturnTypesDifferAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System
                Imports System.Threading
                Imports System.Threading.Tasks

                Module Program
                    Sub M1(s As String, cancellationToken As CancellationToken)
                        Dim result = M2(s)
                    End Sub

                    Function M2(s As String) As Task
                        Throw New NotImplementedException
                    End Function

                    Function M2(s As String, cancellationToken As CancellationToken) As Integer
                        Throw New NotImplementedException
                    End Function
                End Module
                """, TestContext.CancellationToken);
        }

        #endregion

        #region Diagnostics with no fix = VB

        [TestMethod]
        public async Task VB_AnalyzerOnlyDiagnostic_OverloadWithNamedParametersUnorderedAsync()
        {
            // This is a special case that will get a diagnostic but will not get a fix
            // because the fixer does not currently have a way to know the overload's ct parameter name
            // VB arguments get reordered in their official parameter order, so we could add the ct argument at the end
            // and VB would compile successfully (CA8323 would not be thrown), but that would require separate VB
            // handling in the fixer, so instead, the C# and VB behavior will remain the same
            string originalCode = """
                Imports System.Threading
                Imports System.Threading.Tasks
                Class C
                    Private Function M(ByVal ct As CancellationToken) As Task
                        Return [|MethodAsync|](z:="Hello world", x:=5, y:=true)
                    End Function
                    Private Function MethodAsync(ByVal x As Integer, ByVal Optional y As Boolean = false, ByVal Optional z As String = "") As Task
                        Return Task.CompletedTask
                    End Function
                    Private Function MethodAsync(ByVal x As Integer, ByVal Optional y As Boolean = false, ByVal Optional z As String = "", ByVal Optional c As CancellationToken = Nothing) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """;
            await VerifyVB.VerifyAnalyzerAsync(originalCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task VB_AnalyzerOnlyDiagnostic_CancellationTokenSource_ParamsEmptyAsync()
        {
            /*
            CancellationTokenSource has 3 different overloads that take CancellationToken arguments.
            When no ct is passed, because the overload that takes one instance is not setting a default value, then the analyzer considers it the `params`.
            No fix provided.

            public class CancellationTokenSource : IDisposable
            {
                public static CancellationTokenSource CreateLinkedTokenSource(CancellationToken token);
                public static CancellationTokenSource CreateLinkedTokenSource(CancellationToken token1, CancellationToken token2);
                public static CancellationTokenSource CreateLinkedTokenSource(params CancellationToken[] tokens);
            }

            Note: Unlinke C#, in VB the invocation for a static method does not include the type and the dot.
            */
            string originalCode = """
                Imports System.Threading
                Class C
                    Private Sub M(ByVal ct As CancellationToken)
                        Dim cts As CancellationTokenSource = CancellationTokenSource.[|CreateLinkedTokenSource|]()
                    End Sub
                End Class

                """;
            await VB16VerifyAnalyzerAsync(originalCode);
        }

        #endregion

        #region Diagnostics with fix = VB

        [TestMethod]
        public async Task VB_Diagnostic_Class_TokenDefaultAsync()
        {
            string originalCode = """
                Imports System.Threading
                Class C
                    Private Sub M(ByVal ct As CancellationToken)
                        [|MyMethod|]()
                    End Sub
                    Private Function MyMethod(ByVal Optional c As CancellationToken = Nothing) As Integer
                        Return 1
                    End Function
                End Class

                """;
            string fixedCode = """
                Imports System.Threading
                Class C
                    Private Sub M(ByVal ct As CancellationToken)
                        MyMethod(ct)
                    End Sub
                    Private Function MyMethod(ByVal Optional c As CancellationToken = Nothing) As Integer
                        Return 1
                    End Function
                End Class

                """;
            await VerifyVB.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task VB_Diagnostic_Class_TokenDefault_WithConfigureAwaitAsync()
        {
            string originalCode = """
                Imports System.Threading
                Imports System.Threading.Tasks
                Class C
                    Private Async Sub M(ByVal ct As CancellationToken)
                        Await [|MethodAsync|]().ConfigureAwait(False)
                    End Sub
                    Private Function MethodAsync(ByVal Optional c As CancellationToken = Nothing) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """;
            string fixedCode = """
                Imports System.Threading
                Imports System.Threading.Tasks
                Class C
                    Private Async Sub M(ByVal ct As CancellationToken)
                        Await MethodAsync(ct).ConfigureAwait(False)
                    End Sub
                    Private Function MethodAsync(ByVal Optional c As CancellationToken = Nothing) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """;
            await VerifyVB.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task VB_Diagnostic_NoAwaitAsync()
        {
            string originalCode = """
                Imports System.Threading
                Imports System.Threading.Tasks
                Class C
                    Private Sub M(ByVal ct As CancellationToken)
                        [|MethodAsync|]()
                    End Sub
                    Private Function MethodAsync(ByVal Optional c As CancellationToken = Nothing) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """;
            string fixedCode = """
                Imports System.Threading
                Imports System.Threading.Tasks
                Class C
                    Private Sub M(ByVal ct As CancellationToken)
                        MethodAsync(ct)
                    End Sub
                    Private Function MethodAsync(ByVal Optional c As CancellationToken = Nothing) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """;
            await VerifyVB.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task VB_Diagnostic_SaveTaskAsync()
        {
            string originalCode = """
                Imports System.Threading
                Imports System.Threading.Tasks

                Class C
                    Private Sub M(ByVal ct As CancellationToken)
                        Dim t As Task = [|MethodAsync|]()
                    End Sub
                    Private Function MethodAsync(ByVal Optional c As CancellationToken = Nothing) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """;
            string fixedCode = """
                Imports System.Threading
                Imports System.Threading.Tasks

                Class C
                    Private Sub M(ByVal ct As CancellationToken)
                        Dim t As Task = MethodAsync(ct)
                    End Sub
                    Private Function MethodAsync(ByVal Optional c As CancellationToken = Nothing) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """;
            await VerifyVB.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task VB_Diagnostic_ClassStaticMethod_TokenDefaultAsync()
        {
            string originalCode = """
                Imports System.Threading
                Imports System.Threading.Tasks
                Class C
                    Private Async Sub M(ByVal ct As CancellationToken)
                        Await [|MethodAsync|]()
                    End Sub
                    Private Shared Function MethodAsync(ByVal Optional c As CancellationToken = Nothing) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """;
            string fixedCode = """
                Imports System.Threading
                Imports System.Threading.Tasks
                Class C
                    Private Async Sub M(ByVal ct As CancellationToken)
                        Await MethodAsync(ct)
                    End Sub
                    Private Shared Function MethodAsync(ByVal Optional c As CancellationToken = Nothing) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """;
            await VerifyVB.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task VB_Diagnostic_ClassStaticMethod_TokenDefault_WithConfigureAwaitAsync()
        {
            string originalCode = """
                Imports System.Threading
                Imports System.Threading.Tasks
                Class C
                    Private Async Sub M(ByVal ct As CancellationToken)
                        Await [|MethodAsync|]().ConfigureAwait(False)
                    End Sub
                    Private Shared Function MethodAsync(ByVal Optional c As CancellationToken = Nothing) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """;
            string fixedCode = """
                Imports System.Threading
                Imports System.Threading.Tasks
                Class C
                    Private Async Sub M(ByVal ct As CancellationToken)
                        Await MethodAsync(ct).ConfigureAwait(False)
                    End Sub
                    Private Shared Function MethodAsync(ByVal Optional c As CancellationToken = Nothing) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """;
            await VerifyVB.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task VB_Diagnostic_OtherClass_TokenDefaultAsync()
        {
            string originalCode = """
                Imports System.Threading
                Class C
                    Private Sub M(ByVal ct As CancellationToken)
                        Dim o As O = New O()
                        o.[|MyMethod|]()
                    End Sub
                End Class
                Class O
                    Public Function MyMethod(ByVal Optional c As CancellationToken = Nothing) As Integer
                        Return 1
                    End Function
                End Class

                """;
            string fixedCode = """
                Imports System.Threading
                Class C
                    Private Sub M(ByVal ct As CancellationToken)
                        Dim o As O = New O()
                        o.MyMethod(ct)
                    End Sub
                End Class
                Class O
                    Public Function MyMethod(ByVal Optional c As CancellationToken = Nothing) As Integer
                        Return 1
                    End Function
                End Class

                """;
            await VerifyVB.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task VB_Diagnostic_OtherClass_TokenDefault_WithConfigureAwaitAsync()
        {
            string originalCode = """
                Imports System.Threading
                Imports System.Threading.Tasks
                Class C
                    Private Async Sub M(ByVal ct As CancellationToken)
                        Dim o As O = New O()
                        Await o.[|MethodAsync|]().ConfigureAwait(True)
                    End Sub
                End Class
                Class O
                    Public Function MethodAsync() As Task
                        Return Task.CompletedTask
                    End Function
                    Public Function MethodAsync(ByVal c As CancellationToken) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """;
            string fixedCode = """
                Imports System.Threading
                Imports System.Threading.Tasks
                Class C
                    Private Async Sub M(ByVal ct As CancellationToken)
                        Dim o As O = New O()
                        Await o.MethodAsync(ct).ConfigureAwait(True)
                    End Sub
                End Class
                Class O
                    Public Function MethodAsync() As Task
                        Return Task.CompletedTask
                    End Function
                    Public Function MethodAsync(ByVal c As CancellationToken) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """;
            await VerifyVB.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task VB_Diagnostic_OtherClassStaticMethod_TokenDefaultAsync()
        {
            string originalCode = """
                Imports System.Threading
                Imports System.Threading.Tasks
                Class C
                    Private Async Sub M(ByVal ct As CancellationToken)
                        Await O.[|MethodAsync|]()
                    End Sub
                End Class
                Class O
                    Public Shared Function MethodAsync(ByVal Optional c As CancellationToken = Nothing) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """;
            string fixedCode = """
                Imports System.Threading
                Imports System.Threading.Tasks
                Class C
                    Private Async Sub M(ByVal ct As CancellationToken)
                        Await O.MethodAsync(ct)
                    End Sub
                End Class
                Class O
                    Public Shared Function MethodAsync(ByVal Optional c As CancellationToken = Nothing) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """;
            await VerifyVB.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task VB_Diagnostic_OtherClassStaticMethod_TokenDefault_WithConfigureAwaitAsync()
        {
            string originalCode = """
                Imports System.Threading
                Imports System.Threading.Tasks
                Class C
                    Private Async Sub M(ByVal ct As CancellationToken)
                        Dim o As O = New O()
                        Await o.[|MethodAsync|]()
                    End Sub
                End Class
                Class O
                    Public Function MethodAsync() As Task
                        Return Task.CompletedTask
                    End Function
                    Public Function MethodAsync(ByVal c As CancellationToken) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """;
            string fixedCode = """
                Imports System.Threading
                Imports System.Threading.Tasks
                Class C
                    Private Async Sub M(ByVal ct As CancellationToken)
                        Dim o As O = New O()
                        Await o.MethodAsync(ct)
                    End Sub
                End Class
                Class O
                    Public Function MethodAsync() As Task
                        Return Task.CompletedTask
                    End Function
                    Public Function MethodAsync(ByVal c As CancellationToken) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """;
            await VerifyVB.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task VB_Diagnostic_Struct_TokenDefaultAsync()
        {
            string originalCode = """
                Imports System.Threading
                Imports System.Threading.Tasks
                Structure S
                    Private Async Sub M(ByVal ct As CancellationToken)
                        Await [|MethodAsync|]()
                    End Sub
                    Private Function MethodAsync(ByVal Optional c As CancellationToken = Nothing) As Task
                        Return Task.CompletedTask
                    End Function
                End Structure

                """;
            string fixedCode = """
                Imports System.Threading
                Imports System.Threading.Tasks
                Structure S
                    Private Async Sub M(ByVal ct As CancellationToken)
                        Await MethodAsync(ct)
                    End Sub
                    Private Function MethodAsync(ByVal Optional c As CancellationToken = Nothing) As Task
                        Return Task.CompletedTask
                    End Function
                End Structure

                """;
            await VerifyVB.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task VB_Diagnostic_Struct_TokenDefault_WithConfigureAwaitAsync()
        {
            string originalCode = """
                Imports System.Threading
                Imports System.Threading.Tasks
                Structure S
                    Private Async Sub M(ByVal ct As CancellationToken)
                        Await [|MethodAsync|]().ConfigureAwait(False)
                    End Sub
                    Private Function MethodAsync(ByVal Optional c As CancellationToken = Nothing) As Task
                        Return Task.CompletedTask
                    End Function
                End Structure

                """;
            string fixedCode = """
                Imports System.Threading
                Imports System.Threading.Tasks
                Structure S
                    Private Async Sub M(ByVal ct As CancellationToken)
                        Await MethodAsync(ct).ConfigureAwait(False)
                    End Sub
                    Private Function MethodAsync(ByVal Optional c As CancellationToken = Nothing) As Task
                        Return Task.CompletedTask
                    End Function
                End Structure

                """;
            await VerifyVB.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task VB_Diagnostic_OverloadTokenAsync()
        {
            string originalCode = """
                Imports System.Threading
                Imports System.Threading.Tasks
                Class C
                    Private Async Sub M(ByVal ct As CancellationToken)
                        Await [|MethodAsync|]()
                    End Sub
                    Private Function MethodAsync() As Task
                        Return Task.CompletedTask
                    End Function
                    Private Function MethodAsync(ByVal c As CancellationToken) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """;
            string fixedCode = """
                Imports System.Threading
                Imports System.Threading.Tasks
                Class C
                    Private Async Sub M(ByVal ct As CancellationToken)
                        Await MethodAsync(ct)
                    End Sub
                    Private Function MethodAsync() As Task
                        Return Task.CompletedTask
                    End Function
                    Private Function MethodAsync(ByVal c As CancellationToken) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """;
            await VerifyVB.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task VB_Diagnostic_OverloadToken_WithConfigureAwaitAsync()
        {
            string originalCode = """
                Imports System.Threading
                Imports System.Threading.Tasks
                Class C
                    Private Async Sub M(ByVal ct As CancellationToken)
                        Await [|MethodAsync|]()
                    End Sub
                    Private Function MethodAsync() As Task
                        Return Task.CompletedTask
                    End Function
                    Private Function MethodAsync(ByVal c As CancellationToken) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """;
            string fixedCode = """
                Imports System.Threading
                Imports System.Threading.Tasks
                Class C
                    Private Async Sub M(ByVal ct As CancellationToken)
                        Await MethodAsync(ct)
                    End Sub
                    Private Function MethodAsync() As Task
                        Return Task.CompletedTask
                    End Function
                    Private Function MethodAsync(ByVal c As CancellationToken) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """;
            await VerifyVB.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task VB_Diagnostic_OverloadTokenDefaultAsync()
        {
            string originalCode = """
                Imports System.Threading
                Imports System.Threading.Tasks
                Class C
                    Private Async Sub M(ByVal ct As CancellationToken)
                        Await [|MethodAsync|]()
                    End Sub
                    Private Function MethodAsync() As Task
                        Return Task.CompletedTask
                    End Function
                    Private Function MethodAsync(ByVal Optional c As CancellationToken = Nothing) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """;
            string fixedCode = """
                Imports System.Threading
                Imports System.Threading.Tasks
                Class C
                    Private Async Sub M(ByVal ct As CancellationToken)
                        Await MethodAsync(ct)
                    End Sub
                    Private Function MethodAsync() As Task
                        Return Task.CompletedTask
                    End Function
                    Private Function MethodAsync(ByVal Optional c As CancellationToken = Nothing) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """;
            await VerifyVB.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task VB_Diagnostic_OverloadTokenDefault_WithConfigureAwaitAsync()
        {
            string originalCode = """
                Imports System.Threading
                Imports System.Threading.Tasks
                Class C
                    Private Async Sub M(ByVal ct As CancellationToken)
                        Await [|MethodAsync|]().ConfigureAwait(False)
                    End Sub
                    Private Function MethodAsync() As Task
                        Return Task.CompletedTask
                    End Function
                    Private Function MethodAsync(ByVal Optional c As CancellationToken = Nothing) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """;
            string fixedCode = """
                Imports System.Threading
                Imports System.Threading.Tasks
                Class C
                    Private Async Sub M(ByVal ct As CancellationToken)
                        Await MethodAsync(ct).ConfigureAwait(False)
                    End Sub
                    Private Function MethodAsync() As Task
                        Return Task.CompletedTask
                    End Function
                    Private Function MethodAsync(ByVal Optional c As CancellationToken = Nothing) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """;
            await VerifyVB.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task VB_Diagnostic_OverloadsArgumentsMatchAsync()
        {
            string originalCode = """
                Imports System.Threading
                Imports System.Threading.Tasks
                Class C
                    Private Async Sub M(ByVal ct As CancellationToken)
                        Await [|MethodAsync|](5, "Hello, world")
                    End Sub
                    Private Function MethodAsync() As Task
                        Return Task.CompletedTask
                    End Function
                    Private Function MethodAsync(ByVal c As CancellationToken) As Task
                        Return Task.CompletedTask
                    End Function
                    Private Function MethodAsync(ByVal x As Integer, ByVal s As String) As Task
                        Return Task.CompletedTask
                    End Function
                    Private Function MethodAsync(ByVal x As Integer, ByVal s As String, ByVal ct As CancellationToken) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """;
            string fixedCode = """
                Imports System.Threading
                Imports System.Threading.Tasks
                Class C
                    Private Async Sub M(ByVal ct As CancellationToken)
                        Await MethodAsync(5, "Hello, world", ct)
                    End Sub
                    Private Function MethodAsync() As Task
                        Return Task.CompletedTask
                    End Function
                    Private Function MethodAsync(ByVal c As CancellationToken) As Task
                        Return Task.CompletedTask
                    End Function
                    Private Function MethodAsync(ByVal x As Integer, ByVal s As String) As Task
                        Return Task.CompletedTask
                    End Function
                    Private Function MethodAsync(ByVal x As Integer, ByVal s As String, ByVal ct As CancellationToken) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """;
            await VerifyVB.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task VB_Diagnostic_OverloadsArgumentsMatch_WithConfigureAwaitAsync()
        {
            string originalCode = """
                Imports System.Threading
                Imports System.Threading.Tasks
                Class C
                    Private Async Sub M(ByVal ct As CancellationToken)
                        Await [|MethodAsync|](5, "Hello, world").ConfigureAwait(True)
                    End Sub
                    Private Function MethodAsync() As Task
                        Return Task.CompletedTask
                    End Function
                    Private Function MethodAsync(ByVal c As CancellationToken) As Task
                        Return Task.CompletedTask
                    End Function
                    Private Function MethodAsync(ByVal x As Integer, ByVal s As String) As Task
                        Return Task.CompletedTask
                    End Function
                    Private Function MethodAsync(ByVal x As Integer, ByVal s As String, ByVal ct As CancellationToken) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """;
            string fixedCode = """
                Imports System.Threading
                Imports System.Threading.Tasks
                Class C
                    Private Async Sub M(ByVal ct As CancellationToken)
                        Await MethodAsync(5, "Hello, world", ct).ConfigureAwait(True)
                    End Sub
                    Private Function MethodAsync() As Task
                        Return Task.CompletedTask
                    End Function
                    Private Function MethodAsync(ByVal c As CancellationToken) As Task
                        Return Task.CompletedTask
                    End Function
                    Private Function MethodAsync(ByVal x As Integer, ByVal s As String) As Task
                        Return Task.CompletedTask
                    End Function
                    Private Function MethodAsync(ByVal x As Integer, ByVal s As String, ByVal ct As CancellationToken) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """;
            await VerifyVB.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task VB_Diagnostic_ActionDelegateAwaitAsync()
        {
            string originalCode = """
                Imports System
                Imports System.Threading
                Imports System.Threading.Tasks
                Class C
                    Private Sub M(ByVal ct As CancellationToken)
                        Dim a As Action(Of CancellationToken) = Async Sub(ByVal token As CancellationToken) Await [|MethodAsync|]()
                        a(ct)
                    End Sub
                    Private Function MethodAsync() As Task
                        Return Task.CompletedTask
                    End Function
                    Private Function MethodAsync(ByVal c As CancellationToken) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """;
            string fixedCode = """
                Imports System
                Imports System.Threading
                Imports System.Threading.Tasks
                Class C
                    Private Sub M(ByVal ct As CancellationToken)
                        Dim a As Action(Of CancellationToken) = Async Sub(ByVal token As CancellationToken) Await MethodAsync(token)
                        a(ct)
                    End Sub
                    Private Function MethodAsync() As Task
                        Return Task.CompletedTask
                    End Function
                    Private Function MethodAsync(ByVal c As CancellationToken) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """;
            await VerifyVB.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task VB_Diagnostic_ActionDelegateNoAwaitAsync()
        {
            string originalCode = """
                Imports System
                Imports System.Threading
                Imports System.Threading.Tasks
                Class C
                    Private Sub M(ByVal ct As CancellationToken)
                        Dim a As Action(Of CancellationToken) = Sub(ByVal c As CancellationToken) [|MethodAsync|]()
                        a(ct)
                    End Sub
                    Private Function MethodAsync() As Task
                        Return Task.CompletedTask
                    End Function
                    Private Function MethodAsync(ByVal c As CancellationToken) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """;
            string fixedCode = """
                Imports System
                Imports System.Threading
                Imports System.Threading.Tasks
                Class C
                    Private Sub M(ByVal ct As CancellationToken)
                        Dim a As Action(Of CancellationToken) = Sub(ByVal c As CancellationToken) MethodAsync(c)
                        a(ct)
                    End Sub
                    Private Function MethodAsync() As Task
                        Return Task.CompletedTask
                    End Function
                    Private Function MethodAsync(ByVal c As CancellationToken) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """;
            await VerifyVB.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task VB_Diagnostic_ActionDelegateAwait_WithConfigureAwaitAsync()
        {
            string originalCode = """
                Imports System
                Imports System.Threading
                Imports System.Threading.Tasks
                Class C
                    Private Sub M(ByVal ct As CancellationToken)
                        Dim a As Action(Of CancellationToken) = Async Sub(ByVal token As CancellationToken) Await [|MethodAsync|]().ConfigureAwait(False)
                        a(ct)
                    End Sub
                    Private Function MethodAsync() As Task
                        Return Task.CompletedTask
                    End Function
                    Private Function MethodAsync(ByVal c As CancellationToken) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """;
            string fixedCode = """
                Imports System
                Imports System.Threading
                Imports System.Threading.Tasks
                Class C
                    Private Sub M(ByVal ct As CancellationToken)
                        Dim a As Action(Of CancellationToken) = Async Sub(ByVal token As CancellationToken) Await MethodAsync(token).ConfigureAwait(False)
                        a(ct)
                    End Sub
                    Private Function MethodAsync() As Task
                        Return Task.CompletedTask
                    End Function
                    Private Function MethodAsync(ByVal c As CancellationToken) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """;
            await VerifyVB.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task VB_Diagnostic_FuncDelegateAwaitAsync()
        {
            string originalCode = """
                Imports System
                Imports System.Threading
                Imports System.Threading.Tasks
                Class C
                    Private Sub M(ByVal ct As CancellationToken)
                        Dim f As Func(Of CancellationToken, Task(Of Boolean)) = Async Function(ByVal token As CancellationToken)
                                                                                    Await [|MethodAsync|]()
                                                                                    Return True
                                                                                End Function
                        f(ct)
                    End Sub
                    Private Function MethodAsync() As Task
                        Return Task.CompletedTask
                    End Function
                    Private Function MethodAsync(ByVal c As CancellationToken) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """;
            string fixedCode = """
                Imports System
                Imports System.Threading
                Imports System.Threading.Tasks
                Class C
                    Private Sub M(ByVal ct As CancellationToken)
                        Dim f As Func(Of CancellationToken, Task(Of Boolean)) = Async Function(ByVal token As CancellationToken)
                                                                                    Await MethodAsync(token)
                                                                                    Return True
                                                                                End Function
                        f(ct)
                    End Sub
                    Private Function MethodAsync() As Task
                        Return Task.CompletedTask
                    End Function
                    Private Function MethodAsync(ByVal c As CancellationToken) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """;
            await VerifyVB.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task VB_Diagnostic_FuncDelegateNoAwaitAsync()
        {
            string originalCode = """
                Imports System
                Imports System.Threading
                Imports System.Threading.Tasks
                Class C
                    Private Sub M(ByVal ct As CancellationToken)
                        Dim f As Func(Of CancellationToken, Boolean) = Function(ByVal token As CancellationToken)
                                                                           [|MethodAsync|]()
                                                                           Return True
                                                                        End Function
                        f(ct)
                    End Sub
                    Private Function MethodAsync() As Task
                        Return Task.CompletedTask
                    End Function
                    Private Function MethodAsync(ByVal c As CancellationToken) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """;
            string fixedCode = """
                Imports System
                Imports System.Threading
                Imports System.Threading.Tasks
                Class C
                    Private Sub M(ByVal ct As CancellationToken)
                        Dim f As Func(Of CancellationToken, Boolean) = Function(ByVal token As CancellationToken)
                                                                           MethodAsync(token)
                                                                           Return True
                                                                        End Function
                        f(ct)
                    End Sub
                    Private Function MethodAsync() As Task
                        Return Task.CompletedTask
                    End Function
                    Private Function MethodAsync(ByVal c As CancellationToken) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """;
            await VerifyVB.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task VB_Diagnostic_FuncDelegateAwaitOutsideAsync()
        {
            string originalCode = """
                Imports System
                Imports System.Threading
                Imports System.Threading.Tasks
                Class C
                    Private Async Sub M(ByVal ct As CancellationToken)
                        Dim f As Func(Of CancellationToken, Task) = Function(ByVal c As CancellationToken) [|MethodAsync|]()
                        Await f(ct)
                    End Sub
                    Private Function MethodAsync() As Task
                        Return Task.CompletedTask
                    End Function
                    Private Function MethodAsync(ByVal c As CancellationToken) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """;
            string fixedCode = """
                Imports System
                Imports System.Threading
                Imports System.Threading.Tasks
                Class C
                    Private Async Sub M(ByVal ct As CancellationToken)
                        Dim f As Func(Of CancellationToken, Task) = Function(ByVal c As CancellationToken) MethodAsync(c)
                        Await f(ct)
                    End Sub
                    Private Function MethodAsync() As Task
                        Return Task.CompletedTask
                    End Function
                    Private Function MethodAsync(ByVal c As CancellationToken) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """;
            await VerifyVB.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task VB_Diagnostic_FuncDelegateAwait_WithConfigureAwaitAsync()
        {
            string originalCode = """
                Imports System
                Imports System.Threading
                Imports System.Threading.Tasks
                Class C
                    Private Sub M(ByVal ct As CancellationToken)
                        Dim f As Func(Of CancellationToken, Task(Of Boolean)) = Async Function(ByVal token As CancellationToken)
                                                                                    Await [|MethodAsync|]().ConfigureAwait(True)
                                                                                    Return True
                                                                                End Function
                        f(ct)
                    End Sub
                    Private Function MethodAsync() As Task
                        Return Task.CompletedTask
                    End Function
                    Private Function MethodAsync(ByVal c As CancellationToken) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """;
            string fixedCode = """
                Imports System
                Imports System.Threading
                Imports System.Threading.Tasks
                Class C
                    Private Sub M(ByVal ct As CancellationToken)
                        Dim f As Func(Of CancellationToken, Task(Of Boolean)) = Async Function(ByVal token As CancellationToken)
                                                                                    Await MethodAsync(token).ConfigureAwait(True)
                                                                                    Return True
                                                                                End Function
                        f(ct)
                    End Sub
                    Private Function MethodAsync() As Task
                        Return Task.CompletedTask
                    End Function
                    Private Function MethodAsync(ByVal c As CancellationToken) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """;
            await VerifyVB.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        // Nested functions not available in VB:
        // VB_Diagnostic_NestedFunctionAwait
        // VB_Diagnostic_NestedFunctionNoAwait
        // VB_Diagnostic_NestedFunctionAwaitOutside
        // VB_Diagnostic_NestedFunctionAwait_WithConfigureAwait

        [TestMethod]
        public async Task VB_Diagnostic_AliasTokenInOverloadAsync()
        {
            string originalCode = """
                Imports System.Threading
                Imports System.Threading.Tasks
                Imports TokenAlias = System.Threading.CancellationToken
                Class C
                    Private Async Sub M(ByVal ct As CancellationToken)
                        Await [|MethodAsync|]()
                    End Sub
                    Private Function MethodAsync() As Task
                        Return Task.CompletedTask
                    End Function
                    Private Function MethodAsync(ByVal c As TokenAlias) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """;
            string fixedCode = """
                Imports System.Threading
                Imports System.Threading.Tasks
                Imports TokenAlias = System.Threading.CancellationToken
                Class C
                    Private Async Sub M(ByVal ct As CancellationToken)
                        Await MethodAsync(ct)
                    End Sub
                    Private Function MethodAsync() As Task
                        Return Task.CompletedTask
                    End Function
                    Private Function MethodAsync(ByVal c As TokenAlias) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """;
            await VerifyVB.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task VB_Diagnostic_Default_AliasTokenInMethodParameterAsync()
        {
            string originalCode = """
                Imports System.Threading
                Imports System.Threading.Tasks
                Imports TokenAlias = System.Threading.CancellationToken
                Class C
                    Private Async Sub M(ByVal ct As TokenAlias)
                        Await [|MethodAsync|]()
                    End Sub
                    Private Function MethodAsync(ByVal Optional c As CancellationToken = Nothing) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """;
            string fixedCode = """
                Imports System.Threading
                Imports System.Threading.Tasks
                Imports TokenAlias = System.Threading.CancellationToken
                Class C
                    Private Async Sub M(ByVal ct As TokenAlias)
                        Await MethodAsync(ct)
                    End Sub
                    Private Function MethodAsync(ByVal Optional c As CancellationToken = Nothing) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """;
            await VerifyVB.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task VB_Diagnostic_Overload_AliasTokenInMethodParameterAsync()
        {
            string originalCode = """
                Imports System.Threading
                Imports System.Threading.Tasks
                Imports TokenAlias = System.Threading.CancellationToken
                Class C
                    Private Async Sub M(ByVal ct As TokenAlias)
                        Await [|MethodAsync|]()
                    End Sub
                    Private Function MethodAsync() As Task
                        Return Task.CompletedTask
                    End Function
                    Private Function MethodAsync(ByVal c As CancellationToken) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """;
            string fixedCode = """
                Imports System.Threading
                Imports System.Threading.Tasks
                Imports TokenAlias = System.Threading.CancellationToken
                Class C
                    Private Async Sub M(ByVal ct As TokenAlias)
                        Await MethodAsync(ct)
                    End Sub
                    Private Function MethodAsync() As Task
                        Return Task.CompletedTask
                    End Function
                    Private Function MethodAsync(ByVal c As CancellationToken) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """;
            await VerifyVB.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task VB_Diagnostic_Default_AliasTokenInDefaultAndMethodParameterAsync()
        {
            string originalCode = """
                Imports System.Threading
                Imports System.Threading.Tasks
                Imports TokenAlias = System.Threading.CancellationToken
                Class C
                    Private Async Sub M(ByVal ct As TokenAlias)
                        Await [|MethodAsync|]()
                    End Sub
                    Private Function MethodAsync(ByVal Optional c As TokenAlias = Nothing) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """;
            string fixedCode = """
                Imports System.Threading
                Imports System.Threading.Tasks
                Imports TokenAlias = System.Threading.CancellationToken
                Class C
                    Private Async Sub M(ByVal ct As TokenAlias)
                        Await MethodAsync(ct)
                    End Sub
                    Private Function MethodAsync(ByVal Optional c As TokenAlias = Nothing) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """;
            await VerifyVB.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task VB_Diagnostic_Overload_AliasTokenInOverloadAndMethodParameterAsync()
        {
            string originalCode = """
                Imports System.Threading
                Imports System.Threading.Tasks
                Imports TokenAlias = System.Threading.CancellationToken
                Class C
                    Private Async Sub M(ByVal ct As TokenAlias)
                        Await [|MethodAsync|]()
                    End Sub
                    Private Function MethodAsync() As Task
                        Return Task.CompletedTask
                    End Function
                    Private Function MethodAsync(ByVal c As CancellationToken) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """;
            string fixedCode = """
                Imports System.Threading
                Imports System.Threading.Tasks
                Imports TokenAlias = System.Threading.CancellationToken
                Class C
                    Private Async Sub M(ByVal ct As TokenAlias)
                        Await MethodAsync(ct)
                    End Sub
                    Private Function MethodAsync() As Task
                        Return Task.CompletedTask
                    End Function
                    Private Function MethodAsync(ByVal c As CancellationToken) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """;
            await VerifyVB.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task VB_Diagnostic_Default_WithAllDefaultParametersImplicitAsync()
        {
            string originalCode = """
                Imports System.Threading
                Imports System.Threading.Tasks
                Class C
                    Private Function M(ByVal ct As CancellationToken) As Task
                        Return [|MethodAsync|]()
                    End Function
                    Private Function MethodAsync(ByVal Optional x As Integer = 0, ByVal Optional y As Boolean = False, ByVal Optional c As CancellationToken = Nothing) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """;
            string fixedCode = """
                Imports System.Threading
                Imports System.Threading.Tasks
                Class C
                    Private Function M(ByVal ct As CancellationToken) As Task
                        Return MethodAsync(c:=ct)
                    End Function
                    Private Function MethodAsync(ByVal Optional x As Integer = 0, ByVal Optional y As Boolean = False, ByVal Optional c As CancellationToken = Nothing) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """;
            await VerifyVB.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task VB_Diagnostic_Default_WithSomeDefaultParametersAsync()
        {
            string originalCode = """
                Imports System.Threading
                Imports System.Threading.Tasks
                Class C
                    Private Async Sub M(ByVal ct As CancellationToken)
                        Await [|MethodAsync|](5)
                    End Sub
                    Private Function MethodAsync(ByVal x As Integer, ByVal Optional y As Boolean = false, ByVal Optional c As CancellationToken = Nothing) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """;
            string fixedCode = """
                Imports System.Threading
                Imports System.Threading.Tasks
                Class C
                    Private Async Sub M(ByVal ct As CancellationToken)
                        Await MethodAsync(5, c:=ct)
                    End Sub
                    Private Function MethodAsync(ByVal x As Integer, ByVal Optional y As Boolean = false, ByVal Optional c As CancellationToken = Nothing) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """;
            await VerifyVB.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task VB_Diagnostic_Default_WithNamedParametersAsync()
        {
            string originalCode = """
                Imports System.Threading
                Imports System.Threading.Tasks
                Class C
                    Private Async Sub M(ByVal ct As CancellationToken)
                        Await [|MethodAsync|](x:=5)
                    End Sub
                    Private Function MethodAsync(ByVal x As Integer, ByVal Optional y As Boolean = false, ByVal Optional c As CancellationToken = Nothing) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """;
            string fixedCode = """
                Imports System.Threading
                Imports System.Threading.Tasks
                Class C
                    Private Async Sub M(ByVal ct As CancellationToken)
                        Await MethodAsync(x:=5, c:=ct)
                    End Sub
                    Private Function MethodAsync(ByVal x As Integer, ByVal Optional y As Boolean = false, ByVal Optional c As CancellationToken = Nothing) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """;
            await VerifyVB.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task VB_Diagnostic_Default_WithAncestorAliasAndNamedParametersAsync()
        {
            string originalCode = """
                Imports System.Threading
                Imports System.Threading.Tasks
                Imports TokenAlias = System.Threading.CancellationToken
                Class C
                    Private Async Sub M(ByVal ct As TokenAlias)
                        Await [|MethodAsync|](x:=5)
                    End Sub
                    Private Function MethodAsync(ByVal x As Integer, ByVal Optional y As Boolean = false, ByVal Optional c As CancellationToken = Nothing) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """;
            string fixedCode = """
                Imports System.Threading
                Imports System.Threading.Tasks
                Imports TokenAlias = System.Threading.CancellationToken
                Class C
                    Private Async Sub M(ByVal ct As TokenAlias)
                        Await MethodAsync(x:=5, c:=ct)
                    End Sub
                    Private Function MethodAsync(ByVal x As Integer, ByVal Optional y As Boolean = false, ByVal Optional c As CancellationToken = Nothing) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """;
            await VerifyVB.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task VB_Diagnostic_Default_WithMethodArgumentAliasAndNamedParametersAsync()
        {
            string originalCode = """
                Imports System.Threading
                Imports System.Threading.Tasks
                Imports TokenAlias = System.Threading.CancellationToken
                Class C
                    Private Async Sub M(ByVal ct As CancellationToken)
                        Await [|MethodAsync|](x:=5)
                    End Sub
                    Private Function MethodAsync(ByVal x As Integer, ByVal Optional y As Boolean = false, ByVal Optional c As TokenAlias = Nothing) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """;
            string fixedCode = """
                Imports System.Threading
                Imports System.Threading.Tasks
                Imports TokenAlias = System.Threading.CancellationToken
                Class C
                    Private Async Sub M(ByVal ct As CancellationToken)
                        Await MethodAsync(x:=5, c:=ct)
                    End Sub
                    Private Function MethodAsync(ByVal x As Integer, ByVal Optional y As Boolean = false, ByVal Optional c As TokenAlias = Nothing) As Task
                        Return Task.CompletedTask
                    End Function
                End Class

                """;
            await VerifyVB.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task VB_Diagnostic_Default_WithNamedParametersUnorderedAsync()
        {
            string originalCode = """
                Imports System.Threading
                Class C
                    Private Function M(ByVal ct As CancellationToken) As Integer
                        Return [|MyMethod|](z:="Hello world", x:=5, y:=true)
                    End Function
                    Private Function MyMethod(ByVal x As Integer, ByVal Optional y As Boolean = false, ByVal Optional z As String = "", ByVal Optional c As CancellationToken = Nothing) As Integer
                        Return 1
                    End Function
                End Class

                """;
            // Notice the order is preserved and the missing implicit parameters are appended as they are found
            string fixedCode = """
                Imports System.Threading
                Class C
                    Private Function M(ByVal ct As CancellationToken) As Integer
                        Return MyMethod(z:="Hello world", x:=5, y:=true, c:=ct)
                    End Function
                    Private Function MyMethod(ByVal x As Integer, ByVal Optional y As Boolean = false, ByVal Optional z As String = "", ByVal Optional c As CancellationToken = Nothing) As Integer
                        Return 1
                    End Function
                End Class

                """;
            await VerifyVB.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task VB_Diagnostic_WithLockAsync()
        {
            string originalCode = """
                Imports System.Threading
                Class C
                    Private ReadOnly lockingObject As Object = New Object()
                    Private Function M(ByVal ct As CancellationToken) As Integer
                        Dim x As Integer
                        SyncLock lockingObject
                            x = [|MyMethod|](5)
                        End SyncLock
                        Return x
                    End Function
                    Private Function MyMethod(ByVal x As Integer, ByVal Optional c As CancellationToken = Nothing) As Integer
                        Return 1
                    End Function
                End Class

                """;
            string fixedCode = """
                Imports System.Threading
                Class C
                    Private ReadOnly lockingObject As Object = New Object()
                    Private Function M(ByVal ct As CancellationToken) As Integer
                        Dim x As Integer
                        SyncLock lockingObject
                            x = MyMethod(5, ct)
                        End SyncLock
                        Return x
                    End Function
                    Private Function MyMethod(ByVal x As Integer, ByVal Optional c As CancellationToken = Nothing) As Integer
                        Return 1
                    End Function
                End Class

                """;
            await VerifyVB.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task VB_Diagnostic_DereferencePossibleNullReferenceAsync()
        {
            string originalCode = """
                Imports System.Threading
                Class C
                    Private Function PossiblyNull() As O?
                        Return Nothing
                    End Function
                    Private Sub M(ByVal ct As CancellationToken)
                        Dim o As O? = PossiblyNull()
                        o?.[|MyMethod|]()
                    End Sub
                End Class
                Structure O
                    Public Function MyMethod(ByVal Optional c As CancellationToken = Nothing) As Integer
                        Return 1
                    End Function
                End Structure

                """;
            string fixedCode = """
                Imports System.Threading
                Class C
                    Private Function PossiblyNull() As O?
                        Return Nothing
                    End Function
                    Private Sub M(ByVal ct As CancellationToken)
                        Dim o As O? = PossiblyNull()
                        o?.MyMethod(ct)
                    End Sub
                End Class
                Structure O
                    Public Function MyMethod(ByVal Optional c As CancellationToken = Nothing) As Integer
                        Return 1
                    End Function
                End Structure

                """;
            // Nullability is available in C# 8.0+
            await VB16VerifyCodeFixAsync(originalCode, fixedCode);
        }

        [TestMethod]
        public async Task VB_Diagnostic_WithTriviaAsync()
        {
            string originalCode = """
                Imports System.Threading
                Imports System.Threading.Tasks
                Class C
                    Private Async Sub M(ByVal ct As CancellationToken)
                        Await [|MethodDefaultAsync|]() ' InvocationComment1
                        Await [|MethodOverloadAsync|]() ' InvocationComment2
                        Await [|MethodOverloadWithArgumentsAsync|](5) ' InvocationComment3
                        [|MethodDefault|]() ' InvocationComment4
                        [|MethodOverload|]() ' InvocationComment5
                        [|MethodDefaultWithArguments|](5) ' InvocationComment6
                        [|MethodOverloadWithArguments|](5) ' InvocationComment7
                    End Sub
                    Private Function MethodDefaultAsync(ByVal Optional c As CancellationToken = Nothing) As Task
                        Return Task.CompletedTask
                    End Function
                    Private Function MethodOverloadAsync() As Task
                        Return Task.CompletedTask
                    End Function
                    Private Function MethodOverloadAsync(ByVal c As CancellationToken) As Task
                        Return Task.CompletedTask
                    End Function
                    Private Function MethodOverloadWithArgumentsAsync(ByVal x As Integer) As Task
                        Return Task.CompletedTask
                    End Function
                    Private Function MethodOverloadWithArgumentsAsync(ByVal x As Integer, ByVal c As CancellationToken) As Task
                        Return Task.CompletedTask
                    End Function
                    Private Sub MethodDefault(ByVal Optional c As CancellationToken = Nothing)
                    End Sub
                    Private Sub MethodOverload()
                    End Sub
                    Private Sub MethodOverload(ByVal c As CancellationToken)
                    End Sub
                    Private Sub MethodDefaultWithArguments(ByVal x As Integer, ByVal Optional c As CancellationToken = Nothing)
                    End Sub
                    Private Sub MethodOverloadWithArguments(ByVal x As Integer)
                    End Sub
                    Private Sub MethodOverloadWithArguments(ByVal x As Integer, ByVal c As CancellationToken)
                    End Sub
                End Class

                """;
            string fixedCode = """
                Imports System.Threading
                Imports System.Threading.Tasks
                Class C
                    Private Async Sub M(ByVal ct As CancellationToken)
                        Await MethodDefaultAsync(ct) ' InvocationComment1
                        Await MethodOverloadAsync(ct) ' InvocationComment2
                        Await MethodOverloadWithArgumentsAsync(5, ct) ' InvocationComment3
                        MethodDefault(ct) ' InvocationComment4
                        MethodOverload(ct) ' InvocationComment5
                        MethodDefaultWithArguments(5, ct) ' InvocationComment6
                        MethodOverloadWithArguments(5, ct) ' InvocationComment7
                    End Sub
                    Private Function MethodDefaultAsync(ByVal Optional c As CancellationToken = Nothing) As Task
                        Return Task.CompletedTask
                    End Function
                    Private Function MethodOverloadAsync() As Task
                        Return Task.CompletedTask
                    End Function
                    Private Function MethodOverloadAsync(ByVal c As CancellationToken) As Task
                        Return Task.CompletedTask
                    End Function
                    Private Function MethodOverloadWithArgumentsAsync(ByVal x As Integer) As Task
                        Return Task.CompletedTask
                    End Function
                    Private Function MethodOverloadWithArgumentsAsync(ByVal x As Integer, ByVal c As CancellationToken) As Task
                        Return Task.CompletedTask
                    End Function
                    Private Sub MethodDefault(ByVal Optional c As CancellationToken = Nothing)
                    End Sub
                    Private Sub MethodOverload()
                    End Sub
                    Private Sub MethodOverload(ByVal c As CancellationToken)
                    End Sub
                    Private Sub MethodDefaultWithArguments(ByVal x As Integer, ByVal Optional c As CancellationToken = Nothing)
                    End Sub
                    Private Sub MethodOverloadWithArguments(ByVal x As Integer)
                    End Sub
                    Private Sub MethodOverloadWithArguments(ByVal x As Integer, ByVal c As CancellationToken)
                    End Sub
                End Class

                """;
            await VerifyVB.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        [WorkItem(3786, "https://github.com/dotnet/roslyn-analyzers/issues/3786")]
        public async Task VB_Diagnostic_MultiNesting_TopMethodAsync()
        {
            // Local methods do not exist in VB, it's the only difference with the CS mirror test
            string originalCode = $"""
                Imports System
                Imports System.Threading
                Imports System.Threading.Tasks
                Imports System.Runtime.CompilerServices
                Class C
                    Private ReadOnly lockingObject As Object = New Object()
                    Public Sub TopMethod(c As CancellationToken)
                        Dim b As Boolean = False
                        SyncLock lockingObject
                            [|TokenMethod|]()
                        End SyncLock
                    End Sub
                    Private Sub TokenMethod(ByVal Optional ct As CancellationToken = Nothing)
                    End Sub
                End Class

                """;
            string fixedCode = $"""
                Imports System
                Imports System.Threading
                Imports System.Threading.Tasks
                Imports System.Runtime.CompilerServices
                Class C
                    Private ReadOnly lockingObject As Object = New Object()
                    Public Sub TopMethod(c As CancellationToken)
                        Dim b As Boolean = False
                        SyncLock lockingObject
                            TokenMethod(c)
                        End SyncLock
                    End Sub
                    Private Sub TokenMethod(ByVal Optional ct As CancellationToken = Nothing)
                    End Sub
                End Class

                """;
            await VerifyVB.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        [WorkItem(4870, "https://github.com/dotnet/roslyn-analyzers/issues/4870")]
        public async Task VB_Diagnostic_GenericTypeParamOnInstanceMethodAsync()
        {
            string originalCode = """
                Imports System
                Imports System.Threading
                Imports System.Threading.Tasks
                Public Class SqlDataReader
                    Public Function GetFieldValueAsync(Of T)(ByVal i As Integer, ByVal Optional c As CancellationToken = Nothing) As Task(Of T)
                        Return Task.CompletedTask
                    End Function
                End Class
                Class C
                    Public Async Function M(ByVal r As SqlDataReader, ByVal c As CancellationToken) As Task(Of Guid)
                        Return Await r.[|GetFieldValueAsync(Of Guid)|](0)
                    End Function
                End Class
                """;
            string fixedCode = """
                Imports System
                Imports System.Threading
                Imports System.Threading.Tasks
                Public Class SqlDataReader
                    Public Function GetFieldValueAsync(Of T)(ByVal i As Integer, ByVal Optional c As CancellationToken = Nothing) As Task(Of T)
                        Return Task.CompletedTask
                    End Function
                End Class
                Class C
                    Public Async Function M(ByVal r As SqlDataReader, ByVal c As CancellationToken) As Task(Of Guid)
                        Return Await r.GetFieldValueAsync(Of Guid)(0, c)
                    End Function
                End Class
                """;
            await VerifyVB.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        [WorkItem(4870, "https://github.com/dotnet/roslyn-analyzers/issues/4870")]
        public async Task VB_Diagnostic_GenericTypeParamOnStaticMethodAsync()
        {
            string originalCode = """
                Imports System
                Imports System.Threading
                Imports System.Threading.Tasks
                Class C
                    Public Shared Function GetFieldValueAsync(Of T)(ByVal i As Integer, Optional ByVal c As CancellationToken = Nothing) As Task(Of T)
                        Return Task.CompletedTask
                    End Function
                    Public Async Function M(ByVal c As CancellationToken) As Task(Of Guid)
                        Return Await [|GetFieldValueAsync(Of Guid)|](0)
                    End Function
                End Class
                """;
            string fixedCode = """
                Imports System
                Imports System.Threading
                Imports System.Threading.Tasks
                Class C
                    Public Shared Function GetFieldValueAsync(Of T)(ByVal i As Integer, Optional ByVal c As CancellationToken = Nothing) As Task(Of T)
                        Return Task.CompletedTask
                    End Function
                    Public Async Function M(ByVal c As CancellationToken) As Task(Of Guid)
                        Return Await GetFieldValueAsync(Of Guid)(0, c)
                    End Function
                End Class
                """;
            await VerifyVB.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        [WorkItem(4985, "https://github.com/dotnet/roslyn-analyzers/issues/4985")]
        public async Task VB_Diagnostic_ReturnTypeIsConvertableAsync()
        {
            // Local static functions are available in C# >= 8.0
            string originalCode = """
                Imports System
                Imports System.Threading
                Imports System.Threading.Tasks

                Module Program
                    Sub M1(s As String, cancellationToken As CancellationToken)
                        Dim result As Long = [|M2|](s)
                    End Sub

                    Function M2(s As String) As Long
                        Throw New NotImplementedException
                    End Function

                    Function M2(s As String, cancellationToken As CancellationToken) As Integer
                        Throw New NotImplementedException
                    End Function
                End Module
                """;
            string fixedCode = """
                Imports System
                Imports System.Threading
                Imports System.Threading.Tasks

                Module Program
                    Sub M1(s As String, cancellationToken As CancellationToken)
                        Dim result As Long = M2(s, cancellationToken)
                    End Sub

                    Function M2(s As String) As Long
                        Throw New NotImplementedException
                    End Function

                    Function M2(s As String, cancellationToken As CancellationToken) As Integer
                        Throw New NotImplementedException
                    End Function
                End Module
                """;
            await VerifyVB.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        [WorkItem(4985, "https://github.com/dotnet/roslyn-analyzers/issues/4985")]
        public async Task VB_SpecialCaseTaskLikeReturnTypesAsync()
        {
            // Local static functions are available in C# >= 8.0
            string originalCode = """
                Imports System
                Imports System.Threading
                Imports System.Threading.Tasks

                Module Program
                    Async Function M1Async(s As String, cancellationToken As CancellationToken) As Task
                        Dim result As Integer = Await [|M2|](s)
                    End Function

                    Function M2(s As String) As Task(Of Integer)
                        Throw New NotImplementedException
                    End Function

                    Function M2(s As String, cancellationToken As CancellationToken) As ValueTask(Of Integer)
                        Throw New NotImplementedException
                    End Function
                End Module
                """;
            string fixedCode = """
                Imports System
                Imports System.Threading
                Imports System.Threading.Tasks

                Module Program
                    Async Function M1Async(s As String, cancellationToken As CancellationToken) As Task
                        Dim result As Integer = Await M2(s, cancellationToken)
                    End Function

                    Function M2(s As String) As Task(Of Integer)
                        Throw New NotImplementedException
                    End Function

                    Function M2(s As String, cancellationToken As CancellationToken) As ValueTask(Of Integer)
                        Throw New NotImplementedException
                    End Function
                End Module
                """;
            await VerifyVB.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        [WorkItem(4842, "https://github.com/dotnet/roslyn-analyzers/issues/4842")]
        public async Task VB_ParamsArrayAsync()
        {
            string originalCode = """
                Imports System
                Imports System.Threading
                Imports System.Threading.Tasks

                Public Class C
                    Public Function FindAsync(ParamArray keyValues() As Object) As Task(Of Object)
                        Throw New NotImplementedException()
                    End Function

                    Public Function FindAsync(keyValues() As Object, cancellationToken As CancellationToken) As Task(Of Object)
                        Throw New NotImplementedException()
                    End Function

                    Async Function M(args As String(), cancellationToken As CancellationToken) As Task
                        Dim c = New C()
                        Dim result = Await c.[|FindAsync|](5)
                    End Function
                End Class
                """;
            string fixedCode = """
                Imports System
                Imports System.Threading
                Imports System.Threading.Tasks

                Public Class C
                    Public Function FindAsync(ParamArray keyValues() As Object) As Task(Of Object)
                        Throw New NotImplementedException()
                    End Function

                    Public Function FindAsync(keyValues() As Object, cancellationToken As CancellationToken) As Task(Of Object)
                        Throw New NotImplementedException()
                    End Function

                    Async Function M(args As String(), cancellationToken As CancellationToken) As Task
                        Dim c = New C()
                        Dim result = Await c.FindAsync(New Object() {5}, cancellationToken:=cancellationToken)
                    End Function
                End Class
                """;
            await VerifyVB.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        #endregion

        [TestMethod]
        public async Task CS_Diagnostic_NestedInvocations_FixAllForwardsBothAsync()
        {
            string originalCode = """
                using System.Threading;
                class C
                {
                    void M(CancellationToken ct)
                    {
                        [|Outer|]([|Inner|]());
                    }
                    int Inner(CancellationToken c = default) => 1;
                    int Outer(int value, CancellationToken c = default) => 1;
                }

                """;
            string fixedCode = """
                using System.Threading;
                class C
                {
                    void M(CancellationToken ct)
                    {
                        Outer(Inner(ct), ct);
                    }
                    int Inner(CancellationToken c = default) => 1;
                    int Outer(int value, CancellationToken c = default) => 1;
                }

                """;
            await VerifyCS.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task VB_Diagnostic_NestedInvocations_FixAllForwardsBothAsync()
        {
            string originalCode = """
                Imports System.Threading
                Class C
                    Private Sub M(ByVal ct As CancellationToken)
                        [|Outer|]([|Inner|]())
                    End Sub
                    Private Function Inner(ByVal Optional c As CancellationToken = Nothing) As Integer
                        Return 1
                    End Function
                    Private Function Outer(ByVal value As Integer, ByVal Optional c As CancellationToken = Nothing) As Integer
                        Return 1
                    End Function
                End Class

                """;
            string fixedCode = """
                Imports System.Threading
                Class C
                    Private Sub M(ByVal ct As CancellationToken)
                        Outer(Inner(ct), ct)
                    End Sub
                    Private Function Inner(ByVal Optional c As CancellationToken = Nothing) As Integer
                        Return 1
                    End Function
                    Private Function Outer(ByVal value As Integer, ByVal Optional c As CancellationToken = Nothing) As Integer
                        Return 1
                    End Function
                End Class

                """;
            await VerifyVB.VerifyCodeFixAsync(originalCode, fixedCode, TestContext.CancellationToken);
        }
        #region Helpers

        private async Task CS8VerifyCodeFixAsync(string originalCode, string fixedCode)
        {
            var test = new VerifyCS.Test
            {
                TestCode = originalCode,
                LanguageVersion = CodeAnalysis.CSharp.LanguageVersion.CSharp8,
                ReferenceAssemblies = ReferenceAssemblies.Net.Net50,
                FixedCode = fixedCode,
            };

            test.ExpectedDiagnostics.AddRange(DiagnosticResult.EmptyDiagnosticResults);
            await test.RunAsync(TestContext.CancellationToken);
        }

        private async Task CS8VerifyAnalyzerAsync(string originalCode)
        {
            var test = new VerifyCS.Test
            {
                TestCode = originalCode,
                LanguageVersion = CodeAnalysis.CSharp.LanguageVersion.CSharp8,
                ReferenceAssemblies = ReferenceAssemblies.Net.Net50,
            };

            test.ExpectedDiagnostics.AddRange(DiagnosticResult.EmptyDiagnosticResults);
            await test.RunAsync(TestContext.CancellationToken);
        }

        private async Task VB16VerifyCodeFixAsync(string originalCode, string fixedCode)
        {
            var test = new VerifyVB.Test
            {
                TestCode = originalCode,
                LanguageVersion = CodeAnalysis.VisualBasic.LanguageVersion.VisualBasic16,
                ReferenceAssemblies = ReferenceAssemblies.Net.Net50,
                FixedCode = fixedCode
            };

            test.ExpectedDiagnostics.AddRange(DiagnosticResult.EmptyDiagnosticResults);
            await test.RunAsync(TestContext.CancellationToken);
        }

        private async Task VB16VerifyAnalyzerAsync(string originalCode)
        {
            var test = new VerifyVB.Test
            {
                TestCode = originalCode,
                LanguageVersion = CodeAnalysis.VisualBasic.LanguageVersion.VisualBasic16,
                ReferenceAssemblies = ReferenceAssemblies.Net.Net50,
            };

            test.ExpectedDiagnostics.AddRange(DiagnosticResult.EmptyDiagnosticResults);
            await test.RunAsync(TestContext.CancellationToken);
        }

        #endregion
    }
}