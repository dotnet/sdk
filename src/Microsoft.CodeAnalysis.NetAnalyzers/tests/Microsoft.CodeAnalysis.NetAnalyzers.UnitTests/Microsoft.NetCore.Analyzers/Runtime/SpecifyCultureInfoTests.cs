// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using Microsoft.CodeAnalysis.Testing;
using Test.Utilities;
using VerifyCS = Test.Utilities.CSharpCodeFixVerifier<
    Microsoft.NetCore.Analyzers.Runtime.SpecifyCultureInfoAnalyzer,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;
using VerifyVB = Test.Utilities.VisualBasicCodeFixVerifier<
    Microsoft.NetCore.Analyzers.Runtime.SpecifyCultureInfoAnalyzer,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;

namespace Microsoft.NetCore.Analyzers.Runtime.UnitTests
{
    [TestClass]
    public class SpecifyCultureInfoTests
    {
        public TestContext TestContext { get; set; }

        [TestMethod]
        [DataRow("build_property.InvariantGlobalization = false", """"[|"aaa".ToLower()|]"""")]
        [DataRow("build_property.InvariantGlobalization = true", "\"aaa\".ToLower()")]
        public async Task CA1304_PlainString_CSharp_InvariantGlobalizationAsync(string property, string returnExpression)
        {
            var source = $$"""
                using System;
                using System.Globalization;

                public class CultureInfoTestClass0
                {
                    public string SpecifyCultureInfo01()
                    {
                        return {{returnExpression}};
                    }
                }
                """;
            await new VerifyCS.Test
            {
                TestState =
                {
                    Sources = { source },
                    AnalyzerConfigFiles = { ("/.editorconfig", $"[*]\r\n{property}") },
                }
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA1304_PlainString_CSharpAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.Globalization;

                public class CultureInfoTestClass0
                {
                    public string SpecifyCultureInfo01()
                    {
                        return "aaa".ToLower();
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(9, 16, "string.ToLower()", "CultureInfoTestClass0.SpecifyCultureInfo01()", "string.ToLower(CultureInfo)"));
        }

        [TestMethod]
        public async Task CA1304_VariableStringInsideDifferentContainingSymbols_CSharpAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.Globalization;

                public class CultureInfoTestClass1
                {
                    public string LowercaseAString(string name)
                    {
                        return name.ToLower();
                    }

                    public string InsideALambda(string insideLambda)
                    {
                        Func<string> ddd = () =>
                        {
                            return insideLambda.ToLower();
                        };

                        return null;
                    }

                    public string PropertyWithALambda
                    {
                        get
                        {
                            Func<string> ddd = () =>
                            {
                                return "InsideGetter".ToLower();
                            };

                            return null;
                        }
                    }
                }

                """, TestContext.CancellationToken,
            GetCSharpResultAt(9, 16, "string.ToLower()", "CultureInfoTestClass1.LowercaseAString(string)", "string.ToLower(CultureInfo)"),
            GetCSharpResultAt(16, 20, "string.ToLower()", "CultureInfoTestClass1.InsideALambda(string)", "string.ToLower(CultureInfo)"),
            GetCSharpResultAt(28, 24, "string.ToLower()", "CultureInfoTestClass1.PropertyWithALambda.get", "string.ToLower(CultureInfo)"));
        }

        [TestMethod]
        public async Task CA1304_MethodOverloadHasCultureInfoAsFirstArgument_CSharpAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.Globalization;

                public class CultureInfoTestClass2
                {
                    public static void Method()
                    {
                        MethodOverloadHasCultureInfoAsFirstArgument("aaa");
                    }

                    public static void MethodOverloadHasCultureInfoAsFirstArgument(string format)
                    {
                        MethodOverloadHasCultureInfoAsFirstArgument(CultureInfo.CurrentCulture, format);
                    }

                    public static void MethodOverloadHasCultureInfoAsFirstArgument(CultureInfo provider, string format)
                    {
                        Console.WriteLine(string.Format(provider, format));
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(9, 9, "CultureInfoTestClass2.MethodOverloadHasCultureInfoAsFirstArgument(string)", "CultureInfoTestClass2.Method()", "CultureInfoTestClass2.MethodOverloadHasCultureInfoAsFirstArgument(CultureInfo, string)"));
        }

        [TestMethod]
        public async Task CA1304_MethodOverloadHasCultureInfoAsFirstAndSecondArgument_CSharpAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.Globalization;

                public class CultureInfoTestClass2
                {
                    public static void Method(CultureInfo provider)
                    {
                        MethodOverloadHasCultureInfoAsFirstAndSecondArgument(ref provider);
                    }

                    public static void MethodOverloadHasCultureInfoAsFirstAndSecondArgument(ref CultureInfo provider)
                    {
                        MethodOverloadHasCultureInfoAsFirstAndSecondArgument(ref provider, CultureInfo.CurrentCulture);
                    }

                    public static void MethodOverloadHasCultureInfoAsFirstAndSecondArgument(ref CultureInfo provider, CultureInfo provider2)
                    {
                    }
                }
                """, TestContext.CancellationToken,
            // Test0.cs(9,9): warning CA1304: The behavior of 'CultureInfoTestClass2.MethodOverloadHasCultureInfoAsFirstAndSecondArgument(ref CultureInfo)' could vary based on the current user's locale settings. Replace this call in 'CultureInfoTestClass2.Method(CultureInfo)' with a call to 'CultureInfoTestClass2.MethodOverloadHasCultureInfoAsFirstAndSecondArgument(ref CultureInfo, CultureInfo)'.
            GetCSharpResultAt(9, 9, "CultureInfoTestClass2.MethodOverloadHasCultureInfoAsFirstAndSecondArgument(ref CultureInfo)", "CultureInfoTestClass2.Method(CultureInfo)", "CultureInfoTestClass2.MethodOverloadHasCultureInfoAsFirstAndSecondArgument(ref CultureInfo, CultureInfo)"));
        }

        [TestMethod]
        public async Task CA1304_MethodOverloadHasCultureInfoAsFirstArgument_RefKindRef_CSharpAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                using System.Globalization;

                public class CultureInfoTestClass2
                {
                    public static void Method()
                    {
                        MethodOverloadHasCultureInfoAsFirstArgument("aaa");
                    }

                    public static void MethodOverloadHasCultureInfoAsFirstArgument(string format)
                    {
                        var provider = CultureInfo.CurrentCulture;
                        MethodOverloadHasCultureInfoAsFirstArgument(ref provider, format);
                    }

                    public static void MethodOverloadHasCultureInfoAsFirstArgument(ref CultureInfo provider, string format)
                    {
                        Console.WriteLine(string.Format(provider, format));
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA1304_MethodOverloadHasCultureInfoAsLastArgument_CSharpAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.Globalization;

                public class CultureInfoTestClass2
                {
                    public static void Method()
                    {
                        MethodOverloadHasCultureInfoAsLastArgument("aaa");
                    }

                    public static void MethodOverloadHasCultureInfoAsLastArgument(string format)
                    {
                        MethodOverloadHasCultureInfoAsLastArgument(format, CultureInfo.CurrentCulture);
                    }

                    public static void MethodOverloadHasCultureInfoAsLastArgument(string format, CultureInfo provider)
                    {
                        Console.WriteLine(string.Format(provider, format));
                    }

                    public static void MethodOverloadHasCultureInfoAsLastArgument(CultureInfo provider, string format)
                    {
                        Console.WriteLine(string.Format(provider, format));
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(9, 9, "CultureInfoTestClass2.MethodOverloadHasCultureInfoAsLastArgument(string)", "CultureInfoTestClass2.Method()", "CultureInfoTestClass2.MethodOverloadHasCultureInfoAsLastArgument(string, CultureInfo)"));
        }

        [TestMethod]
        public async Task CA1304_MethodOverloadHasCultureInfoAsLastArgument_RefKindOut_CSharpAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                using System.Globalization;

                public class CultureInfoTestClass2
                {
                    public static void Method()
                    {
                        MethodOverloadHasCultureInfoAsLastArgument("aaa");
                    }

                    public static void MethodOverloadHasCultureInfoAsLastArgument(string format)
                    {
                        CultureInfo provider;
                        MethodOverloadHasCultureInfoAsLastArgument(format, out provider);
                    }

                    public static void MethodOverloadHasCultureInfoAsLastArgument(string format, out CultureInfo provider)
                    {
                        provider = CultureInfo.CurrentCulture;
                        Console.WriteLine(string.Format(provider, format));
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA1304_MethodOverloadHasJustCultureInfo_CSharpAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.Globalization;

                public class CultureInfoTestClass2
                {
                    public static void Method()
                    {
                        MethodOverloadHasJustCultureInfo();
                    }

                    public static void MethodOverloadHasJustCultureInfo()
                    {
                        MethodOverloadHasJustCultureInfo(CultureInfo.CurrentCulture);
                    }

                    public static void MethodOverloadHasJustCultureInfo(CultureInfo provider)
                    {
                        Console.WriteLine(string.Format(provider, ""));
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(9, 9, "CultureInfoTestClass2.MethodOverloadHasJustCultureInfo()", "CultureInfoTestClass2.Method()", "CultureInfoTestClass2.MethodOverloadHasJustCultureInfo(CultureInfo)"));
        }

        [TestMethod]
        public async Task CA1304_DoesNotRecommendObsoleteOverload_CSharpAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                using System.Globalization;

                public class CultureInfoTestClass2
                {
                    public static void Method()
                    {
                        MethodOverloadHasJustCultureInfo();
                    }

                    public static void MethodOverloadHasJustCultureInfo()
                    {
                        MethodOverloadHasJustCultureInfo(CultureInfo.CurrentCulture);
                    }

                    [Obsolete]
                    public static void MethodOverloadHasJustCultureInfo(CultureInfo provider)
                    {
                        Console.WriteLine(string.Format(provider, ""));
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA1304_TargetMethodIsGenericsAndNonGenerics_CSharpAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.Globalization;

                public class CultureInfoTestClass2
                {
                    public static void Method()
                    {
                        TargetMethodIsNonGenerics();
                        TargetMethodIsGenerics<int>(); // No Diagnostics
                    }

                    public static void TargetMethodIsNonGenerics()
                    {
                    }

                    public static void TargetMethodIsNonGenerics<T>(CultureInfo provider)
                    {
                    }

                    public static void TargetMethodIsGenerics<V>()
                    {
                    }

                    public static void TargetMethodIsGenerics(CultureInfo provider)
                    {
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(9, 9, "CultureInfoTestClass2.TargetMethodIsNonGenerics()", "CultureInfoTestClass2.Method()", "CultureInfoTestClass2.TargetMethodIsNonGenerics<T>(CultureInfo)"));
        }

        [TestMethod]
        public async Task CA1304_MethodOverloadIncludeNonCandidates_CSharpAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.Globalization;

                public class CultureInfoTestClass2
                {
                    public static void Method()
                    {
                        MethodOverloadCount3();
                    }

                    public static void MethodOverloadCount3()
                    {
                        MethodOverloadCount3(CultureInfo.CurrentCulture);
                    }

                    public static void MethodOverloadCount3(CultureInfo provider)
                    {
                        Console.WriteLine(string.Format(provider, ""));
                    }
                    public static void MethodOverloadCount3(string b)
                    {
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(9, 9, "CultureInfoTestClass2.MethodOverloadCount3()", "CultureInfoTestClass2.Method()", "CultureInfoTestClass2.MethodOverloadCount3(CultureInfo)"));
        }

        [TestMethod]
        public async Task CA1304_MethodOverloadWithJustCultureInfoAsExtraParameter_CSharpAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.Globalization;

                public class CultureInfoTestClass2
                {
                    public static void Method()
                    {
                        MethodOverloadWithJustCultureInfoAsExtraParameter(2, 3);
                    }

                    public static void MethodOverloadWithJustCultureInfoAsExtraParameter(int a, int b)
                    {
                        MethodOverloadWithJustCultureInfoAsExtraParameter(a, b, CultureInfo.CurrentCulture);
                    }

                    public static void MethodOverloadWithJustCultureInfoAsExtraParameter(int a, int b, CultureInfo provider)
                    {
                        Console.WriteLine(string.Format(provider, ""));
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(9, 9, "CultureInfoTestClass2.MethodOverloadWithJustCultureInfoAsExtraParameter(int, int)", "CultureInfoTestClass2.Method()", "CultureInfoTestClass2.MethodOverloadWithJustCultureInfoAsExtraParameter(int, int, CultureInfo)"));
        }

        [TestMethod]
        public async Task CA1304_NoDiagnostics_CSharpAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                using System.Globalization;

                public class CultureInfoTestClass2
                {
                    public static void Method()
                    {
                        // No Diag - Inherited CultureInfo
                        MethodOverloadHasInheritedCultureInfo("aaa");
                        // No Diag - Since the overload has more parameters apart from CultureInfo
                        MethodOverloadHasMoreThanCultureInfo("aaa");
                        // No Diag - Since the CultureInfo parameter is neither as the first parameter nor as the last parameter
                        MethodOverloadWithJustCultureInfoAsInbetweenParameter("", "");
                        // No Diag - Since the non-CultureInfo parameter in the overload has RefKind != RefKind.None
                        MethodOverloadHasNonCultureInfoWithRefKindRef("");
                    }

                    public static void MethodOverloadHasInheritedCultureInfo(string format)
                    {
                        MethodOverloadHasInheritedCultureInfo(new DerivedCultureInfo(""), format);
                    }

                    public static void MethodOverloadHasInheritedCultureInfo(DerivedCultureInfo provider, string format)
                    {
                        Console.WriteLine(string.Format(provider, format));
                    }

                    public static void MethodOverloadHasMoreThanCultureInfo(string format)
                    {
                        MethodOverloadHasMoreThanCultureInfo(format, null, CultureInfo.CurrentCulture);
                    }

                    public static void MethodOverloadHasMoreThanCultureInfo(string format, string what, CultureInfo provider)
                    {
                        Console.WriteLine(string.Format(provider, format));
                    }

                    public static void MethodOverloadWithJustCultureInfoAsInbetweenParameter(string a, string b)
                    {
                        MethodOverloadWithJustCultureInfoAsInbetweenParameter(a, CultureInfo.CurrentCulture, b);
                    }

                    public static void MethodOverloadWithJustCultureInfoAsInbetweenParameter(string a, CultureInfo provider, string b)
                    {
                        Console.WriteLine(string.Format(provider, ""));
                    }

                    public static void MethodOverloadHasNonCultureInfoWithRefKindRef(string format)
                    {
                        MethodOverloadHasNonCultureInfoWithRefKindRef(ref format, CultureInfo.CurrentCulture);
                    }

                    public static void MethodOverloadHasNonCultureInfoWithRefKindRef(ref string format, CultureInfo provider)
                    {
                        Console.WriteLine(string.Format(provider, format));
                    }
                }

                public class DerivedCultureInfo : CultureInfo
                {
                    public DerivedCultureInfo(string name):
                        base(name)
                    {
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA1304_PlainString_VisualBasicAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""

                Imports System
                Imports System.Globalization

                Public Class CultureInfoTestClass0
                    Public Function SpecifyCultureInfo01() As String
                        Return "aaa".ToLower()
                    End Function
                End Class
                """, TestContext.CancellationToken,
            GetBasicResultAt(7, 16, "String.ToLower()", "CultureInfoTestClass0.SpecifyCultureInfo01()", "String.ToLower(CultureInfo)"));
        }

        [TestMethod]
        public async Task CA1304_VariableStringInsideDifferentContainingSymbols_VisualBasicAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""

                Imports System
                Imports System.Globalization

                Public Class CultureInfoTestClass1
                    Public Function LowercaseAString(name As String) As String
                        Return name.ToLower()
                    End Function

                    Public Function InsideALambda(insideLambda As String) As String
                        Dim ddd As Func(Of String) = Function()
                                                        Return insideLambda.ToLower()
                                                     End Function

                        Return Nothing
                    End Function

                    Public ReadOnly Property PropertyWithALambda() As String
                        Get
                            Dim ddd As Func(Of String) = Function()
                                                            Return "InsideGetter".ToLower()
                                                         End Function
                            Return Nothing
                        End Get
                    End Property
                End Class
                """, TestContext.CancellationToken,
            GetBasicResultAt(7, 16, "String.ToLower()", "CultureInfoTestClass1.LowercaseAString(String)", "String.ToLower(CultureInfo)"),
            GetBasicResultAt(12, 48, "String.ToLower()", "CultureInfoTestClass1.InsideALambda(String)", "String.ToLower(CultureInfo)"),
            GetBasicResultAt(21, 52, "String.ToLower()", "CultureInfoTestClass1.PropertyWithALambda()", "String.ToLower(CultureInfo)"));
        }

        [TestMethod]
        public async Task CA1304_MethodOverloadHasCultureInfoAsFirstArgument_VisualBasicAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""

                Imports System
                Imports System.Globalization

                Public Class CultureInfoTestClass2
                    Public Shared Sub Method()
                        MethodOverloadHasCultureInfoAsFirstArgument("aaa")
                    End Sub

                    Public Shared Sub MethodOverloadHasCultureInfoAsFirstArgument(format As String)
                        MethodOverloadHasCultureInfoAsFirstArgument(CultureInfo.CurrentCulture, format)
                    End Sub

                    Public Shared Sub MethodOverloadHasCultureInfoAsFirstArgument(provider As CultureInfo, format As String)
                        Console.WriteLine(String.Format(provider, format))
                    End Sub
                End Class
                """, TestContext.CancellationToken,
            GetBasicResultAt(7, 9, "CultureInfoTestClass2.MethodOverloadHasCultureInfoAsFirstArgument(String)", "CultureInfoTestClass2.Method()", "CultureInfoTestClass2.MethodOverloadHasCultureInfoAsFirstArgument(CultureInfo, String)"));
        }

        [TestMethod]
        public async Task CA1304_MethodOverloadHasCultureInfoAsLastArgument_VisualBasicAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""

                Imports System
                Imports System.Globalization

                Public Class CultureInfoTestClass2
                    Public Shared Sub Method()
                        MethodOverloadHasCultureInfoAsLastArgument("aaa")
                    End Sub

                    Public Shared Sub MethodOverloadHasCultureInfoAsLastArgument(format As String)
                        MethodOverloadHasCultureInfoAsLastArgument(format, CultureInfo.CurrentCulture)
                    End Sub

                    Public Shared Sub MethodOverloadHasCultureInfoAsLastArgument(format As String, provider As CultureInfo)
                        Console.WriteLine(String.Format(provider, format))
                    End Sub

                    Public Shared Sub MethodOverloadHasCultureInfoAsLastArgument(provider As CultureInfo, format As String)
                        Console.WriteLine(String.Format(provider, format))
                    End Sub
                End Class
                """, TestContext.CancellationToken,
            GetBasicResultAt(7, 9, "CultureInfoTestClass2.MethodOverloadHasCultureInfoAsLastArgument(String)", "CultureInfoTestClass2.Method()", "CultureInfoTestClass2.MethodOverloadHasCultureInfoAsLastArgument(String, CultureInfo)"));
        }

        [TestMethod]
        public async Task CA1304_MethodOverloadHasJustCultureInfo_VisualBasicAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""

                Imports System
                Imports System.Globalization

                Public Class CultureInfoTestClass2
                    Public Shared Sub Method()
                        MethodOverloadHasJustCultureInfo()
                    End Sub

                    Public Shared Sub MethodOverloadHasJustCultureInfo()
                        MethodOverloadHasJustCultureInfo(CultureInfo.CurrentCulture)
                    End Sub

                    Public Shared Sub MethodOverloadHasJustCultureInfo(provider As CultureInfo)
                        Console.WriteLine(String.Format(provider, ""))
                    End Sub
                End Class
                """, TestContext.CancellationToken,
            GetBasicResultAt(7, 9, "CultureInfoTestClass2.MethodOverloadHasJustCultureInfo()", "CultureInfoTestClass2.Method()", "CultureInfoTestClass2.MethodOverloadHasJustCultureInfo(CultureInfo)"));
        }

        [TestMethod]
        public async Task CA1304_MethodOverloadIncludeNonCandidates_VisualBasicAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""

                Imports System
                Imports System.Globalization

                Public Class CultureInfoTestClass2
                    Public Shared Sub Method()
                        MethodOverloadCount3()
                    End Sub

                    Public Shared Sub MethodOverloadCount3()
                        MethodOverloadCount3(CultureInfo.CurrentCulture)
                    End Sub

                    Public Shared Sub MethodOverloadCount3(provider As CultureInfo)
                        Console.WriteLine(String.Format(provider, ""))
                    End Sub

                    Public Shared Sub MethodOverloadCount3(b As String)
                    End Sub
                End Class
                """, TestContext.CancellationToken,
            GetBasicResultAt(7, 9, "CultureInfoTestClass2.MethodOverloadCount3()", "CultureInfoTestClass2.Method()", "CultureInfoTestClass2.MethodOverloadCount3(CultureInfo)"));
        }

        [TestMethod]
        public async Task CA1304_MethodOverloadWithJustCultureInfoAsExtraParameter_VisualBasicAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""

                Imports System
                Imports System.Globalization

                Public Class CultureInfoTestClass2
                    Public Shared Sub Method()
                        MethodOverloadWithJustCultureInfoAsExtraParameter(2, 3)
                    End Sub

                    Public Shared Sub MethodOverloadWithJustCultureInfoAsExtraParameter(a As Integer, b As Integer)
                        MethodOverloadWithJustCultureInfoAsExtraParameter(a, b, CultureInfo.CurrentCulture)
                    End Sub

                    Public Shared Sub MethodOverloadWithJustCultureInfoAsExtraParameter(a As Integer, b As Integer, provider As CultureInfo)
                        Console.WriteLine(String.Format(provider, ""))
                    End Sub
                End Class
                """, TestContext.CancellationToken,
            GetBasicResultAt(7, 9, "CultureInfoTestClass2.MethodOverloadWithJustCultureInfoAsExtraParameter(Integer, Integer)", "CultureInfoTestClass2.Method()", "CultureInfoTestClass2.MethodOverloadWithJustCultureInfoAsExtraParameter(Integer, Integer, CultureInfo)"));
        }

        [TestMethod]
        public async Task CA1304_NoDiagnostics_VisualBasicAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System
                Imports System.Globalization

                Public Class CultureInfoTestClass2
                    Public Shared Sub Method()
                        ' No Diag - Inherited CultureInfo
                        MethodOverloadHasInheritedCultureInfo("aaa")
                        ' No Diag - There are more parameters apart from CultureInfo
                        MethodOverloadHasMoreThanCultureInfo("aaa")
                        ' No Diag - The CultureInfo parameter is neither the first parameter nor the last parameter
                        MethodOverloadWithJustCultureInfoAsInbetweenParameter("", "")
                    End Sub

                    Public Shared Sub MethodOverloadHasInheritedCultureInfo(format As String)
                        MethodOverloadHasInheritedCultureInfo(New DerivedCultureInfo(""), format)
                    End Sub

                    Public Shared Sub MethodOverloadHasInheritedCultureInfo(provider As DerivedCultureInfo, format As String)
                        Console.WriteLine(String.Format(provider, format))
                    End Sub

                    Public Shared Sub MethodOverloadHasMoreThanCultureInfo(format As String)
                        MethodOverloadHasMoreThanCultureInfo(format, Nothing, CultureInfo.CurrentCulture)
                    End Sub

                    Public Shared Sub MethodOverloadHasMoreThanCultureInfo(format As String, what As String, provider As CultureInfo)
                        Console.WriteLine(String.Format(provider, format))
                    End Sub

                    Public Shared Sub MethodOverloadWithJustCultureInfoAsInbetweenParameter(a As String, b As String)
                        MethodOverloadWithJustCultureInfoAsInbetweenParameter(a, CultureInfo.CurrentCulture, b)
                    End Sub

                    Public Shared Sub MethodOverloadWithJustCultureInfoAsInbetweenParameter(a As String, provider As CultureInfo, b As String)
                        Console.WriteLine(String.Format(provider, ""))
                    End Sub
                End Class

                Public Class DerivedCultureInfo
                    Inherits CultureInfo
                    Public Sub New(name As String)
                        MyBase.New(name)
                    End Sub
                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod, WorkItem(3204, "https://github.com/dotnet/roslyn-analyzers/issues/3204")]
        // Diagnostics
        [DataRow("")]
        // No diagnostics
        [DataRow("dotnet_code_quality.CA1304.excluded_symbol_names = M1")]
        [DataRow("dotnet_code_quality.CA1304.excluded_symbol_names = M:NS.C.M1(System.String)")]
        [DataRow("dotnet_code_quality.CA1304.excluded_symbol_names = T:NS.C")]
        [DataRow("dotnet_code_quality.CA1304.excluded_symbol_names = N:NS")]
        [DataRow("dotnet_code_quality.excluded_symbol_names = M1")]
        [DataRow("dotnet_code_quality.excluded_symbol_names = M:NS.C.M1(System.String)")]
        [DataRow("dotnet_code_quality.excluded_symbol_names = T:NS.C")]
        [DataRow("dotnet_code_quality.excluded_symbol_names = N:NS")]
        [DataRow("dotnet_code_quality.CA1304.excluded_symbol_names = M*")]
        public async Task CA1034_ExcludedSymbolsOptionAsync(string editorConfigText)
        {
            var csharpTest = new VerifyCS.Test
            {
                TestState =
                {
                    Sources =
                    {
                        """

                            using System.Globalization;

                            namespace NS
                            {
                                public class C
                                {
                                    public void M1(string s) {}
                                    public void M1(string s, CultureInfo ci) {}

                                    public void M()
                                    {
                                        M1("aaa");
                                    }
                                }
                            }
                            """,
                    },
                    AnalyzerConfigFiles = { ("/.editorconfig", $"""
                        root = true

                        [*]
                        {editorConfigText}

                        """), },
                },
            };

            if (editorConfigText.Length == 0)
            {
                csharpTest.ExpectedDiagnostics.Add(GetCSharpResultAt(13, 13, "C.M1(string)", "C.M()", "C.M1(string, CultureInfo)"));
            }

            await csharpTest.RunAsync(TestContext.CancellationToken);

            var vbTest = new VerifyVB.Test
            {
                TestState =
                {
                    Sources =
                    {
                        """

                            Imports System.Globalization

                            Namespace NS
                                Public Class C
                                    Public Sub M1(ByVal s As String)
                                    End Sub

                                    Public Sub M1(ByVal s As String, ByVal ci As CultureInfo)
                                    End Sub

                                    Public Sub M()
                                        M1("aaa")
                                    End Sub
                                End Class
                            End Namespace
                            """,
                    },
                    AnalyzerConfigFiles = { ("/.editorconfig", $"""
                        root = true

                        [*]
                        {editorConfigText}

                        """), },
                },
            };

            if (editorConfigText.Length == 0)
            {
                vbTest.ExpectedDiagnostics.Add(GetBasicResultAt(13, 13, "C.M1(String)", "C.M()", "C.M1(String, CultureInfo)"));
            }

            await vbTest.RunAsync(TestContext.CancellationToken);
        }

        private static DiagnosticResult GetCSharpResultAt(int line, int column, string invocation, string containingMethod, string preferredOverload) =>
#pragma warning disable RS0030 // Do not use banned APIs
            VerifyCS.Diagnostic()
                .WithLocation(line, column)
#pragma warning restore RS0030 // Do not use banned APIs
                .WithArguments(invocation, containingMethod, preferredOverload);

        private static DiagnosticResult GetBasicResultAt(int line, int column, string invocation, string containingMethod, string preferredOverload) =>
#pragma warning disable RS0030 // Do not use banned APIs
            VerifyVB.Diagnostic()
                .WithLocation(line, column)
#pragma warning restore RS0030 // Do not use banned APIs
                .WithArguments(invocation, containingMethod, preferredOverload);
    }
}
