// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using Test.Utilities;
using VerifyCS = Test.Utilities.CSharpCodeFixVerifier<
    Microsoft.NetCore.Analyzers.Usage.ProvideCorrectArgumentToEnumHasFlag,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;
using VerifyVB = Test.Utilities.VisualBasicCodeFixVerifier<
    Microsoft.NetCore.Analyzers.Usage.ProvideCorrectArgumentToEnumHasFlag,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;

namespace Microsoft.NetCore.Analyzers.Usage.UnitTests
{
    [TestClass]
    public class ProvideCorrectArgumentToEnumHasFlagTests
    {
        public TestContext TestContext { get; set; }

        [TestMethod]
        public async Task CA2248_EnumTypesAreDifferent_DiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;

                public class C
                {
                    [Flags]
                    public enum MyEnum { A, B, }

                    [Flags]
                    public enum OtherEnum { A, }

                    public void Method(MyEnum m)
                    {
                        {|#0:m.HasFlag(OtherEnum.A)|};
                    }
                }
                """, TestContext.CancellationToken,
                VerifyCS.Diagnostic(ProvideCorrectArgumentToEnumHasFlag.DifferentTypeRule).WithLocation(0).WithArguments("OtherEnum", "MyEnum"));

            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System

                Public Class C
                    <Flags>
                    Public Enum MyEnum
                        A
                        B
                    End Enum

                    <Flags>
                    Public Enum OtherEnum
                        A
                    End Enum

                    Public Sub Method(ByVal m As MyEnum)
                        {|#0:m.HasFlag(OtherEnum.A)|}
                    End Sub
                End Class
                """, TestContext.CancellationToken,
                VerifyVB.Diagnostic(ProvideCorrectArgumentToEnumHasFlag.DifferentTypeRule).WithLocation(0).WithArguments("OtherEnum", "MyEnum"));
        }

        [TestMethod]
        public async Task CA2248_EnumTypesAreSame_NoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;

                public class C
                {
                    [Flags]
                    public enum MyEnum { A, B, }

                    public void Method(MyEnum m)
                    {
                        m.HasFlag(MyEnum.A);
                    }
                }
                """, TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System

                Public Class C
                    <Flags>
                    Public Enum MyEnum
                        A
                        B
                    End Enum

                    Public Sub Method(ByVal m As MyEnum)
                        m.HasFlag(MyEnum.A)
                    End Sub
                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA2248_EnumTypesAreSameButNotFlag_NoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;

                public class C
                {
                    public enum MyEnum { A, B, }

                    public void Method(MyEnum m)
                    {
                        m.HasFlag(MyEnum.A);
                    }
                }
                """, TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System

                Public Class C
                    Public Enum MyEnum
                        A
                        B
                    End Enum

                    Public Sub Method(ByVal m As MyEnum)
                        m.HasFlag(MyEnum.A)
                    End Sub
                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA2248_EnumTypesAreDifferentAndNotFlags_DiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;

                public class C
                {
                    public enum MyEnum { A, B, }

                    public enum OtherEnum { A, }

                    public void Method(MyEnum m)
                    {
                        {|#0:m.HasFlag(OtherEnum.A)|};
                    }
                }
                """, TestContext.CancellationToken,
                VerifyCS.Diagnostic(ProvideCorrectArgumentToEnumHasFlag.DifferentTypeRule).WithLocation(0).WithArguments("OtherEnum", "MyEnum"));

            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System

                Public Class C
                    Public Enum MyEnum
                        A
                        B
                    End Enum

                    Public Enum OtherEnum
                        A
                    End Enum

                    Public Sub Method(ByVal m As MyEnum)
                        {|#0:m.HasFlag(OtherEnum.A)|}
                    End Sub
                End Class
                """, TestContext.CancellationToken,
                VerifyVB.Diagnostic(ProvideCorrectArgumentToEnumHasFlag.DifferentTypeRule).WithLocation(0).WithArguments("OtherEnum", "MyEnum"));
        }

        [TestMethod]
        public async Task CA2248_NullAsArgument_DiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;

                public class C
                {
                    [Flags]
                    public enum MyEnum { A, B, }

                    [Flags]
                    public enum OtherEnum { A, }

                    public void Method(MyEnum m)
                    {
                        {|#0:m.HasFlag(null)|};
                    }
                }
                """, TestContext.CancellationToken,
                VerifyCS.Diagnostic(ProvideCorrectArgumentToEnumHasFlag.DifferentTypeRule).WithLocation(0).WithArguments("<null>", "MyEnum"));

            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System

                Public Class C
                    <Flags>
                    Public Enum MyEnum
                        A
                        B
                    End Enum

                    <Flags>
                    Public Enum OtherEnum
                        A
                    End Enum

                    Public Sub Method(ByVal m As MyEnum)
                        {|#0:m.HasFlag(Nothing)|}
                    End Sub
                End Class
                """, TestContext.CancellationToken,
                VerifyVB.Diagnostic(ProvideCorrectArgumentToEnumHasFlag.DifferentTypeRule).WithLocation(0).WithArguments("<Nothing>", "MyEnum"));
        }

        [TestMethod, WorkItem(4180, "https://github.com/dotnet/roslyn-analyzers/issues/4180")]
        public async Task CA2248_GenericEnumComparison_NoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;

                public class AllEnums<T1>
                    where T1 : Enum
                {
                    private readonly T1 value;

                    public AllEnums(T1 value)
                    {
                        this.value = value;
                    }

                    public bool HaveFlag<T2>(T2 flag)
                        where T2 : struct, T1 =>
                        value.GetType() == flag.GetType()
                            && value.HasFlag(flag);
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod, WorkItem(4180, "https://github.com/dotnet/roslyn-analyzers/issues/4180")]
        public async Task CA2248_GenericEnumHasFlag_NoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;

                public class StructEnums<T1>
                        where T1 : struct, Enum
                {
                    private readonly T1 value;

                    public StructEnums(T1 value)
                    {
                        this.value = value;
                    }

                    public bool HaveFlag(T1 flag) =>
                        value.HasFlag(flag);
                }
                """, TestContext.CancellationToken);
        }
    }
}
