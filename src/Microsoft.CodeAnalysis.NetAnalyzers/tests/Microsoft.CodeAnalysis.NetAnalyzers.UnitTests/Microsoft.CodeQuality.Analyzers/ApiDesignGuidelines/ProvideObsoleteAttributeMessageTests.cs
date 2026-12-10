// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using Microsoft.CodeAnalysis.Testing;
using Test.Utilities;
using VerifyCS = Test.Utilities.CSharpCodeFixVerifier<
    Microsoft.CodeQuality.Analyzers.ApiDesignGuidelines.ProvideObsoleteAttributeMessageAnalyzer,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;
using VerifyVB = Test.Utilities.VisualBasicCodeFixVerifier<
    Microsoft.CodeQuality.Analyzers.ApiDesignGuidelines.ProvideObsoleteAttributeMessageAnalyzer,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;

namespace Microsoft.CodeQuality.Analyzers.ApiDesignGuidelines.UnitTests
{
    [TestClass]
    public class ProvideObsoleteAttributeMessageTests
    {
        public TestContext TestContext { get; set; }

        [TestMethod]
        public async Task CSharpSimpleCasesAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;

                [Obsolete]
                public class A
                {
                    [Obsolete]
                    public A() { }
                    [Obsolete("")]
                    public int field;
                    [Obsolete]
                    public int Property { get; set; }
                    [Obsolete]
                    public void Method() {}
                    [Obsolete]
                    public event EventHandler<int> event1;
                }
                [Obsolete]
                public interface I {}
                [Obsolete]
                public delegate void del(int x);

                """, TestContext.CancellationToken,
            GetCSharpResultAt(4, 2, "A"),
            GetCSharpResultAt(7, 6, ".ctor"),
            GetCSharpResultAt(9, 6, "field"),
            GetCSharpResultAt(11, 6, "Property"),
            GetCSharpResultAt(13, 6, "Method"),
            GetCSharpResultAt(15, 6, "event1"),
            GetCSharpResultAt(18, 2, "I"),
            GetCSharpResultAt(20, 2, "del"));
        }

        [TestMethod]
        public async Task BasicSimpleCasesAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""

                Imports System

                <Obsolete>
                Public Class A
                    <Obsolete>
                    Public Sub New()
                    End Sub
                    <Obsolete("")>
                    Public field As Integer
                    <Obsolete>
                    Public Property prop As Integer
                    <Obsolete>
                    Public Sub Method()
                    End Sub
                    <Obsolete>
                    Public Event event1 As EventHandler(Of Integer)
                End Class
                <Obsolete>
                Public Interface I
                End Interface
                <Obsolete>
                Public Delegate Sub del(x As Integer)

                """, TestContext.CancellationToken,
            GetBasicResultAt(4, 2, "A"),
            GetBasicResultAt(6, 6, ".ctor"),
            GetBasicResultAt(9, 6, "field"),
            GetBasicResultAt(11, 6, "prop"),
            GetBasicResultAt(13, 6, "Method"),
            GetBasicResultAt(16, 6, "event1"),
            GetBasicResultAt(19, 2, "I"),
            GetBasicResultAt(22, 2, "del"));
        }

        [TestMethod, WorkItem(1432, "https://github.com/dotnet/roslyn-analyzers/issues/1432")]
        public async Task CSharpNoDiagnosticsForInternalAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;

                [Obsolete]
                class A
                {
                    [Obsolete]
                    A() { }
                    [Obsolete("")]
                    int field;
                    [Obsolete]
                    int Property { get; set; }
                    [Obsolete]
                    void Method() {}
                    [Obsolete]
                    event EventHandler<int> event1;
                }
                [Obsolete]
                interface I {}
                [Obsolete]
                delegate void del(int x);
                """, TestContext.CancellationToken);
        }

        [TestMethod, WorkItem(1432, "https://github.com/dotnet/roslyn-analyzers/issues/1432")]
        public async Task BasicNoDiagnosticsForInternalAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System

                <Obsolete>
                Class A
                    <Obsolete>
                    Sub New()
                    End Sub
                    <Obsolete("")>
                    Dim field As Integer
                    <Obsolete>
                    Property prop As Integer
                    <Obsolete>
                    Sub Method()
                    End Sub
                    <Obsolete>
                    Event event1 As EventHandler(Of Integer)
                End Class
                <Obsolete>
                Interface I
                End Interface
                <Obsolete>
                Delegate Sub del(x As Integer)
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CSharpNoDiagnosticsAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;

                [Obsolete("message")]
                class A
                {
                    [Obsolete("valid")]
                    A() { }
                    [Obsolete("valid")]
                    int field;
                    [Obsolete("valid", true)]
                    int Property { get; set; }
                    [Obsolete("valid", false)]
                    void Method() {}
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task BasicNoDiagnosticsAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System

                <Obsolete("valid")>
                Class A
                    <Obsolete("valid")>
                    Sub New()
                    End Sub
                    <Obsolete("valid", True)>
                    Dim field As Integer
                    <Obsolete("valid", False)>
                    Property prop As Integer
                    <Obsolete("valid", False)>
                    Sub Method()
                    End Sub
                End Class
                """, TestContext.CancellationToken);
        }

        private static DiagnosticResult GetCSharpResultAt(int line, int column, string symbolName)
#pragma warning disable RS0030 // Do not use banned APIs
            => VerifyCS.Diagnostic()
                .WithLocation(line, column)
#pragma warning restore RS0030 // Do not use banned APIs
                .WithArguments(symbolName);

        private static DiagnosticResult GetBasicResultAt(int line, int column, string symbolName)
#pragma warning disable RS0030 // Do not use banned APIs
            => VerifyVB.Diagnostic()
                .WithLocation(line, column)
#pragma warning restore RS0030 // Do not use banned APIs
                .WithArguments(symbolName);
    }
}