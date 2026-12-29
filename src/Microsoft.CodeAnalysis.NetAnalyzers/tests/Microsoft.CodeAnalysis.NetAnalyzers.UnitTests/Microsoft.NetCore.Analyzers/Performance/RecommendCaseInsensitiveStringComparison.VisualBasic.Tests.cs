// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using Microsoft.CodeAnalysis.Testing;
using VerifyVB = Test.Utilities.VisualBasicCodeFixVerifier<
    Microsoft.NetCore.Analyzers.Performance.RecommendCaseInsensitiveStringComparisonAnalyzer,
    Microsoft.NetCore.VisualBasic.Analyzers.Performance.BasicRecommendCaseInsensitiveStringComparisonFixer>;

namespace Microsoft.NetCore.Analyzers.Performance.UnitTests
{
    [TestClass]
    public class RecommendCaseInsensitiveStringComparison_VisualBasic_Tests : RecommendCaseInsensitiveStringComparison_Base_Tests
    {
        public TestContext TestContext { get; set; }

        [TestMethod]
        [DynamicData(nameof(DiagnosedAndFixedData))]
        [DynamicData(nameof(DiagnosedAndFixedInvertedData))]
        [DynamicData(nameof(VisualBasicDiagnosedAndFixedNamedData))]
        [DynamicData(nameof(VisualBasicDiagnosedAndFixedInvertedNamedData))]
        public async Task Diagnostic_Assign(string diagnosedLine, string fixedLine)
        {
            string originalCode = $"""
                Imports System
                Class C
                    Private Function M() As Integer
                        Dim a As String = "aBc"
                        Dim b As String = "bc"
                        Dim r As Integer = [|{diagnosedLine}|]
                        Return r
                    End Function
                End Class
                """;
            string fixedCode = $"""
                Imports System
                Class C
                    Private Function M() As Integer
                        Dim a As String = "aBc"
                        Dim b As String = "bc"
                        Dim r As Integer = {fixedLine}
                        Return r
                    End Function
                End Class
                """;
            await VerifyFixVisualBasicAsync(originalCode, fixedCode);
        }

        [TestMethod]
        [DynamicData(nameof(DiagnosedAndFixedData))]
        [DynamicData(nameof(DiagnosedAndFixedInvertedData))]
        [DynamicData(nameof(VisualBasicDiagnosedAndFixedInvertedNamedData))]
        public async Task Diagnostic_Return(string diagnosedLine, string fixedLine)
        {
            string originalCode = $"""
                Imports System
                Class C
                    Private Function M() As Integer
                        Dim a As String = "aBc"
                        Dim b As String = "bc"
                        Return [|{diagnosedLine}|]
                    End Function
                End Class
                """;
            string fixedCode = $"""
                Imports System
                Class C
                    Private Function M() As Integer
                        Dim a As String = "aBc"
                        Dim b As String = "bc"
                        Return {fixedLine}
                    End Function
                End Class
                """;
            await VerifyFixVisualBasicAsync(originalCode, fixedCode);
        }

        [TestMethod]
        [DynamicData(nameof(DiagnosedAndFixedImplicitBooleanData))]
        [DynamicData(nameof(DiagnosedAndFixedWithAppendedMethodData))]
        [DynamicData(nameof(DiagnosedAndFixedWithAppendedMethodInvertedData))]
        [DynamicData(nameof(VisualBasicDiagnosedAndFixedWithAppendedMethodNamedData))]
        public async Task Diagnostic_If(string diagnosedLine, string fixedLine, string appendedMethod)
        {
            string originalCode = $"""
                Imports System
                Class C
                    Private Function M() As Integer
                        Dim a As String = "aBc"
                        Dim b As String = "bc"
                        Dim myBoolean As Boolean = False
                        If [|{diagnosedLine}|]{appendedMethod} Then
                            Return 5
                        End If
                        Return 4
                    End Function
                End Class
                """;
            string fixedCode = $"""
                Imports System
                Class C
                    Private Function M() As Integer
                        Dim a As String = "aBc"
                        Dim b As String = "bc"
                        Dim myBoolean As Boolean = False
                        If {fixedLine}{appendedMethod} Then
                            Return 5
                        End If
                        Return 4
                    End Function
                End Class
                """;
            await VerifyFixVisualBasicAsync(originalCode, fixedCode);
        }

        [TestMethod]
        [DynamicData(nameof(DiagnosedAndFixedData))]
        [DynamicData(nameof(DiagnosedAndFixedInvertedData))]
        [DynamicData(nameof(VisualBasicDiagnosedAndFixedInvertedNamedData))]
        public async Task Diagnostic_IgnoreResult(string diagnosedLine, string fixedLine)
        {
            string originalCode = $"""
                Imports System
                Class C
                    Private Sub M()
                        Dim a As String = "aBc"
                        Dim b As String = "bc"
                        [|{diagnosedLine}|]
                    End Sub
                End Class
                """;
            string fixedCode = $"""
                Imports System
                Class C
                    Private Sub M()
                        Dim a As String = "aBc"
                        Dim b As String = "bc"
                        {fixedLine}
                    End Sub
                End Class
                """;
            await VerifyFixVisualBasicAsync(originalCode, fixedCode);
        }

        [TestMethod]
        [DynamicData(nameof(DiagnosedAndFixedStringLiteralsData))]
        [DynamicData(nameof(DiagnosedAndFixedStringLiteralsInvertedData))]
        [DynamicData(nameof(VisualBasicDiagnosedAndFixedStringLiteralsNamedData))]
        [DynamicData(nameof(VisualBasicDiagnosedAndFixedStringLiteralsInvertedNamedData))]
        public async Task Diagnostic_StringLiterals_Return(string diagnosedLine, string fixedLine)
        {
            string originalCode = $"""
                Imports System
                Class C
                    Private Function M() As Integer
                        Return [|{diagnosedLine}|]
                    End Function
                End Class
                """;
            string fixedCode = $"""
                Imports System
                Class C
                    Private Function M() As Integer
                        Return {fixedLine}
                    End Function
                End Class
                """;
            await VerifyFixVisualBasicAsync(originalCode, fixedCode);
        }

        [TestMethod]
        [DynamicData(nameof(DiagnosedAndFixedStringReturningMethodsData))]
        [DynamicData(nameof(DiagnosedAndFixedStringReturningMethodsInvertedData))]
        [DynamicData(nameof(VisualBasicDiagnosedAndFixedStringReturningMethodsNamedData))]
        [DynamicData(nameof(VisualBasicDiagnosedAndFixedStringReturningMethodsInvertedNamedData))]
        public async Task Diagnostic_StringReturningMethods_Discard(string diagnosedLine, string fixedLine)
        {
            string originalCode = $"""
                Imports System
                Class C
                    Public Function GetStringA() As String
                        Return "aBc"
                    End Function
                    Public Function GetStringB() As String
                        Return "DeF"
                    End Function
                    Public Sub M()
                        [|{diagnosedLine}|]
                    End Sub
                End Class
                """;
            string fixedCode = $"""
                Imports System
                Class C
                    Public Function GetStringA() As String
                        Return "aBc"
                    End Function
                    Public Function GetStringB() As String
                        Return "DeF"
                    End Function
                    Public Sub M()
                        {fixedLine}
                    End Sub
                End Class
                """;
            await VerifyFixVisualBasicAsync(originalCode, fixedCode);
        }

        [TestMethod]
        [DynamicData(nameof(DiagnosedAndFixedParenthesizedData))]
        [DynamicData(nameof(DiagnosedAndFixedParenthesizedInvertedData))]
        [DynamicData(nameof(VisualBasicDiagnosedAndFixedParenthesizedNamedData))]
        [DynamicData(nameof(VisualBasicDiagnosedAndFixedParenthesizedNamedInvertedData))]
        [DynamicData(nameof(VisualBasicDiagnosedAndFixedParenthesizedComplexCasesData))]
        public async Task Diagnostic_Parenthesized_ReturnCastedToString(string diagnosedLine, string fixedLine)
        {
            string originalCode = $"""
                Imports System
                Class C
                    Public Function GetString() As String
                        Return "AbC"
                    End Function
                    Public Function M() As Object
                        Dim a As String = "AbC"
                        Dim b As String = "CdE"
                        Return ([|{diagnosedLine}|]).ToString()
                    End Function
                End Class
                """;
            string fixedCode = $"""
                Imports System
                Class C
                    Public Function GetString() As String
                        Return "AbC"
                    End Function
                    Public Function M() As Object
                        Dim a As String = "AbC"
                        Dim b As String = "CdE"
                        Return ({fixedLine}).ToString()
                    End Function
                End Class
                """;
            await VerifyFixVisualBasicAsync(originalCode, fixedCode);
        }

        [TestMethod]
        [DynamicData(nameof(VisualBasicDiagnosedAndFixedEqualityToEqualsData))]
        public async Task Diagnostic_Equality_To_Equals(string diagnosedLine, string fixedLine)
        {
            string originalCode = $"""
                Imports System
                Class C
                    Function GetString() As String
                        Return "cde"
                    End Function
                    Function M(a As String, b As String) As Boolean
                        Dim result As Boolean = [|{diagnosedLine}|]
                        If [|{diagnosedLine}|] Then
                            Return result
                        End If
                        Return [|{diagnosedLine}|]
                    End Function
                End Class
                """;
            string fixedCode = $"""
                Imports System
                Class C
                    Function GetString() As String
                        Return "cde"
                    End Function
                    Function M(a As String, b As String) As Boolean
                        Dim result As Boolean = {fixedLine}
                        If {fixedLine} Then
                            Return result
                        End If
                        Return {fixedLine}
                    End Function
                End Class
                """;
            await VerifyFixVisualBasicAsync(originalCode, fixedCode);
        }

        [TestMethod]
        public async Task Diagnostic_Equality_To_Equals_Trivia()
        {
            string originalCode = $"""
                Imports System
                Class C
                    Function M(a As String, b As String) As Boolean
                        ' Trivia1
                        Dim result As Boolean = [|a.ToLowerInvariant() = b.ToLowerInvariant()|] ' Trivia2
                        ' Trivia3
                        If [|a.ToLower() <> b.ToLower()|] Then ' Trivia4
                            ' Trivia5
                            Return [|b <> a.ToLowerInvariant()|] ' Trivia6
                            ' Trivia7
                        End If
                        ' Trivia8
                        Return [|"abc" = a.ToUpperInvariant()|] ' Trivia9
                        ' Trivia10
                    End Function
                End Class
                """;
            string fixedCode = $"""
                Imports System
                Class C
                    Function M(a As String, b As String) As Boolean
                        ' Trivia1
                        Dim result As Boolean = a.Equals(b, StringComparison.InvariantCultureIgnoreCase) ' Trivia2
                        ' Trivia3
                        If Not a.Equals(b, StringComparison.CurrentCultureIgnoreCase) Then ' Trivia4
                            ' Trivia5
                            Return Not b.Equals(a, StringComparison.InvariantCultureIgnoreCase) ' Trivia6
                            ' Trivia7
                        End If
                        ' Trivia8
                        Return "abc".Equals(a, StringComparison.InvariantCultureIgnoreCase) ' Trivia9
                        ' Trivia10
                    End Function
                End Class
                """;
            await VerifyFixVisualBasicAsync(originalCode, fixedCode);
        }

        [TestMethod]
        [DynamicData(nameof(NoDiagnosticData))]
        [DataRow("\"aBc\".CompareTo(Nothing)")]
        [DataRow("\"aBc\".ToUpperInvariant().CompareTo(CObj(Nothing))")]
        [DataRow("\"aBc\".CompareTo(value:=CObj(1))")]
        [DataRow("\"aBc\".CompareTo(strB:=\"cDe\")")]
        public async Task NoDiagnostic_All(string ignoredLine)
        {
            string originalCode = $"""
                Imports System
                Class C
                    Public Function M() As Object
                        Dim ch As Char = "c"c
                        Dim obj As Object = 3
                        Return {ignoredLine}
                    End Function
                End Class
                """;

            await VerifyNoDiagnosticVisualBasicAsync(originalCode);
        }

        [TestMethod]
        [DynamicData(nameof(DiagnosticNoFixStartsWithContainsIndexOfData))]
        public async Task Diagnostic_NoFix_StartsWithContainsIndexOf(string diagnosedLine)
        {
            string originalCode = $"""
                Imports System
                Class C
                    Public Function GetStringA() As String
                        Return "aBc"
                    End Function
                    Public Function GetStringB() As String
                        Return "cDe"
                    End Function
                    Public Function M() As Object
                        Dim a As String = "AbC"
                        Dim b As String = "CdE"
                        Return [|{diagnosedLine}|]
                    End Function
                End Class
                """;
            await VerifyFixVisualBasicAsync(originalCode, originalCode);
        }

        [TestMethod]
        [DynamicData(nameof(DiagnosticNoFixCompareToData))]
        [DynamicData(nameof(DiagnosticNoFixCompareToInvertedData))]
        [DynamicData(nameof(VisualBasicDiagnosticNoFixCompareToNamedData))]
        [DynamicData(nameof(VisualBasicDiagnosticNoFixCompareToInvertedNamedData))]
        public async Task Diagnostic_NoFix_CompareTo(string diagnosedLine)
        {
            string originalCode = $"""
                Imports System
                Class C
                    Public Function GetStringA() As String
                        Return "aBc"
                    End Function
                    Public Function GetStringB() As String
                        Return "cDe"
                    End Function
                    Public Function M() As Integer
                        Dim a As String = "AbC"
                        Dim b As String = "CdE"
                        Return [|{diagnosedLine}|]
                    End Function
                End Class
                """;
            await VerifyFixVisualBasicAsync(originalCode, originalCode);
        }

        [TestMethod]
        [DynamicData(nameof(VisualBasicDiagnosticNoFixEqualsData))]
        public async Task Diagnostic_NoFix_Equals(string diagnosedLine)
        {
            string originalCode = $"""
                Imports System
                Class C
                    Public Function GetString() As String
                        Return String.Empty
                    End Function
                    Public Function M() As Boolean
                        Dim a As String = "aBc"
                        Dim b As String = "dEf"
                        Return [|{diagnosedLine}|]
                    End Function
                End Class
                """;

            await VerifyFixVisualBasicAsync(originalCode, originalCode);
        }

        private async Task VerifyNoDiagnosticVisualBasicAsync(string originalSource)
        {
            VerifyVB.Test test = new()
            {
                TestCode = originalSource,
                FixedCode = originalSource
            };

            await test.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task NestedDiagnostics_VisualBasic_FixAllRewritesBoth()
        {
            string originalCode = """
                Imports System
                Class C
                    Private Sub M()
                        Dim a As String = "aBc"
                        Dim b As String = "bc"
                        Dim c As String = "c"
                        Dim result = a.ToLower().StartsWith(If(b.ToLower().IndexOf(c) > 0, "x", "y"))
                    End Sub
                End Class
                """;
            string fixedCode = """
                Imports System
                Class C
                    Private Sub M()
                        Dim a As String = "aBc"
                        Dim b As String = "bc"
                        Dim c As String = "c"
                        Dim result = a.StartsWith(If(b.IndexOf(c, StringComparison.CurrentCultureIgnoreCase) > 0, "x", "y"), StringComparison.CurrentCultureIgnoreCase)
                    End Sub
                End Class
                """;
            await new VerifyVB.Test
            {
                TestCode = originalCode,
                FixedCode = fixedCode,
                ReferenceAssemblies = ReferenceAssemblies.NetFramework.Net48.Default,
                ExpectedDiagnostics =
                {
                    VerifyVB.Diagnostic(RecommendCaseInsensitiveStringComparisonAnalyzer.RecommendCaseInsensitiveStringComparisonRule).WithSpan(7, 22, 7, 86).WithArguments("Public Overloads Function StartsWith(value As String) As Boolean"),
                    VerifyVB.Diagnostic(RecommendCaseInsensitiveStringComparisonAnalyzer.RecommendCaseInsensitiveStringComparisonRule).WithSpan(7, 48, 7, 70).WithArguments("Public Overloads Function IndexOf(value As String) As Integer")
                }
            }.RunAsync(TestContext.CancellationToken);
        }

        private async Task VerifyFixVisualBasicAsync(string originalSource, string fixedSource)
        {
            VerifyVB.Test test = new()
            {
                TestCode = originalSource,
                FixedCode = fixedSource,
                MarkupOptions = MarkupOptions.UseFirstDescriptor
            };

            await test.RunAsync(TestContext.CancellationToken);
        }
    }
}