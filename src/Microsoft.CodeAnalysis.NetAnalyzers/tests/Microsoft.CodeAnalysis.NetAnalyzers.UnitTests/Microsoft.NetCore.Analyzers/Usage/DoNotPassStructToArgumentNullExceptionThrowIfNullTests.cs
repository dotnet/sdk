// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Testing;
using Microsoft.NetCore.CSharp.Analyzers.Usage;
using Microsoft.NetCore.VisualBasic.Analyzers.Usage;
using Test.Utilities;

namespace Microsoft.NetCore.Analyzers.Usage.UnitTests
{
    using VerifyCS = CSharpCodeFixVerifier<DoNotPassNonNullableValueToArgumentNullExceptionThrowIfNull, CSharpDoNotPassNonNullableValueToArgumentNullExceptionThrowIfNullFixer>;
    using VerifyVB = VisualBasicCodeFixVerifier<DoNotPassNonNullableValueToArgumentNullExceptionThrowIfNull, BasicDoNotPassNonNullableValueToArgumentNullExceptionThrowIfNullFixer>;

    [TestClass]
    public sealed class DoNotPassStructToArgumentNullExceptionThrowIfNullTests
    {
        #region C#

        #region Diagnostic

        [TestMethod]
        [DataRow("int")]
        [DataRow("Guid")]
        [DataRow("bool")]
        public async Task NotNullable_PassedInConstructor_Diagnostic(string type)
        {
            var code = $@"
using System;

public class Test
{{
    public Test({type} x)
    {{
        {{|#0:ArgumentNullException.ThrowIfNull(x)|}};
        Console.WriteLine(x);
    }}
}}";
            var fixedCode = $@"
using System;

public class Test
{{
    public Test({type} x)
    {{
        Console.WriteLine(x);
    }}
}}";

            await new VerifyCS.Test
            {
                TestCode = code,
                FixedCode = fixedCode,
                ExpectedDiagnostics = { NonNullableDiagnosticResult },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod]
        [DataRow("int")]
        [DataRow("Guid")]
        [DataRow("bool")]
        public async Task Nullable_PassedInConstructor_Diagnostic(string type)
        {
            var code = $@"
using System;

public class Test
{{
    public Test({type}? x)
    {{
        {{|#0:ArgumentNullException.ThrowIfNull(x)|}};
        Console.WriteLine(x);
    }}
}}";
            var fixedCode = $@"
using System;

public class Test
{{
    public Test({type}? x)
    {{
        if (!x.HasValue)
        {{
            throw new ArgumentNullException(nameof(x));
        }}

        Console.WriteLine(x);
    }}
}}";

            await new VerifyCS.Test
            {
                TestCode = code,
                FixedCode = fixedCode,
                ExpectedDiagnostics = { NullableDiagnosticResult },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod]
        [DataRow("int")]
        [DataRow("Guid")]
        [DataRow("bool")]
        public async Task NotNullable_PassedAsLocalVariable_Diagnostic(string type)
        {
            var code = $@"
using System;

public class Test
{{
    public void Run()
    {{
        {type} x = default;
        {{|#0:ArgumentNullException.ThrowIfNull(x)|}};
        Console.WriteLine(x);
    }}
}}";
            var fixedCode = $@"
using System;

public class Test
{{
    public void Run()
    {{
        {type} x = default;
        Console.WriteLine(x);
    }}
}}";

            await new VerifyCS.Test
            {
                TestCode = code,
                FixedCode = fixedCode,
                ExpectedDiagnostics = { NonNullableDiagnosticResult },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod]
        [DataRow("int")]
        [DataRow("Guid")]
        [DataRow("bool")]
        public async Task Nullable_PassedAsLocalVariable_Diagnostic(string type)
        {
            var code = $@"
using System;

public class Test
{{
    public void Run()
    {{
        {type}? x = null;
        {{|#0:ArgumentNullException.ThrowIfNull(x)|}};
        Console.WriteLine(x);
    }}
}}";
            var fixedCode = $@"
using System;

public class Test
{{
    public void Run()
    {{
        {type}? x = null;
        if (!x.HasValue)
        {{
            throw new ArgumentNullException(nameof(x));
        }}

        Console.WriteLine(x);
    }}
}}";

            await new VerifyCS.Test
            {
                TestCode = code,
                FixedCode = fixedCode,
                ExpectedDiagnostics = { NullableDiagnosticResult },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod]
        public async Task NotNullable_CustomStruct_Diagnostic()
        {
            const string code = @"
using System;

public class Test
{
    public Test(MyStruct x)
    {
        {|#0:ArgumentNullException.ThrowIfNull(x)|};
        Console.WriteLine(x);
    }
}

public struct MyStruct {}";
            const string fixedCode = @"
using System;

public class Test
{
    public Test(MyStruct x)
    {
        Console.WriteLine(x);
    }
}

public struct MyStruct {}";

            await new VerifyCS.Test
            {
                TestCode = code,
                FixedCode = fixedCode,
                ExpectedDiagnostics = { NonNullableDiagnosticResult },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod]
        public async Task Nullable_CustomStruct_Diagnostic()
        {
            const string code = @"
using System;

public class Test
{
    public Test(MyStruct? x)
    {
        {|#0:ArgumentNullException.ThrowIfNull(x)|};
        Console.WriteLine(x);
    }
}

public struct MyStruct {}";
            const string fixedCode = @"
using System;

public class Test
{
    public Test(MyStruct? x)
    {
        if (!x.HasValue)
        {
            throw new ArgumentNullException(nameof(x));
        }

        Console.WriteLine(x);
    }
}

public struct MyStruct {}";

            await new VerifyCS.Test
            {
                TestCode = code,
                FixedCode = fixedCode,
                ExpectedDiagnostics = { NullableDiagnosticResult },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod]
        [CombinatorialData]
        public async Task NotNullable_FullyQualifiedExceptionName_Diagnostic([CombinatorialValues("int", "System.Guid", "bool")] string type,
            [CombinatorialValues("System.ArgumentNullException", "global::System.ArgumentNullException")] string exceptionType)
        {
            var code = $@"
public class Test
{{
    public Test({type} x)
    {{
        {{|#0:{exceptionType}.ThrowIfNull(x)|}};
        System.Console.WriteLine(x);
    }}
}}";
            var fixedCode = $@"
public class Test
{{
    public Test({type} x)
    {{
        System.Console.WriteLine(x);
    }}
}}";

            await new VerifyCS.Test
            {
                TestCode = code,
                FixedCode = fixedCode,
                ExpectedDiagnostics = { NonNullableDiagnosticResult },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod]
        [CombinatorialData]
        public async Task Nullable_FullyQualifiedExceptionName_Diagnostic([CombinatorialValues("int", "Guid", "bool")] string type,
            [CombinatorialValues("System.ArgumentNullException", "global::System.ArgumentNullException")] string exceptionType)
        {
            var code = $@"
using System;

public class Test
{{
    public Test({type}? x)
    {{
        {{|#0:{exceptionType}.ThrowIfNull(x)|}};
        Console.WriteLine(x);
    }}
}}";
            var fixedCode = $@"
using System;

public class Test
{{
    public Test({type}? x)
    {{
        if (!x.HasValue)
        {{
            throw new ArgumentNullException(nameof(x));
        }}

        Console.WriteLine(x);
    }}
}}";

            await new VerifyCS.Test
            {
                TestCode = code,
                FixedCode = fixedCode,
                ExpectedDiagnostics = { NullableDiagnosticResult },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod]
        [DataRow("int")]
        [DataRow("Guid")]
        [DataRow("bool")]
        public async Task NotNullable_PropertyAccess_Diagnostic(string type)
        {
            var code = $@"
using System;

public class Test
{{
    public Test(MyRecord x)
    {{
        {{|#0:ArgumentNullException.ThrowIfNull(x.X)|}};
        Console.WriteLine(x);
    }}
}}

public record MyRecord({type} X);";
            var fixedCode = $@"
using System;

public class Test
{{
    public Test(MyRecord x)
    {{
        Console.WriteLine(x);
    }}
}}

public record MyRecord({type} X);";

            await new VerifyCS.Test
            {
                TestCode = code,
                FixedCode = fixedCode,
                LanguageVersion = LanguageVersion.CSharp9,
                ExpectedDiagnostics = { NonNullableDiagnosticResult },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod]
        [DataRow("int")]
        [DataRow("Guid")]
        [DataRow("bool")]
        public async Task Nullable_PropertyAccess_Diagnostic(string type)
        {
            var code = $@"
using System;

public class Test
{{
    public Test(MyRecord x)
    {{
        {{|#0:ArgumentNullException.ThrowIfNull(x.X)|}};
        Console.WriteLine(x);
    }}
}}

public record MyRecord({type}? X);";
            var fixedCode = $@"
using System;

public class Test
{{
    public Test(MyRecord x)
    {{
        if (!x.X.HasValue)
        {{
            throw new ArgumentNullException(""x.X"");
        }}

        Console.WriteLine(x);
    }}
}}

public record MyRecord({type}? X);";

            await new VerifyCS.Test
            {
                TestCode = code,
                FixedCode = fixedCode,
                LanguageVersion = LanguageVersion.CSharp9,
                ExpectedDiagnostics = { NullableDiagnosticResult },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod]
        [DataRow("int")]
        [DataRow("Guid")]
        [DataRow("MyType")]
        public async Task Instantiation_Diagnostic(string type)
        {
            var code = $@"
using System;

class Test
{{
    void Run()
    {{
        {{|#0:ArgumentNullException.ThrowIfNull(new {type}())|}};
    }}
}}

class MyType {{}}";
            const string fixedCode = @"
using System;

class Test
{
    void Run()
    {
    }
}

class MyType {}";

            await new VerifyCS.Test
            {
                TestCode = code,
                FixedCode = fixedCode,
                ExpectedDiagnostics = { NonNullableDiagnosticResult },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod]
        public async Task EmptyInitializer_Diagnostic()
        {
            const string code = @"
using System;
using System.Collections.Generic;

class Test
{
    void Run()
    {
        {|#0:ArgumentNullException.ThrowIfNull(new MyType {})|};
    }
}

class MyType {}";
            const string fixedCode = @"
using System;
using System.Collections.Generic;

class Test
{
    void Run()
    {
    }
}

class MyType {}";

            await new VerifyCS.Test
            {
                TestCode = code,
                FixedCode = fixedCode,
                ExpectedDiagnostics = { NonNullableDiagnosticResult },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod]
        public async Task Initializer_Diagnostic()
        {
            const string code = @"
using System;

class Test
{
    void Run()
    {
        {|#0:ArgumentNullException.ThrowIfNull(new MyType { Name = ""Test"" })|};
    }
}

class MyType
{
    public string Name { get; set; }
}";
            const string fixedCode = @"
using System;

class Test
{
    void Run()
    {
    }
}

class MyType
{
    public string Name { get; set; }
}";

            await new VerifyCS.Test
            {
                TestCode = code,
                FixedCode = fixedCode,
                ExpectedDiagnostics = { NonNullableDiagnosticResult },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod]
        public async Task CollectionInitializer_Diagnostic()
        {
            const string code = @"
using System;
using System.Collections.Generic;

class Test
{
    void Run()
    {
        {|#0:ArgumentNullException.ThrowIfNull(new List<int> { 1, 2, 3 })|};
    }
}";
            const string fixedCode = @"
using System;
using System.Collections.Generic;

class Test
{
    void Run()
    {
    }
}";

            await new VerifyCS.Test
            {
                TestCode = code,
                FixedCode = fixedCode,
                ExpectedDiagnostics = { NonNullableDiagnosticResult },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod]
        [DataRow("int")]
        [DataRow("Guid")]
        [DataRow("MyType")]
        [DataRow("System.Net.Http.HttpClient")]
        public async Task Nameof_Diagnostic(string type)
        {
            var code = $@"
using System;

class Test
{{
    void Run({type} x)
    {{
        {{|#0:ArgumentNullException.ThrowIfNull(nameof(x))|}};
    }}
}}

class MyType {{}}";
            var fixedCode = $@"
using System;

class Test
{{
    void Run({type} x)
    {{
    }}
}}

class MyType {{}}";

            await new VerifyCS.Test
            {
                TestCode = code,
                FixedCode = fixedCode,
                ExpectedDiagnostics = { NonNullableDiagnosticResult },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod]
        public async Task Generics_Diagnostic()
        {
            const string code = @"
using System;

class Test
{
    public void M<T>(T x) where T : struct
    {
        {|#0:ArgumentNullException.ThrowIfNull(x)|};
    }
}";
            const string fixedCode = @"
using System;

class Test
{
    public void M<T>(T x) where T : struct
    {
    }
}";

            await new VerifyCS.Test
            {
                TestCode = code,
                FixedCode = fixedCode,
                ExpectedDiagnostics = { NonNullableDiagnosticResult },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod]
        public async Task TriviaIsNotPreserved_Diagnostic()
        {
            const string code = @"
using System;

class Test
{
    public void M(int x)
    {
        // Throw if null
        {|#0:ArgumentNullException.ThrowIfNull(x)|};
        Console.WriteLine(x);
    }
}";
            const string fixedCode = @"
using System;

class Test
{
    public void M(int x)
    {
        Console.WriteLine(x);
    }
}";

            await new VerifyCS.Test
            {
                TestCode = code,
                FixedCode = fixedCode,
                ExpectedDiagnostics = { NonNullableDiagnosticResult },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod]
        public async Task TriviaIsPreserved_Diagnostic()
        {
            const string code = @"
using System;

class Test
{
    // This is a method.
    public void M(int x)
    {
        {|#0:ArgumentNullException.ThrowIfNull(x)|};
        // Print x
        Console.WriteLine(x);
    }
}";
            const string fixedCode = @"
using System;

class Test
{
    // This is a method.
    public void M(int x)
    {
        // Print x
        Console.WriteLine(x);
    }
}";

            await new VerifyCS.Test
            {
                TestCode = code,
                FixedCode = fixedCode,
                ExpectedDiagnostics = { NonNullableDiagnosticResult },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod]
        public async Task TwoArguments_Diagnostic()
        {
            const string code = @"
using System;

class Test
{
    public void M(int x)
    {
        {|#0:ArgumentNullException.ThrowIfNull(x, nameof(x))|};
        Console.WriteLine(x);
    }
}";
            const string fixedCode = @"
using System;

class Test
{
    public void M(int x)
    {
        Console.WriteLine(x);
    }
}";

            await new VerifyCS.Test
            {
                TestCode = code,
                FixedCode = fixedCode,
                ExpectedDiagnostics = { NonNullableDiagnosticResult },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod]
        public async Task TwoNonNullable_FixAllRemovesBoth_Diagnostic()
        {
            const string code = @"
using System;

class Test
{
    public void M(int x, Guid y)
    {
        {|#0:ArgumentNullException.ThrowIfNull(x)|};
        {|#1:ArgumentNullException.ThrowIfNull(y)|};
        Console.WriteLine(x);
    }
}";
            const string fixedCode = @"
using System;

class Test
{
    public void M(int x, Guid y)
    {
        Console.WriteLine(x);
    }
}";

            await new VerifyCS.Test
            {
                TestCode = code,
                FixedCode = fixedCode,
                ExpectedDiagnostics =
                {
                    NonNullableDiagnosticResult,
                    new DiagnosticResult(DoNotPassNonNullableValueToArgumentNullExceptionThrowIfNull.DoNotPassNonNullableValueDiagnostic).WithLocation(1),
                },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod]
        public async Task TwoNullableStructs_FixAllRewritesBoth_Diagnostic()
        {
            const string code = @"
using System;

class Test
{
    public void M(int? x, Guid? y)
    {
        {|#0:ArgumentNullException.ThrowIfNull(x)|};
        {|#1:ArgumentNullException.ThrowIfNull(y)|};
        Console.WriteLine(x);
    }
}";
            const string fixedCode = @"
using System;

class Test
{
    public void M(int? x, Guid? y)
    {
        if (!x.HasValue)
        {
            throw new ArgumentNullException(nameof(x));
        }

        if (!y.HasValue)
        {
            throw new ArgumentNullException(nameof(y));
        }

        Console.WriteLine(x);
    }
}";

            await new VerifyCS.Test
            {
                TestCode = code,
                FixedCode = fixedCode,
                ExpectedDiagnostics =
                {
                    NullableDiagnosticResult,
                    new DiagnosticResult(DoNotPassNonNullableValueToArgumentNullExceptionThrowIfNull.DoNotPassNullableStructDiagnostic).WithLocation(1),
                },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod, WorkItem(56775, "https://github.com/dotnet/sdk/issues/56775")]
        public async Task NotNullable_ExpressionBodiedMethod_Diagnostic()
        {
            const string code = """
                using System;

                class Test
                {
                    public void M(int x) => {|#0:ArgumentNullException.ThrowIfNull(x)|};
                }
                """;
            const string fixedCode = """
                using System;

                class Test
                {
                    public void M(int x)
                    {
                    }
                }
                """;

            await new VerifyCS.Test
            {
                TestCode = code,
                FixedCode = fixedCode,
                ExpectedDiagnostics = { NonNullableDiagnosticResult },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod, WorkItem(56775, "https://github.com/dotnet/sdk/issues/56775")]
        public async Task NotNullable_ExpressionBodiedConstructor_Diagnostic()
        {
            const string code = """
                using System;

                class Test
                {
                    public Test(int x) => {|#0:ArgumentNullException.ThrowIfNull(x)|};
                }
                """;
            const string fixedCode = """
                using System;

                class Test
                {
                    public Test(int x)
                    {
                    }
                }
                """;

            await new VerifyCS.Test
            {
                TestCode = code,
                FixedCode = fixedCode,
                ExpectedDiagnostics = { NonNullableDiagnosticResult },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod, WorkItem(56775, "https://github.com/dotnet/sdk/issues/56775")]
        public async Task NotNullable_ExpressionBodiedDestructor_Diagnostic()
        {
            const string code = """
                using System;

                class Test
                {
                    private readonly int _x;

                    ~Test() => {|#0:ArgumentNullException.ThrowIfNull(_x)|};
                }
                """;
            const string fixedCode = """
                using System;

                class Test
                {
                    private readonly int _x;

                    ~Test()
                    {
                    }
                }
                """;

            await new VerifyCS.Test
            {
                TestCode = code,
                FixedCode = fixedCode,
                ExpectedDiagnostics = { NonNullableDiagnosticResult },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod, WorkItem(56775, "https://github.com/dotnet/sdk/issues/56775")]
        [DataRow("set")]
        [DataRow("init")]
        public async Task NotNullable_ExpressionBodiedAccessor_Diagnostic(string accessor)
        {
            var code = $$"""
                using System;

                class Test
                {
                    public int P
                    {
                        get => 0;
                        {{accessor}} => {|#0:ArgumentNullException.ThrowIfNull(value)|};
                    }
                }
                """;
            var fixedCode = $$"""
                using System;

                class Test
                {
                    public int P
                    {
                        get => 0;
                        {{accessor}}
                        {
                        }
                    }
                }
                """;

            await new VerifyCS.Test
            {
                TestCode = code,
                FixedCode = fixedCode,
                LanguageVersion = LanguageVersion.CSharp9,
                ExpectedDiagnostics = { NonNullableDiagnosticResult },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod, WorkItem(56775, "https://github.com/dotnet/sdk/issues/56775")]
        public async Task NotNullable_ExpressionBodiedIndexerAccessor_Diagnostic()
        {
            const string code = """
                using System;

                class Test
                {
                    public int this[int i]
                    {
                        get => i;
                        set => {|#0:ArgumentNullException.ThrowIfNull(value)|};
                    }
                }
                """;
            const string fixedCode = """
                using System;

                class Test
                {
                    public int this[int i]
                    {
                        get => i;
                        set
                        {
                        }
                    }
                }
                """;

            await new VerifyCS.Test
            {
                TestCode = code,
                FixedCode = fixedCode,
                ExpectedDiagnostics = { NonNullableDiagnosticResult },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod, WorkItem(56775, "https://github.com/dotnet/sdk/issues/56775")]
        public async Task NotNullable_ExpressionBodiedLocalFunction_Diagnostic()
        {
            const string code = """
                using System;

                class Test
                {
                    public void M(int x)
                    {
                        void Check(int y) => {|#0:ArgumentNullException.ThrowIfNull(y)|};
                        Check(x);
                    }
                }
                """;
            const string fixedCode = """
                using System;

                class Test
                {
                    public void M(int x)
                    {
                        void Check(int y) { }

                        Check(x);
                    }
                }
                """;

            await new VerifyCS.Test
            {
                TestCode = code,
                FixedCode = fixedCode,
                ExpectedDiagnostics = { NonNullableDiagnosticResult },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod, WorkItem(56775, "https://github.com/dotnet/sdk/issues/56775")]
        public async Task NotNullable_ExpressionBodiedMethod_TriviaIsPreserved_Diagnostic()
        {
            const string code = """
                using System;

                class Test
                {
                    // This is a method.
                    public void M(int x) => {|#0:ArgumentNullException.ThrowIfNull(x)|}; // Throw if null

                    public void N() { }
                }
                """;
            const string fixedCode = """
                using System;

                class Test
                {
                    // This is a method.
                    public void M(int x)
                    {
                    }

                    public void N() { }
                }
                """;

            await new VerifyCS.Test
            {
                TestCode = code,
                FixedCode = fixedCode,
                ExpectedDiagnostics = { NonNullableDiagnosticResult },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod, WorkItem(56775, "https://github.com/dotnet/sdk/issues/56775")]
        public async Task Nullable_ExpressionBodiedMethod_Diagnostic()
        {
            const string code = """
                using System;

                class Test
                {
                    public void M(int? x) => {|#0:ArgumentNullException.ThrowIfNull(x)|};
                }
                """;
            const string fixedCode = """
                using System;

                class Test
                {
                    public void M(int? x)
                    {
                        if (!x.HasValue)
                        {
                            throw new ArgumentNullException(nameof(x));
                        }
                    }
                }
                """;

            await new VerifyCS.Test
            {
                TestCode = code,
                FixedCode = fixedCode,
                ExpectedDiagnostics = { NullableDiagnosticResult },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod, WorkItem(56775, "https://github.com/dotnet/sdk/issues/56775")]
        public async Task NotNullable_ExpressionBodiedLambda_Diagnostic()
        {
            const string code = """
                using System;

                class Test
                {
                    public void M()
                    {
                        Action<int> check = y => {|#0:ArgumentNullException.ThrowIfNull(y)|};
                        check(0);
                    }
                }
                """;

            await new VerifyCS.Test
            {
                TestCode = code,
                FixedCode = code,
                ExpectedDiagnostics = { NonNullableDiagnosticResult },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod, WorkItem(56775, "https://github.com/dotnet/sdk/issues/56775")]
        public async Task NotNullable_FixAllSkipsExpressionBodiedLambda_Diagnostic()
        {
            const string code = """
                using System;

                class Test
                {
                    public void M(int x) => {|#0:ArgumentNullException.ThrowIfNull(x)|};

                    public void N()
                    {
                        Action<int> check = y => {|#1:ArgumentNullException.ThrowIfNull(y)|};
                        check(0);
                    }
                }
                """;
            const string fixedCode = """
                using System;

                class Test
                {
                    public void M(int x)
                    {
                    }

                    public void N()
                    {
                        Action<int> check = y => {|#0:ArgumentNullException.ThrowIfNull(y)|};
                        check(0);
                    }
                }
                """;

            await new VerifyCS.Test
            {
                TestState =
                {
                    Sources = { code },
                    ExpectedDiagnostics =
                    {
                        NonNullableDiagnosticResult,
                        new DiagnosticResult(DoNotPassNonNullableValueToArgumentNullExceptionThrowIfNull.DoNotPassNonNullableValueDiagnostic).WithLocation(1),
                    },
                },
                FixedState =
                {
                    Sources = { fixedCode },
                    ExpectedDiagnostics = { NonNullableDiagnosticResult },
                },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod, WorkItem(56775, "https://github.com/dotnet/sdk/issues/56775")]
        [DataRow("x", "x", "nameof(x)")]
        [DataRow("_field", "_field", "nameof(_field)")]
        [DataRow("this._field", "_field", "\"this._field\"")]
        [DataRow("h.Value", "h.Value", "\"h.Value\"")]
        [DataRow("h?.Other", "(h?.Other)", "\"h?.Other\"")]
        [DataRow("h.GetValue()", "h.GetValue()", "\"h.GetValue()\"")]
        [DataRow("(long?)x", "((long?)x)", "\"(long?)x\"")]
        [DataRow("h.Value, nameof(h)", "h.Value", "nameof(h)")]
        [DataRow("h.Value, \"other\"", "h.Value", "\"other\"")]
        [DataRow("x, null", "x", "null")]
        [DataRow("argument: x, paramName: \"other\"", "x", "\"other\"")]
        public async Task Nullable_ParamNameIsKept_Diagnostic(string arguments, string checkedValue, string paramName)
        {
            var code = $$"""
                using System;

                class Test
                {
                    private int? _field;

                    public void M(int? x, Holder h)
                    {
                        {|#0:ArgumentNullException.ThrowIfNull({{arguments}})|};
                    }
                }

                class Holder
                {
                    public int? Value { get; set; }

                    public int Other { get; set; }

                    public int? GetValue() => Value;
                }
                """;
            var fixedCode = $$"""
                using System;

                class Test
                {
                    private int? _field;

                    public void M(int? x, Holder h)
                    {
                        if (!{{checkedValue}}.HasValue)
                        {
                            throw new ArgumentNullException({{paramName}});
                        }
                    }
                }

                class Holder
                {
                    public int? Value { get; set; }

                    public int Other { get; set; }

                    public int? GetValue() => Value;
                }
                """;

            await new VerifyCS.Test
            {
                TestCode = code,
                FixedCode = fixedCode,
                ExpectedDiagnostics = { NullableDiagnosticResult },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod, WorkItem(56775, "https://github.com/dotnet/sdk/issues/56775")]
        public async Task Nullable_ParamNameWithSideEffect_Diagnostic()
        {
            const string code = """
                using System;

                class Test
                {
                    private int _count;

                    public void M(int? x)
                    {
                        {|#0:ArgumentNullException.ThrowIfNull(x, NextName())|};
                    }

                    private string NextName() => $"x{_count++}";
                }
                """;

            await new VerifyCS.Test
            {
                TestCode = code,
                FixedCode = code,
                ExpectedDiagnostics = { NullableDiagnosticResult },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod, WorkItem(56775, "https://github.com/dotnet/sdk/issues/56775")]
        public async Task Nullable_QualifiedCallWithoutUsing_Diagnostic()
        {
            const string code = """
                class Test
                {
                    public void M(int? x)
                    {
                        {|#0:System.ArgumentNullException.ThrowIfNull(x)|};
                    }
                }
                """;
            const string fixedCode = """
                class Test
                {
                    public void M(int? x)
                    {
                        if (!x.HasValue)
                        {
                            throw new System.ArgumentNullException(nameof(x));
                        }
                    }
                }
                """;

            await new VerifyCS.Test
            {
                TestCode = code,
                FixedCode = fixedCode,
                ExpectedDiagnostics = { NullableDiagnosticResult },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod, WorkItem(56775, "https://github.com/dotnet/sdk/issues/56775")]
        public async Task Nullable_CastToObject_Diagnostic()
        {
            const string code = """
                using System;

                class Test
                {
                    public void M(int? x)
                    {
                        {|#0:ArgumentNullException.ThrowIfNull((object)x)|};
                    }
                }
                """;

            await new VerifyCS.Test
            {
                TestCode = code,
                FixedCode = code,
                ExpectedDiagnostics = { NullableDiagnosticResult },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod, WorkItem(56775, "https://github.com/dotnet/sdk/issues/56775")]
        [CombinatorialData]
        public async Task NotNullable_ArgumentWithSideEffect_Diagnostic(
            [CombinatorialValues(
                "++_count",
                "_count--",
                "_count = 1",
                "_count += 1",
                "Next()",
                "new Uri(NextName())",
                "_count, NextName()",
                "await _task",
                "_nullable ?? throw new InvalidOperationException()",
                "1 + (int)_dynamic.Next()")] string arguments,
            bool expressionBody)
        {
            var call = $"{{|#0:ArgumentNullException.ThrowIfNull({arguments})|}};";
            var body = expressionBody ? $"=> {call}" : $"{{ {call} }}";
            var code = $$"""
                using System;
                using System.Threading.Tasks;

                class Test
                {
                    private int _count;
                    private int? _nullable;
                    private Task<int> _task;
                    private dynamic _dynamic;

                    public async Task M() {{body}}

                    private int Next() => _count++;

                    private string NextName() => $"http://localhost/{_count++}";
                }
                """;

            await new VerifyCS.Test
            {
                TestCode = code,
                FixedCode = code,
                ExpectedDiagnostics = { NonNullableDiagnosticResult },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod, WorkItem(56775, "https://github.com/dotnet/sdk/issues/56775")]
        public async Task NotNullable_FunctionPointerCall_Diagnostic()
        {
            const string code = """
                using System;

                unsafe class Test
                {
                    public void M(delegate*<int> next)
                    {
                        {|#0:ArgumentNullException.ThrowIfNull(next())|};
                    }
                }
                """;

            await new VerifyCS.Test
            {
                TestCode = code,
                FixedCode = code,
                LanguageVersion = LanguageVersion.CSharp9,
                ExpectedDiagnostics = { NonNullableDiagnosticResult },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60,
                SolutionTransforms =
                {
                    (solution, projectId) => solution.WithProjectCompilationOptions(
                        projectId,
                        ((CSharpCompilationOptions)solution.GetProject(projectId).CompilationOptions).WithAllowUnsafe(true))
                }
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod, WorkItem(56775, "https://github.com/dotnet/sdk/issues/56775")]
        [DataRow("_count + 1")]
        [DataRow("_items[0]")]
        [DataRow("_items.Length")]
        [DataRow("(_count, 1)")]
        [DataRow("new { Count = _count }.Count")]
        [DataRow("new Holder { Value = _count }.Value")]
        public async Task NotNullable_ArgumentWithoutSideEffect_Diagnostic(string argument)
        {
            var code = $$"""
                using System;

                class Test
                {
                    private int _count;
                    private int[] _items;

                    public void M()
                    {
                        {|#0:ArgumentNullException.ThrowIfNull({{argument}})|};
                    }
                }

                class Holder
                {
                    public int Value { get; set; }
                }
                """;
            const string fixedCode = """
                using System;

                class Test
                {
                    private int _count;
                    private int[] _items;

                    public void M()
                    {
                    }
                }

                class Holder
                {
                    public int Value { get; set; }
                }
                """;

            await new VerifyCS.Test
            {
                TestCode = code,
                FixedCode = fixedCode,
                ExpectedDiagnostics = { NonNullableDiagnosticResult },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod, WorkItem(56775, "https://github.com/dotnet/sdk/issues/56775")]
        [DataRow("int")]
        [DataRow("int?")]
        public async Task ExpressionBodyInsideDirective_Diagnostic(string type)
        {
            var code = $$"""
                using System;

                class Test
                {
                    public void M({{type}} x)
                #if !OTHER
                        => {|#0:ArgumentNullException.ThrowIfNull(x)|};
                #else
                        => Console.WriteLine(x);
                #endif
                }
                """;

            await new VerifyCS.Test
            {
                TestCode = code,
                FixedCode = code,
                ExpectedDiagnostics = { type == "int" ? NonNullableDiagnosticResult : NullableDiagnosticResult },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod, WorkItem(56775, "https://github.com/dotnet/sdk/issues/56775")]
        [DataRow("int")]
        [DataRow("int?")]
        public async Task ExpressionBodyWithDirectiveBeforeSemicolon_Diagnostic(string type)
        {
            var code = $$"""
                using System;

                class Test
                {
                    public void M({{type}} x) => {|#0:ArgumentNullException.ThrowIfNull(x)|}
                #if !OTHER
                        ;
                #else
                        .ToString();
                #endif
                }
                """;

            await new VerifyCS.Test
            {
                TestCode = code,
                FixedCode = code,
                ExpectedDiagnostics = { type == "int" ? NonNullableDiagnosticResult : NullableDiagnosticResult },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod, WorkItem(56775, "https://github.com/dotnet/sdk/issues/56775")]
        [DataRow("int")]
        [DataRow("int?")]
        public async Task StatementWithDirective_Diagnostic(string type)
        {
            var code = $$"""
                using System;

                class Test
                {
                    public void M({{type}} x)
                    {
                #if !OTHER
                        {|#0:ArgumentNullException.ThrowIfNull(x)|};
                #else
                        Console.WriteLine(x);
                #endif
                    }
                }
                """;

            await new VerifyCS.Test
            {
                TestCode = code,
                FixedCode = code,
                ExpectedDiagnostics = { type == "int" ? NonNullableDiagnosticResult : NullableDiagnosticResult },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod, WorkItem(56775, "https://github.com/dotnet/sdk/issues/56775")]
        public async Task NotNullable_StatementBeforeDirective_Diagnostic()
        {
            const string code = """
                using System;

                class Test
                {
                    public void M(int x)
                    {
                #if !OTHER
                        Console.WriteLine(x);
                        {|#0:ArgumentNullException.ThrowIfNull(x)|};
                #endif
                    }
                }
                """;
            const string fixedCode = """
                using System;

                class Test
                {
                    public void M(int x)
                    {
                #if !OTHER
                        Console.WriteLine(x);
                #endif
                    }
                }
                """;

            await new VerifyCS.Test
            {
                TestCode = code,
                FixedCode = fixedCode,
                ExpectedDiagnostics = { NonNullableDiagnosticResult },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod, WorkItem(56775, "https://github.com/dotnet/sdk/issues/56775")]
        [DataRow("if (c)")]
        [DataRow("if (c) Console.WriteLine(); else")]
        [DataRow("while (c)")]
        [DataRow("foreach (var item in items)")]
        [DataRow("using (d)")]
        [DataRow("lock (d)")]
        public async Task NotNullable_EmbeddedStatement_Diagnostic(string owner)
        {
            var code = $$"""
                using System;

                class Test
                {
                    public void M(int x, bool c, int[] items, IDisposable d)
                    {
                        {{owner}}
                            {|#0:ArgumentNullException.ThrowIfNull(x)|};
                    }
                }
                """;
            var fixedCode = $$"""
                using System;

                class Test
                {
                    public void M(int x, bool c, int[] items, IDisposable d)
                    {
                        {{owner}}
                        {
                        }
                    }
                }
                """;

            await new VerifyCS.Test
            {
                TestCode = code,
                FixedCode = fixedCode,
                ExpectedDiagnostics = { NonNullableDiagnosticResult },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod, WorkItem(56775, "https://github.com/dotnet/sdk/issues/56775")]
        [DataRow("if (c)")]
        [DataRow("if (c) Console.WriteLine(); else")]
        [DataRow("while (c)")]
        [DataRow("foreach (var item in items)")]
        [DataRow("using (d)")]
        [DataRow("lock (d)")]
        public async Task Nullable_EmbeddedStatement_Diagnostic(string owner)
        {
            var code = $$"""
                using System;

                class Test
                {
                    public void M(int? x, bool c, int[] items, IDisposable d)
                    {
                        {{owner}}
                            {|#0:ArgumentNullException.ThrowIfNull(x)|};
                    }
                }
                """;
            var fixedCode = $$"""
                using System;

                class Test
                {
                    public void M(int? x, bool c, int[] items, IDisposable d)
                    {
                        {{owner}}
                        {
                            if (!x.HasValue)
                            {
                                throw new ArgumentNullException(nameof(x));
                            }
                        }
                    }
                }
                """;

            await new VerifyCS.Test
            {
                TestCode = code,
                FixedCode = fixedCode,
                ExpectedDiagnostics = { NullableDiagnosticResult },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod, WorkItem(56775, "https://github.com/dotnet/sdk/issues/56775")]
        public async Task Nullable_EmbeddedStatementBeforeElse_Diagnostic()
        {
            const string code = """
                using System;

                class Test
                {
                    public void M(int? x, bool c)
                    {
                        if (c)
                            {|#0:ArgumentNullException.ThrowIfNull(x)|};
                        else
                            Console.WriteLine();
                    }
                }
                """;
            const string fixedCode = """
                using System;

                class Test
                {
                    public void M(int? x, bool c)
                    {
                        if (c)
                        {
                            if (!x.HasValue)
                            {
                                throw new ArgumentNullException(nameof(x));
                            }
                        }
                        else
                            Console.WriteLine();
                    }
                }
                """;

            await new VerifyCS.Test
            {
                TestCode = code,
                FixedCode = fixedCode,
                ExpectedDiagnostics = { NullableDiagnosticResult },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod, WorkItem(56775, "https://github.com/dotnet/sdk/issues/56775")]
        public async Task NotNullable_LabeledStatement_Diagnostic()
        {
            const string code = """
                using System;

                class Test
                {
                    public void M(int x)
                    {
                        goto done;
                    done:
                        {|#0:ArgumentNullException.ThrowIfNull(x)|};
                    }
                }
                """;
            const string fixedCode = """
                using System;

                class Test
                {
                    public void M(int x)
                    {
                        goto done;
                    done:
                        {
                        }
                    }
                }
                """;

            await new VerifyCS.Test
            {
                TestCode = code,
                FixedCode = fixedCode,
                ExpectedDiagnostics = { NonNullableDiagnosticResult },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod, WorkItem(56775, "https://github.com/dotnet/sdk/issues/56775")]
        public async Task NotNullable_FixAllWithEmbeddedStatement_Diagnostic()
        {
            const string code = """
                using System;

                class Test
                {
                    public void M(int x, bool c)
                    {
                        {|#0:ArgumentNullException.ThrowIfNull(x)|};
                        if (c)
                            {|#1:ArgumentNullException.ThrowIfNull(x)|};
                        else
                            {|#2:ArgumentNullException.ThrowIfNull(x)|};
                        Console.WriteLine(x);
                    }
                }
                """;
            const string fixedCode = """
                using System;

                class Test
                {
                    public void M(int x, bool c)
                    {
                        if (c)
                        {
                        }
                        else
                        {
                        }

                        Console.WriteLine(x);
                    }
                }
                """;

            await new VerifyCS.Test
            {
                TestCode = code,
                FixedCode = fixedCode,
                ExpectedDiagnostics =
                {
                    NonNullableDiagnosticResult,
                    new DiagnosticResult(DoNotPassNonNullableValueToArgumentNullExceptionThrowIfNull.DoNotPassNonNullableValueDiagnostic).WithLocation(1),
                    new DiagnosticResult(DoNotPassNonNullableValueToArgumentNullExceptionThrowIfNull.DoNotPassNonNullableValueDiagnostic).WithLocation(2),
                },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod, WorkItem(56775, "https://github.com/dotnet/sdk/issues/56775")]
        public async Task NotNullable_SwitchSection_Diagnostic()
        {
            const string code = """
                using System;

                class Test
                {
                    public void M(int x)
                    {
                        switch (x)
                        {
                            case 1:
                                {|#0:ArgumentNullException.ThrowIfNull(x)|};
                                break;
                        }
                    }
                }
                """;
            const string fixedCode = """
                using System;

                class Test
                {
                    public void M(int x)
                    {
                        switch (x)
                        {
                            case 1:
                                break;
                        }
                    }
                }
                """;

            await new VerifyCS.Test
            {
                TestCode = code,
                FixedCode = fixedCode,
                ExpectedDiagnostics = { NonNullableDiagnosticResult },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod, WorkItem(56775, "https://github.com/dotnet/sdk/issues/56775")]
        public async Task NotNullable_TopLevelStatement_Diagnostic()
        {
            const string code = """
                using System;

                int x = args.Length;
                {|#0:ArgumentNullException.ThrowIfNull(x)|};
                Console.WriteLine(x);
                """;
            const string fixedCode = """
                using System;

                int x = args.Length;
                Console.WriteLine(x);
                """;

            await new VerifyCS.Test
            {
                TestState = { Sources = { code }, OutputKind = OutputKind.ConsoleApplication },
                FixedCode = fixedCode,
                LanguageVersion = LanguageVersion.CSharp9,
                ExpectedDiagnostics = { NonNullableDiagnosticResult },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod, WorkItem(56775, "https://github.com/dotnet/sdk/issues/56775")]
        [DataRow("int", "{|#0:ArgumentNullException.ThrowIfNull(x)|}; c;")]
        [DataRow("int", "; c; {|#0:ArgumentNullException.ThrowIfNull(x)|}")]
        [DataRow("int?", "{|#0:ArgumentNullException.ThrowIfNull(x)|}; c;")]
        [DataRow("int?", "; c; {|#0:ArgumentNullException.ThrowIfNull(x)|}")]
        public async Task ForStatementHeader_Diagnostic(string type, string header)
        {
            var code = $$"""
                using System;

                class Test
                {
                    public void M({{type}} x, bool c)
                    {
                        for ({{header}})
                        {
                        }
                    }
                }
                """;

            await new VerifyCS.Test
            {
                TestCode = code,
                FixedCode = code,
                ExpectedDiagnostics = { type == "int" ? NonNullableDiagnosticResult : NullableDiagnosticResult },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        #endregion

        #region No diagnostic

        [TestMethod]
        [DataRow("int")]
        [DataRow("int?")]
        [DataRow("System.Guid")]
        [DataRow("System.Guid?")]
        [DataRow("bool")]
        [DataRow("bool?")]
        [DataRow("MyStruct")]
        [DataRow("MyStruct?")]
        public async Task CustomThrowIfNull_NoDiagnostic(string type)
        {
            var code = $@"
#nullable enable
public class Test
{{
    public Test({type} x)
    {{
        ArgumentNullException.ThrowIfNull(x);
        System.Console.WriteLine(x);
    }}
}}

public class ArgumentNullException {{
    public static void ThrowIfNull(object? value) => throw null!;
}}

public struct MyStruct {{}}";

            await new VerifyCS.Test
            {
                TestCode = code,
                LanguageVersion = LanguageVersion.CSharp8,
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod]
        [DataRow("string")]
        [DataRow("string?")]
        [DataRow("int[]")]
        [DataRow("int[]?")]
        [DataRow("Random")]
        [DataRow("Random?")]
        [DataRow("System.Net.Http.HttpClient")]
        [DataRow("System.Net.Http.HttpClient?")]
        public async Task ReferenceTypes_NoDiagnostic(string type)
        {
            var code = $@"
using System;

#nullable enable
public class Test
{{
    public Test({type} x)
    {{
        ArgumentNullException.ThrowIfNull(x);
        Console.WriteLine(x);
    }}
}}";

            await new VerifyCS.Test
            {
                TestCode = code,
                LanguageVersion = LanguageVersion.CSharp8,
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod]
        public async Task Record_NoDiagnostic()
        {
            const string code = @"
using System;

public class Test
{
    public Test(MyRecord x)
    {
        global::System.ArgumentNullException.ThrowIfNull(x);
        Console.WriteLine(x);
    }
}

public record MyRecord;";

            await new VerifyCS.Test
            {
                TestCode = code,
                LanguageVersion = LanguageVersion.CSharp9,
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod]
        [DataRow("")]
        [DataRow("where T : notnull")]
        [DataRow("where T : class")]
        public async Task Generics_NoDiagnostic(string whereClause)
        {
            var code = $@"
using System;

class Test
{{
    public void M<T>(T x) {whereClause}
    {{
        ArgumentNullException.ThrowIfNull(x);
    }}
}}";

            await new VerifyCS.Test
            {
                TestCode = code,
                LanguageVersion = LanguageVersion.CSharp8,
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        #endregion

        #endregion

        #region VB

        #region Diagnostic

        [TestMethod]
        [DataRow("Int32")]
        [DataRow("Guid")]
        [DataRow("Boolean")]
        public async Task Vb_NotNullable_PassedInConstructor_Diagnostic(string type)
        {
            var code = $@"
Imports System

Public Class Test
    Public Sub Test(x As {type})
        {{|#0:ArgumentNullException.ThrowIfNull(x)|}}
        Console.WriteLine(x)
    End Sub
End Class
";
            var fixedCode = $@"
Imports System

Public Class Test
    Public Sub Test(x As {type})
        Console.WriteLine(x)
    End Sub
End Class
";

            await new VerifyVB.Test
            {
                TestCode = code,
                FixedCode = fixedCode,
                ExpectedDiagnostics = { NonNullableDiagnosticResult },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod]
        [DataRow("Int32")]
        [DataRow("Guid")]
        [DataRow("Boolean")]
        public async Task Vb_Nullable_PassedInConstructor_Diagnostic(string type)
        {
            var code = $@"
Imports System

Public Class Test
    Public Sub Test(x As {type}?)
       {{|#0:ArgumentNullException.ThrowIfNull(x)|}}
        Console.WriteLine(x)
    End Sub
End Class";
            var fixedCode = $@"
Imports System

Public Class Test
    Public Sub Test(x As {type}?)
        If Not x.HasValue Then
            Throw New ArgumentNullException(NameOf(x))
        End If

        Console.WriteLine(x)
    End Sub
End Class";

            await new VerifyVB.Test
            {
                TestCode = code,
                FixedCode = fixedCode,
                ExpectedDiagnostics = { NullableDiagnosticResult },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod]
        [DataRow("Int32")]
        [DataRow("Guid")]
        [DataRow("Boolean")]
        public async Task Vb_NotNullable_PassedAsLocalVariable_Diagnostic(string type)
        {
            var code = $@"
Imports System

Public Class Test
    Public Sub Run()
        Dim x As {type} = Nothing
        {{|#0:ArgumentNullException.ThrowIfNull(x)|}}
        Console.WriteLine(x)
    End Sub
End Class";
            var fixedCode = $@"
Imports System

Public Class Test
    Public Sub Run()
        Dim x As {type} = Nothing
        Console.WriteLine(x)
    End Sub
End Class";

            await new VerifyVB.Test
            {
                TestCode = code,
                FixedCode = fixedCode,
                ExpectedDiagnostics = { NonNullableDiagnosticResult },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod]
        [DataRow("Int32")]
        [DataRow("Guid")]
        [DataRow("Boolean")]
        public async Task Vb_Nullable_PassedAsLocalVariable_Diagnostic(string type)
        {
            var code = $@"
Imports System

Public Class Test
    Public Sub Run()
        Dim x As {type}? = Nothing
        {{|#0:ArgumentNullException.ThrowIfNull(x)|}}
        Console.WriteLine(x)
    End Sub
End Class";
            var fixedCode = $@"
Imports System

Public Class Test
    Public Sub Run()
        Dim x As {type}? = Nothing

        If Not x.HasValue Then
            Throw New ArgumentNullException(NameOf(x))
        End If

        Console.WriteLine(x)
    End Sub
End Class";

            await new VerifyVB.Test
            {
                TestCode = code,
                FixedCode = fixedCode,
                ExpectedDiagnostics = { NullableDiagnosticResult },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod]
        public async Task Vb_NotNullable_CustomStruct_Diagnostic()
        {
            const string code = @"
Imports System

Public Class Test
    Public Sub Test(x As MyStruct)
        {|#0:ArgumentNullException.ThrowIfNull(x)|}
        Console.WriteLine(x)
    End Sub
End Class

Public Structure MyStruct
End Structure";
            const string fixedCode = @"
Imports System

Public Class Test
    Public Sub Test(x As MyStruct)
        Console.WriteLine(x)
    End Sub
End Class

Public Structure MyStruct
End Structure";

            await new VerifyVB.Test
            {
                TestCode = code,
                FixedCode = fixedCode,
                ExpectedDiagnostics = { NonNullableDiagnosticResult },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod]
        public async Task Vb_Nullable_CustomStruct_Diagnostic()
        {
            const string code = @"
Imports System

Public Class Test
    Public Sub Test(x As MyStruct?)
        {|#0:ArgumentNullException.ThrowIfNull(x)|}
        Console.WriteLine(x)
    End Sub
End Class

Public Structure MyStruct
End Structure";
            const string fixedCode = @"
Imports System

Public Class Test
    Public Sub Test(x As MyStruct?)
        If Not x.HasValue Then
            Throw New ArgumentNullException(NameOf(x))
        End If

        Console.WriteLine(x)
    End Sub
End Class

Public Structure MyStruct
End Structure";

            await new VerifyVB.Test
            {
                TestCode = code,
                FixedCode = fixedCode,
                ExpectedDiagnostics = { NullableDiagnosticResult },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod]
        [CombinatorialData]
        public async Task Vb_NotNullable_FullyQualifiedExceptionName_Diagnostic([CombinatorialValues("System.Int32", "System.Guid", "System.Boolean")] string type,
            [CombinatorialValues("System.ArgumentNullException", "Global.System.ArgumentNullException")] string exceptionType)
        {
            var code = $@"
Public Class Test
    Public Sub Test(x As {type})
        {{|#0:{exceptionType}.ThrowIfNull(x)|}}
        System.Console.WriteLine(x)
    End Sub
End Class";
            var fixedCode = $@"
Public Class Test
    Public Sub Test(x As {type})
        System.Console.WriteLine(x)
    End Sub
End Class";

            await new VerifyVB.Test
            {
                TestCode = code,
                FixedCode = fixedCode,
                ExpectedDiagnostics = { NonNullableDiagnosticResult },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod]
        [CombinatorialData]
        public async Task Vb_Nullable_FullyQualifiedExceptionName_Diagnostic([CombinatorialValues("Int32", "Guid", "Boolean")] string type,
            [CombinatorialValues("System.ArgumentNullException", "Global.System.ArgumentNullException")] string exceptionType)
        {
            var code = $@"
Imports System

Public Class Test
    Public Sub Test(x As {type}?)
       {{|#0:{exceptionType}.ThrowIfNull(x)|}}
        Console.WriteLine(x)
    End Sub
End Class";
            var fixedCode = $@"
Imports System

Public Class Test
    Public Sub Test(x As {type}?)
        If Not x.HasValue Then
            Throw New ArgumentNullException(NameOf(x))
        End If

        Console.WriteLine(x)
    End Sub
End Class";

            await new VerifyVB.Test
            {
                TestCode = code,
                FixedCode = fixedCode,
                ExpectedDiagnostics = { NullableDiagnosticResult },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod]
        [DataRow("Int32")]
        [DataRow("Guid")]
        [DataRow("Boolean")]
        public async Task Vb_NotNullable_PropertyAccess_Diagnostic(string type)
        {
            var code = $@"
Imports System

Public Class Test
    Public Sub Test(x As MyType)
       {{|#0:ArgumentNullException.ThrowIfNull(x.X)|}}
        Console.WriteLine(x)
    End Sub
End Class

Public Class MyType
    Public Dim X As {type}
End Class";
            var fixedCode = $@"
Imports System

Public Class Test
    Public Sub Test(x As MyType)
        Console.WriteLine(x)
    End Sub
End Class

Public Class MyType
    Public Dim X As {type}
End Class";

            await new VerifyVB.Test
            {
                TestCode = code,
                FixedCode = fixedCode,
                ExpectedDiagnostics = { NonNullableDiagnosticResult },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod]
        [DataRow("Int32")]
        [DataRow("Guid")]
        [DataRow("Boolean")]
        public async Task Vb_Nullable_PropertyAccess_Diagnostic(string type)
        {
            var code = $@"
Imports System

Public Class Test
    Public Sub Test(x As MyType)
       {{|#0:ArgumentNullException.ThrowIfNull(x.X)|}}
        Console.WriteLine(x)
    End Sub
End Class

Public Class MyType
    Public Dim X As {type}?
End Class";
            var fixedCode = $@"
Imports System

Public Class Test
    Public Sub Test(x As MyType)
        If Not x.X.HasValue Then
            Throw New ArgumentNullException(""x.X"")
        End If

        Console.WriteLine(x)
    End Sub
End Class

Public Class MyType
    Public Dim X As {type}?
End Class";

            await new VerifyVB.Test
            {
                TestCode = code,
                FixedCode = fixedCode,
                ExpectedDiagnostics = { NullableDiagnosticResult },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod]
        [DataRow("Int32")]
        [DataRow("Guid")]
        [DataRow("MyType")]
        public async Task Vb_Instantiation_Diagnostic(string type)
        {
            var code = $@"
Imports System

Class Test
    Sub Run()
        {{|#0:ArgumentNullException.ThrowIfNull(New {type}())|}}
    End Sub
End Class

Class MyType
End Class";
            const string fixedCode = @"
Imports System

Class Test
    Sub Run()
    End Sub
End Class

Class MyType
End Class";

            await new VerifyVB.Test
            {
                TestCode = code,
                FixedCode = fixedCode,
                ExpectedDiagnostics = { NonNullableDiagnosticResult },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod]
        [DataRow("Int32")]
        [DataRow("Guid")]
        [DataRow("MyType")]
        [DataRow("System.Net.Http.HttpClient")]
        public async Task Vb_Nameof_Diagnostic(string type)
        {
            var code = $@"
Imports System

Class Test
    Sub Run(x As {type})
        {{|#0:ArgumentNullException.ThrowIfNull(nameof(x))|}}
    End Sub
End Class

Class MyType
End Class";
            var fixedCode = $@"
Imports System

Class Test
    Sub Run(x As {type})
    End Sub
End Class

Class MyType
End Class";

            await new VerifyVB.Test
            {
                TestCode = code,
                FixedCode = fixedCode,
                ExpectedDiagnostics = { NonNullableDiagnosticResult },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod]
        public async Task Vb_Generics_Diagnostic()
        {
            const string code = @"
Imports System

Class Test
    Public Sub M(Of T As Structure)(x As T)
        {|#0:ArgumentNullException.ThrowIfNull(x)|}
    End Sub
End Class";
            const string fixedCode = @"
Imports System

Class Test
    Public Sub M(Of T As Structure)(x As T)
    End Sub
End Class";

            await new VerifyVB.Test
            {
                TestCode = code,
                FixedCode = fixedCode,
                ExpectedDiagnostics = { NonNullableDiagnosticResult },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod]
        public async Task Vb_Initializer_Diagnostic()
        {
            const string code = @"
Imports System

Class Test
    Sub Run()
        {|#0:ArgumentNullException.ThrowIfNull(new MyType With { .Name = ""Test"" })|}
    End Sub
End Class

Class MyType
    Public Property Name As String
End Class";
            const string fixedCode = @"
Imports System

Class Test
    Sub Run()
    End Sub
End Class

Class MyType
    Public Property Name As String
End Class";

            await new VerifyVB.Test
            {
                TestCode = code,
                FixedCode = fixedCode,
                ExpectedDiagnostics = { NonNullableDiagnosticResult },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod]
        public async Task Vb_CollectionInitializer_Diagnostic()
        {
            const string code = @"
Imports System
Imports System.Collections.Generic

Class Test
    Sub Run()
        {|#0:ArgumentNullException.ThrowIfNull(new List(Of Int32) From { 1, 2, 3 })|}
    End Sub
End Class";
            const string fixedCode = @"
Imports System
Imports System.Collections.Generic

Class Test
    Sub Run()
    End Sub
End Class";

            await new VerifyVB.Test
            {
                TestCode = code,
                FixedCode = fixedCode,
                ExpectedDiagnostics = { NonNullableDiagnosticResult },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod]
        public async Task Vb_TwoNonNullable_FixAllRemovesBoth_Diagnostic()
        {
            const string code = @"
Imports System

Public Class Test
    Public Sub Run(x As Int32, y As Guid)
        {|#0:ArgumentNullException.ThrowIfNull(x)|}
        {|#1:ArgumentNullException.ThrowIfNull(y)|}
        Console.WriteLine(x)
    End Sub
End Class";
            const string fixedCode = @"
Imports System

Public Class Test
    Public Sub Run(x As Int32, y As Guid)
        Console.WriteLine(x)
    End Sub
End Class";

            await new VerifyVB.Test
            {
                TestCode = code,
                FixedCode = fixedCode,
                ExpectedDiagnostics =
                {
                    NonNullableDiagnosticResult,
                    new DiagnosticResult(DoNotPassNonNullableValueToArgumentNullExceptionThrowIfNull.DoNotPassNonNullableValueDiagnostic).WithLocation(1),
                },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod]
        public async Task Vb_TwoNullableStructs_FixAllRewritesBoth_Diagnostic()
        {
            const string code = @"
Imports System

Public Class Test
    Public Sub Run(x As Int32?, y As Guid?)
        {|#0:ArgumentNullException.ThrowIfNull(x)|}
        {|#1:ArgumentNullException.ThrowIfNull(y)|}
        Console.WriteLine(x)
    End Sub
End Class";
            const string fixedCode = @"
Imports System

Public Class Test
    Public Sub Run(x As Int32?, y As Guid?)
        If Not x.HasValue Then
            Throw New ArgumentNullException(NameOf(x))
        End If

        If Not y.HasValue Then
            Throw New ArgumentNullException(NameOf(y))
        End If

        Console.WriteLine(x)
    End Sub
End Class";

            await new VerifyVB.Test
            {
                TestCode = code,
                FixedCode = fixedCode,
                ExpectedDiagnostics =
                {
                    NullableDiagnosticResult,
                    new DiagnosticResult(DoNotPassNonNullableValueToArgumentNullExceptionThrowIfNull.DoNotPassNullableStructDiagnostic).WithLocation(1),
                },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod, WorkItem(56775, "https://github.com/dotnet/sdk/issues/56775")]
        public async Task Vb_NotNullable_SingleLineLambda_Diagnostic()
        {
            const string code = """
                Imports System

                Class Test
                    Sub Run()
                        Dim check As Action(Of Int32) = Sub(y) {|#0:ArgumentNullException.ThrowIfNull(y)|}
                        check(0)
                    End Sub
                End Class
                """;

            await new VerifyVB.Test
            {
                TestCode = code,
                FixedCode = code,
                ExpectedDiagnostics = { NonNullableDiagnosticResult },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod, WorkItem(56775, "https://github.com/dotnet/sdk/issues/56775")]
        [DataRow("x", "x", "NameOf(x)")]
        [DataRow("h.Value", "h.Value", "\"h.Value\"")]
        [DataRow("h.GetValue()", "h.GetValue()", "\"h.GetValue()\"")]
        [DataRow("h.Value, NameOf(h)", "h.Value", "NameOf(h)")]
        [DataRow("h.Value, \"other\"", "h.Value", "\"other\"")]
        public async Task Vb_Nullable_ParamNameIsKept_Diagnostic(string arguments, string checkedValue, string paramName)
        {
            var code = $$"""
                Imports System

                Class Test
                    Public Sub M(x As Integer?, h As Holder)
                        {|#0:ArgumentNullException.ThrowIfNull({{arguments}})|}
                    End Sub
                End Class

                Class Holder
                    Public Value As Integer?

                    Public Function GetValue() As Integer?
                        Return Value
                    End Function
                End Class
                """;
            var fixedCode = $"""
                Imports System

                Class Test
                    Public Sub M(x As Integer?, h As Holder)
                        If Not {checkedValue}.HasValue Then
                            Throw New ArgumentNullException({paramName})
                        End If
                    End Sub
                End Class

                Class Holder
                    Public Value As Integer?

                    Public Function GetValue() As Integer?
                        Return Value
                    End Function
                End Class
                """;

            await new VerifyVB.Test
            {
                TestCode = code,
                FixedCode = fixedCode,
                ExpectedDiagnostics = { NullableDiagnosticResult },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod, WorkItem(56775, "https://github.com/dotnet/sdk/issues/56775")]
        public async Task Vb_Nullable_QualifiedCallWithoutImports_Diagnostic()
        {
            const string code = """
                Class Test
                    Public Sub M(x As Integer?)
                        {|#0:System.ArgumentNullException.ThrowIfNull(x)|}
                    End Sub
                End Class
                """;
            const string fixedCode = """
                Class Test
                    Public Sub M(x As Integer?)
                        If Not x.HasValue Then
                            Throw New System.ArgumentNullException(NameOf(x))
                        End If
                    End Sub
                End Class
                """;

            await new VerifyVB.Test
            {
                TestCode = code,
                FixedCode = fixedCode,
                ExpectedDiagnostics = { NullableDiagnosticResult },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod, WorkItem(56775, "https://github.com/dotnet/sdk/issues/56775")]
        public async Task Vb_Nullable_CastToObject_Diagnostic()
        {
            const string code = """
                Imports System

                Class Test
                    Public Sub M(x As Integer?)
                        {|#0:ArgumentNullException.ThrowIfNull(CType(x, Object))|}
                    End Sub
                End Class
                """;

            await new VerifyVB.Test
            {
                TestCode = code,
                FixedCode = code,
                ExpectedDiagnostics = { NullableDiagnosticResult },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod, WorkItem(56775, "https://github.com/dotnet/sdk/issues/56775")]
        public async Task Vb_NotNullable_ArgumentWithSideEffect_Diagnostic()
        {
            const string code = """
                Imports System

                Class Test
                    Private _count As Integer

                    Public Sub M()
                        {|#0:ArgumentNullException.ThrowIfNull(NextValue())|}
                    End Sub

                    Private Function NextValue() As Integer
                        _count += 1
                        Return _count
                    End Function
                End Class
                """;

            await new VerifyVB.Test
            {
                TestCode = code,
                FixedCode = code,
                ExpectedDiagnostics = { NonNullableDiagnosticResult },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod, WorkItem(56775, "https://github.com/dotnet/sdk/issues/56775")]
        [DataRow("Integer")]
        [DataRow("Integer?")]
        public async Task Vb_StatementWithDirective_Diagnostic(string type)
        {
            var code = $$"""
                Imports System

                Class Test
                    Public Sub M(x As {{type}})
                #If Not OTHER Then
                        {|#0:ArgumentNullException.ThrowIfNull(x)|}
                #Else
                        Console.WriteLine(x)
                #End If
                    End Sub
                End Class
                """;

            await new VerifyVB.Test
            {
                TestCode = code,
                FixedCode = code,
                ExpectedDiagnostics = { type == "Integer" ? NonNullableDiagnosticResult : NullableDiagnosticResult },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod, WorkItem(56775, "https://github.com/dotnet/sdk/issues/56775")]
        [DataRow("Integer", "If c Then {|#0:ArgumentNullException.ThrowIfNull(x)|}")]
        [DataRow("Integer", "If c Then Console.WriteLine() Else {|#0:ArgumentNullException.ThrowIfNull(x)|}")]
        [DataRow("Integer?", "If c Then {|#0:ArgumentNullException.ThrowIfNull(x)|}")]
        [DataRow("Integer?", "If c Then Console.WriteLine() Else {|#0:ArgumentNullException.ThrowIfNull(x)|}")]
        public async Task Vb_SingleLineIf_Diagnostic(string type, string statement)
        {
            var code = $"""
                Imports System

                Class Test
                    Sub M(x As {type}, c As Boolean)
                        {statement}
                    End Sub
                End Class
                """;

            await new VerifyVB.Test
            {
                TestCode = code,
                FixedCode = code,
                ExpectedDiagnostics = { type == "Integer" ? NonNullableDiagnosticResult : NullableDiagnosticResult },
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        #endregion

        #region No diagnostic

        [TestMethod]
        [DataRow("System.Int32")]
        [DataRow("System.Int32?")]
        [DataRow("System.Guid")]
        [DataRow("System.Guid?")]
        [DataRow("System.Boolean")]
        [DataRow("System.Boolean?")]
        [DataRow("MyStruct")]
        [DataRow("MyStruct?")]
        public async Task Vb_CustomThrowIfNull_NoDiagnostic(string type)
        {
            var code = $@"
Public Class Test
    Public Sub Test(x As {type})
        ArgumentNullException.ThrowIfNull(x)
        System.Console.WriteLine(x)
    End Sub
End Class

Public Class ArgumentNullException
    Public Shared Sub ThrowIfNull(value As Object)
        Throw New System.Exception()
    End Sub
End Class

Public Structure MyStruct
End Structure";

            await new VerifyVB.Test
            {
                TestCode = code,
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod]
        [DataRow("String")]
        [DataRow("Int32()")]
        [DataRow("Random")]
        [DataRow("System.Net.Http.HttpClient")]
        public async Task Vb_ReferenceTypes_NoDiagnostic(string type)
        {
            var code = $@"
Imports System

Public Class Test
    Public Sub Test(x As {type})
        ArgumentNullException.ThrowIfNull(x)
        Console.WriteLine(x)
    End Sub
End Class";

            await new VerifyVB.Test
            {
                TestCode = code,
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod]
        [DataRow("")]
        [DataRow("As Class")]
        public async Task Vb_Generics_NoDiagnostic(string whereClause)
        {
            var code = $@"
Imports System

Class Test
    Public Sub M(Of T {whereClause})(x As T)
        ArgumentNullException.ThrowIfNull(x)
    End Sub
End Class";

            await new VerifyVB.Test
            {
                TestCode = code,
                ReferenceAssemblies = ReferenceAssemblies.Net.Net60
            }.RunAsync(CancellationToken.None);
        }

        #endregion

        #endregion

        private static readonly DiagnosticResult NonNullableDiagnosticResult = new DiagnosticResult(DoNotPassNonNullableValueToArgumentNullExceptionThrowIfNull.DoNotPassNonNullableValueDiagnostic)
            .WithLocation(0);

        private static readonly DiagnosticResult NullableDiagnosticResult = new DiagnosticResult(DoNotPassNonNullableValueToArgumentNullExceptionThrowIfNull.DoNotPassNullableStructDiagnostic)
            .WithLocation(0);
    }
}