// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Testing;
using Test.Utilities;
using VerifyCS = Test.Utilities.CSharpCodeFixVerifier<
    Microsoft.CodeQuality.Analyzers.ApiDesignGuidelines.OverrideEqualsAndOperatorEqualsOnValueTypesAnalyzer,
    Microsoft.CodeQuality.CSharp.Analyzers.ApiDesignGuidelines.CSharpOverrideEqualsAndOperatorEqualsOnValueTypesFixer>;
using VerifyVB = Test.Utilities.VisualBasicCodeFixVerifier<
    Microsoft.CodeQuality.Analyzers.ApiDesignGuidelines.OverrideEqualsAndOperatorEqualsOnValueTypesAnalyzer,
    Microsoft.CodeQuality.VisualBasic.Analyzers.ApiDesignGuidelines.BasicOverrideEqualsAndOperatorEqualsOnValueTypesFixer>;

namespace Microsoft.CodeQuality.Analyzers.ApiDesignGuidelines.UnitTests
{
    [TestClass]
    public class OverrideEqualsAndOperatorEqualsOnValueTypesTests
    {
        public TestContext TestContext { get; set; }

        [TestMethod]
        public async Task CSharpDiagnosticForBothEqualsAndOperatorEqualsOnStructAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                public struct A
                {
                    public int X;
                }
                """, TestContext.CancellationToken,
                GetCSharpOverrideEqualsDiagnostic(2, 15, "A"),
                GetCSharpOperatorEqualsDiagnostic(2, 15, "A"));
        }

        [WorkItem(895, "https://github.com/dotnet/roslyn-analyzers/issues/895")]
        [TestMethod]
        public async Task CSharpNoDiagnosticForInternalAndPrivateStructAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                internal struct A
                {
                    public int X;
                }

                public class B
                {
                    private struct C
                    {
                        public int X;
                    }
                }
                """, TestContext.CancellationToken);
        }

        [WorkItem(899, "https://github.com/dotnet/roslyn-analyzers/issues/899")]
        [TestMethod]
        public async Task CSharpNoDiagnosticForEnumAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                public enum E
                {
                    F = 0
                }
                """, TestContext.CancellationToken);
        }

        [WorkItem(899, "https://github.com/dotnet/roslyn-analyzers/issues/899")]
        [TestMethod]
        public async Task CSharpNoDiagnosticForStructsWithoutMembersAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                public struct EmptyStruct
                {
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CSharpNoDiagnosticForUnionStructAsync()
        {
            await new VerifyCS.Test
            {
                TestCode = """
                    namespace System.Runtime.CompilerServices
                    {
                        public interface IUnion { }

                        [global::System.AttributeUsage(global::System.AttributeTargets.Struct)]
                        public sealed class UnionAttribute : global::System.Attribute { }
                    }

                    public union A(int, string);
                    """,
                LanguageVersion = LanguageVersion.Preview
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CSharpNoDiagnosticForManualUnionStructAsync()
        {
            await new VerifyCS.Test
            {
                TestCode = """
                    #nullable enable

                    namespace System.Runtime.CompilerServices
                    {
                        public interface IUnion { }

                        [global::System.AttributeUsage(global::System.AttributeTargets.Struct)]
                        public sealed class UnionAttribute : global::System.Attribute { }
                    }

                    [System.Runtime.CompilerServices.Union]
                    public struct A : System.Runtime.CompilerServices.IUnion
                    {
                        public A(int value) => Value = value;
                        public A(string value) => Value = value;

                        public object? Value { get; }
                    }
                    """,
                LanguageVersion = LanguageVersion.Preview
            }.RunAsync(TestContext.CancellationToken);
        }

        [WorkItem(899, "https://github.com/dotnet/roslyn-analyzers/issues/899")]
        [TestMethod]
        public async Task CSharpNoDiagnosticForEnumeratorsAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                using System.Collections;

                public struct MyEnumerator : System.Collections.IEnumerator
                {
                    public object Current
                    {
                        get
                        {
                            throw new NotImplementedException();
                        }
                    }

                    public bool MoveNext()
                    {
                        throw new NotImplementedException();
                    }

                    public void Reset()
                    {
                        throw new NotImplementedException();
                    }
                }

                public struct MyGenericEnumerator<T> : System.Collections.Generic.IEnumerator<T>
                {
                    public T Current
                    {
                        get
                        {
                            throw new NotImplementedException();
                        }
                    }

                    object IEnumerator.Current
                    {
                        get
                        {
                            throw new NotImplementedException();
                        }
                    }

                    public void Dispose()
                    {
                        throw new NotImplementedException();
                    }

                    public bool MoveNext()
                    {
                        throw new NotImplementedException();
                    }

                    public void Reset()
                    {
                        throw new NotImplementedException();
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CSharpNoDiagnosticForEqualsOrOperatorEqualsOnClassAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                public class A
                {
                    public int X;
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CSharpNoDiagnosticWhenStructImplementsEqualsAndOperatorEqualsAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                public struct A
                {
                    public override bool Equals(object other)
                    {
                        return true;
                    }

                    public static bool operator==(A left, A right)
                    {
                        return true;
                    }

                    public static bool operator!=(A left, A right)
                    {
                        return true;
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CSharpDiagnosticWhenEqualsHasWrongSignatureAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                public struct A
                {
                    public bool Equals(A other)
                    {
                        return true;
                    }

                    public static bool operator==(A left, A right)
                    {
                        return true;
                    }

                    public static bool operator!=(A left, A right)
                    {
                        return true;
                    }
                }
                """, TestContext.CancellationToken,
                GetCSharpOverrideEqualsDiagnostic(2, 15, "A"));
        }

        [TestMethod]
        public async Task CSharpDiagnosticWhenEqualsIsNotAnOverrideAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                public struct A
                {
                    public new bool Equals(object other)
                    {
                        return true;
                    }

                    public static bool operator==(A left, A right)
                    {
                        return true;
                    }

                    public static bool operator!=(A left, A right)
                    {
                        return true;
                    }
                }
                """, TestContext.CancellationToken,
                GetCSharpOverrideEqualsDiagnostic(2, 15, "A"));
        }

        [TestMethod]
        public async Task BasicDiagnosticsForEqualsOnStructureAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""

                Public Structure A
                    Public X As Integer
                End Structure

                """, TestContext.CancellationToken,
                GetBasicOverrideEqualsDiagnostic(2, 18, "A"),
                GetBasicOperatorEqualsDiagnostic(2, 18, "A"));
        }

        [WorkItem(895, "https://github.com/dotnet/roslyn-analyzers/issues/895")]
        [TestMethod]
        public async Task BasicNoDiagnosticsForInternalAndPrivateStructureAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""
                Friend Structure A
                    Public X As Integer
                End Structure

                Public Class B
                    Private Structure C
                        Public X As Integer
                    End Structure
                End Class
                """, TestContext.CancellationToken);
        }

        [WorkItem(899, "https://github.com/dotnet/roslyn-analyzers/issues/899")]
        [TestMethod]
        public async Task BasicNoDiagnosticForEnumAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""
                Public Enum E
                    F = 0
                End Enum
                """, TestContext.CancellationToken);
        }

        [WorkItem(899, "https://github.com/dotnet/roslyn-analyzers/issues/899")]
        [TestMethod]
        public async Task BasicNoDiagnosticForStructsWithoutMembersAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""
                Public Structure EmptyStruct
                End Structure
                """, TestContext.CancellationToken);
        }

        [WorkItem(899, "https://github.com/dotnet/roslyn-analyzers/issues/899")]
        [TestMethod]
        public async Task BasicNoDiagnosticForEnumeratorsAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System
                Imports System.Collections
                Imports System.Collections.Generic

                Public Structure MyEnumerator
                	Implements IEnumerator
                	Public ReadOnly Property Current As Object Implements IEnumerator.Current
                		Get
                			Throw New NotImplementedException()
                		End Get
                	End Property

                	Public Function MoveNext() As Boolean Implements IEnumerator.MoveNext
                		Throw New NotImplementedException()
                	End Function

                	Public Sub Reset() Implements IEnumerator.Reset
                		Throw New NotImplementedException()
                	End Sub
                End Structure

                Public Structure MyGenericEnumerator(Of T)
                	Implements IEnumerator(Of T)
                	Public ReadOnly Property Current As T Implements IEnumerator(Of T).Current
                		Get
                			Throw New NotImplementedException()
                		End Get
                	End Property

                	Private ReadOnly Property IEnumerator_Current() As Object Implements IEnumerator.Current
                		Get
                			Throw New NotImplementedException()
                		End Get
                	End Property

                	Public Sub Dispose() Implements IEnumerator(Of T).Dispose
                		Throw New NotImplementedException()
                	End Sub

                	Public Function MoveNext() As Boolean Implements IEnumerator(Of T).MoveNext
                		Throw New NotImplementedException()
                	End Function

                	Public Sub Reset() Implements IEnumerator(Of T).Reset
                		Throw New NotImplementedException()
                	End Sub
                End Structure
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task BasicNoDiagnosticForEqualsOnClassAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""
                Public Class A
                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task BasicNoDiagnosticWhenStructureImplementsEqualsAndOperatorEqualsAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""
                Public Structure A
                    Public Overrides Overloads Function Equals(obj As Object) As Boolean
                        Return True
                     End Function

                    Public Shared Operator =(left As A, right As A)
                        Return True
                    End Operator

                    Public Shared Operator <>(left As A, right As A)
                        Return False
                    End Operator
                End Structure
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task BasicDiagnosticWhenEqualsHasWrongSignatureAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""

                Public Structure A
                    Public Overrides Overloads Function {|BC30284:Equals|}(obj As A) As Boolean
                        Return True
                    End Function

                    Public Shared Operator =(left As A, right As A)
                        Return True
                    End Operator

                    Public Shared Operator <>(left As A, right As A)
                        Return False
                    End Operator
                End Structure

                """, TestContext.CancellationToken,
                GetBasicOverrideEqualsDiagnostic(2, 18, "A"));
        }

        [TestMethod]
        public async Task BasicDiagnosticWhenEqualsIsNotAnOverrideAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""

                Public Structure A
                   Public Shadows Function Equals(obj As Object) As Boolean
                      Return True
                   End Function

                    Public Shared Operator =(left As A, right As A)
                        Return True
                    End Operator

                    Public Shared Operator <>(left As A, right As A)
                        Return False
                    End Operator
                End Structure

                """, TestContext.CancellationToken,
                GetBasicOverrideEqualsDiagnostic(2, 18, "A"));
        }

        [TestMethod, WorkItem(2324, "https://github.com/dotnet/roslyn-analyzers/issues/2324")]
        public async Task CSharp_RefStruct_NoDiagnosticAsync()
        {
            await new VerifyCS.Test
            {
                TestCode = """
                    public ref struct A
                    {
                        public int X;
                    }
                    """,
                LanguageVersion = LanguageVersion.CSharp8
            }.RunAsync(TestContext.CancellationToken);
        }

        private static DiagnosticResult GetCSharpOverrideEqualsDiagnostic(int line, int column, string typeName) =>
#pragma warning disable RS0030 // Do not use banned APIs
            VerifyCS.Diagnostic(OverrideEqualsAndOperatorEqualsOnValueTypesAnalyzer.EqualsRule)
                .WithLocation(line, column)
#pragma warning restore RS0030 // Do not use banned APIs
                .WithArguments(typeName);

        private static DiagnosticResult GetCSharpOperatorEqualsDiagnostic(int line, int column, string typeName) =>
#pragma warning disable RS0030 // Do not use banned APIs
            VerifyCS.Diagnostic(OverrideEqualsAndOperatorEqualsOnValueTypesAnalyzer.OpEqualityRule)
                .WithLocation(line, column)
#pragma warning restore RS0030 // Do not use banned APIs
                .WithArguments(typeName);

        private static DiagnosticResult GetBasicOverrideEqualsDiagnostic(int line, int column, string typeName) =>
#pragma warning disable RS0030 // Do not use banned APIs
            VerifyVB.Diagnostic(OverrideEqualsAndOperatorEqualsOnValueTypesAnalyzer.EqualsRule)
                .WithLocation(line, column)
#pragma warning restore RS0030 // Do not use banned APIs
                .WithArguments(typeName);

        private static DiagnosticResult GetBasicOperatorEqualsDiagnostic(int line, int column, string typeName) =>
#pragma warning disable RS0030 // Do not use banned APIs
            VerifyVB.Diagnostic(OverrideEqualsAndOperatorEqualsOnValueTypesAnalyzer.OpEqualityRule)
                .WithLocation(line, column)
#pragma warning restore RS0030 // Do not use banned APIs
                .WithArguments(typeName);
    }
}
