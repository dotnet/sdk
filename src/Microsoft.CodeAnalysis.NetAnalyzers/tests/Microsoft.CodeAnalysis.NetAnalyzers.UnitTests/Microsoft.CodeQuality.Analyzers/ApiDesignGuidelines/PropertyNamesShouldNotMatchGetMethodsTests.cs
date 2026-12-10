// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis.Testing;
using Test.Utilities;
using VerifyCS = Test.Utilities.CSharpCodeFixVerifier<
    Microsoft.CodeQuality.Analyzers.ApiDesignGuidelines.PropertyNamesShouldNotMatchGetMethodsAnalyzer,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;
using VerifyVB = Test.Utilities.VisualBasicCodeFixVerifier<
    Microsoft.CodeQuality.Analyzers.ApiDesignGuidelines.PropertyNamesShouldNotMatchGetMethodsAnalyzer,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;

namespace Microsoft.CodeQuality.Analyzers.ApiDesignGuidelines.UnitTests
{
    [TestClass]
    public class PropertyNamesShouldNotMatchGetMethodsTests
    {
        public TestContext TestContext { get; set; }

        private static string FormatCSharpTestTemplate(string propertyAccessibility, string methodAccessibility) => $$"""

            using System;

            public class Test
            {
                {{propertyAccessibility}} DateTime Date { get; }
                {{methodAccessibility}} string GetDate()
                {
                    return DateTime.Today.ToString();
                }
            }
            """;

        private static string FormatCSharpNotExternallyVisibleTestTemplate(string propertyAccessibility, string methodAccessibility) => $$"""

            using System;

            internal class OuterClass
            {
                public class Test
                {
                    {{propertyAccessibility}} DateTime Date { get; }
                    {{methodAccessibility}} string GetDate()
                    {
                        return DateTime.Today.ToString();
                    }
                }
            }
            """;

        private static string FormatBasicTestTemplate(string propertyAccessibility, string methodAccessibility) => $"""

            Imports System

            Public Class Test
                {propertyAccessibility} ReadOnly Property [Date]() As DateTime
                    Get
                        Return DateTime.Today
                    End Get
                End Property
                {methodAccessibility} Function GetDate() As String
                    Return Me.Date.ToString()
                End Function 
            End Class
            """;

        private static string FormatBasicNotExternallyVisibleTestTemplate(string propertyAccessibility, string methodAccessibility) => $"""

            Imports System

            Friend Class OuterClass
                Public Class Test
                    {propertyAccessibility} ReadOnly Property [Date]() As DateTime
                        Get
                            Return DateTime.Today
                        End Get
                    End Property
                    {methodAccessibility} Function GetDate() As String
                        Return Me.Date.ToString()
                    End Function 
                End Class
            End Class

            """;

        [TestMethod]
        public async Task CSharp_CA1721_PropertyNameDoesNotMatchGetMethodName_Exposed_NoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;

                public class Test
                {
                    public DateTime Date { get; }
                    public string GetTime()
                    {
                        return DateTime.Today.ToString();
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        [DataRow("public", "public")]
        [DataRow("public", "protected")]
        [DataRow("public", "protected internal")]
        [DataRow("protected", "public")]
        [DataRow("protected", "protected")]
        [DataRow("protected", "protected internal")]
        [DataRow("protected internal", "public")]
        [DataRow("protected internal", "protected")]
        [DataRow("protected internal", "protected internal")]
        public async Task CSharp_CA1721_PropertyNamesMatchGetMethodNames_Exposed_DiagnosticsAsync(string propertyAccessibility, string methodAccessibility)
        {
            await VerifyCS.VerifyAnalyzerAsync(
                FormatCSharpTestTemplate(propertyAccessibility, methodAccessibility), TestContext.CancellationToken,
                GetCA1721CSharpResultAt(
                    line: 6,
                    column: $"    {propertyAccessibility} DateTime ".Length + 1,
                    identifierName: "Date",
                    otherIdentifierName: "GetDate"));

            await VerifyCS.VerifyAnalyzerAsync(
                FormatCSharpNotExternallyVisibleTestTemplate(propertyAccessibility, methodAccessibility), TestContext.CancellationToken);
        }

        [TestMethod]
        [DataRow("private", "private")]
        [DataRow("private", "internal")]
        [DataRow("internal", "private")]
        [DataRow("internal", "internal")]
        [DataRow("", "")]
        public async Task CSharp_CA1721_PropertyNamesMatchGetMethodNames_Unexposed_NoDiagnosticsAsync(string propertyAccessibility, string methodAccessibility)
        {
            await VerifyCS.VerifyAnalyzerAsync(FormatCSharpTestTemplate(propertyAccessibility, methodAccessibility), TestContext.CancellationToken);
        }

        [TestMethod, WorkItem(1432, "https://github.com/dotnet/roslyn-analyzers/issues/1432")]
        [DataRow("public", "private")]
        [DataRow("protected", "private")]
        [DataRow("protected internal", "private")]
        [DataRow("public", "internal")]
        [DataRow("protected", "internal")]
        [DataRow("protected internal", "internal")]
        [DataRow("public", "")]
        [DataRow("protected", "")]
        [DataRow("protected internal", "")]
        [DataRow("private", "public")]
        [DataRow("private", "protected")]
        [DataRow("private", "protected internal")]
        [DataRow("internal", "public")]
        [DataRow("internal", "protected")]
        [DataRow("internal", "protected internal")]
        [DataRow("", "public")]
        [DataRow("", "protected")]
        [DataRow("", "protected internal")]
        public async Task CSharp_CA1721_PropertyNamesMatchGetMethodNames_MixedExposure_NoDiagnosticsAsync(string propertyAccessibility, string methodAccessibility)
        {
            await VerifyCS.VerifyAnalyzerAsync(FormatCSharpTestTemplate(propertyAccessibility, methodAccessibility), TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CSharp_CA1721_PropertyNameMatchesBaseClassGetMethodName_Exposed_DiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;

                public class SomeClass
                {
                    public string GetDate()
                    {
                        return DateTime.Today.ToString();
                    }
                }

                public class SometOtherClass : SomeClass
                {
                    public DateTime Date
                    {
                        get { return DateTime.Today; }
                    }
                }
                """, TestContext.CancellationToken,
            GetCA1721CSharpResultAt(line: 14, column: 21, identifierName: "Date", otherIdentifierName: "GetDate"));
        }

        [TestMethod]
        public async Task CSharp_CA1721_GetMethodNameMatchesBaseClassPropertyName_Exposed_DiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;

                public class SomeClass
                {
                    public DateTime Date
                    {
                        get { return DateTime.Today; }
                    }
                }

                public class SometOtherClass : SomeClass
                {
                    public string GetDate()
                    {
                        return DateTime.Today.ToString();
                    }
                }
                """, TestContext.CancellationToken,
            GetCA1721CSharpResultAt(line: 14, column: 19, identifierName: "Date", otherIdentifierName: "GetDate"));
        }

        [TestMethod]
        public async Task Basic_CA1721_PropertyNameDoesNotMatchGetMethodName_Exposed_NoDiagnosticAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System

                Public Class Test
                    Public ReadOnly Property [Date]() As DateTime
                        Get
                            Return DateTime.Today
                        End Get
                    End Property
                    Public Function GetTime() As String
                        Return Me.Date.ToString()
                    End Function
                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod, WorkItem(1432, "https://github.com/dotnet/roslyn-analyzers/issues/1432")]
        [DataRow("Public", "Public")]
        [DataRow("Public", "Protected")]
        [DataRow("Public", "Protected Friend")]
        [DataRow("Protected", "Public")]
        [DataRow("Protected", "Protected")]
        [DataRow("Protected", "Protected Friend")]
        [DataRow("Protected Friend", "Public")]
        [DataRow("Protected Friend", "Protected")]
        [DataRow("Protected Friend", "Protected Friend")]
        public async Task Basic_CA1721_PropertyNamesMatchGetMethodNames_Exposed_DiagnosticsAsync(string propertyAccessibility, string methodAccessibility)
        {
            await VerifyVB.VerifyAnalyzerAsync(
                FormatBasicTestTemplate(propertyAccessibility, methodAccessibility), TestContext.CancellationToken,
                GetCA1721BasicResultAt(
                    line: 5,
                    column: $"    {propertyAccessibility} ReadOnly Property ".Length + 1,
                    identifierName: "Date",
                    otherIdentifierName: "GetDate"));

            await VerifyVB.VerifyAnalyzerAsync(
                FormatBasicNotExternallyVisibleTestTemplate(propertyAccessibility, methodAccessibility), TestContext.CancellationToken);
        }

        [TestMethod]
        [DataRow("Private", "Private")]
        [DataRow("Private", "Friend")]
        [DataRow("Friend", "Private")]
        [DataRow("Friend", "Friend")]
        public async Task Basic_CA1721_PropertyNamesMatchGetMethodNames_Unexposed_NoDiagnosticsAsync(string propertyAccessibility, string methodAccessibility)
        {
            await VerifyVB.VerifyAnalyzerAsync(FormatBasicTestTemplate(propertyAccessibility, methodAccessibility), TestContext.CancellationToken);
        }

        [TestMethod]
        [DataRow("Public", "Private")]
        [DataRow("Protected", "Private")]
        [DataRow("Protected Friend", "Private")]
        [DataRow("Public", "Friend")]
        [DataRow("Protected", "Friend")]
        [DataRow("Protected Friend", "Friend")]
        [DataRow("Private", "Public")]
        [DataRow("Private", "Protected")]
        [DataRow("Private", "Protected Friend")]
        [DataRow("Friend", "Public")]
        [DataRow("Friend", "Protected")]
        [DataRow("Friend", "Protected Friend")]
        public async Task Basic_CA1721_PropertyNamesMatchGetMethodNames_MixedExposure_NoDiagnosticsAsync(string propertyAccessibility, string methodAccessibility)
        {
            await VerifyVB.VerifyAnalyzerAsync(FormatBasicTestTemplate(propertyAccessibility, methodAccessibility), TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task Basic_CA1721_PropertyNameMatchesBaseClassGetMethodName_Exposed_DiagnosticAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""

                Imports System

                Public Class SomeClass
                    Public Function GetDate() As String
                        Return DateTime.Today.ToString()
                    End Function
                End Class

                Public Class SometOtherClass
                    Inherits SomeClass
                    Public ReadOnly Property [Date]() As DateTime
                        Get
                            Return DateTime.Today
                        End Get
                    End Property
                End Class
                """, TestContext.CancellationToken,
            GetCA1721BasicResultAt(line: 12, column: 30, identifierName: "Date", otherIdentifierName: "GetDate"));
        }

        [TestMethod]
        public async Task Basic_CA1721_GetMethodNameMatchesBaseClassPropertyName_Exposed_DiagnosticAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""

                Imports System

                Public Class SomeClass
                    Public ReadOnly Property [Date]() As DateTime
                        Get
                            Return DateTime.Today
                        End Get
                    End Property
                End Class
                Public Class SometOtherClass
                    Inherits SomeClass
                    Public Function GetDate() As String
                        Return DateTime.Today.ToString()
                    End Function
                End Class
                """, TestContext.CancellationToken,
            GetCA1721BasicResultAt(line: 13, column: 21, identifierName: "Date", otherIdentifierName: "GetDate"));
        }

        [TestMethod, WorkItem(1374, "https://github.com/dotnet/roslyn-analyzers/issues/1374")]
        public async Task CA1721_TypePropertyNoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                class T { }
                class C
                {
                    public T Type { get; }
                }
                """, TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                Class T
                End Class
                Class C
                    Public Property Type As T
                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod, WorkItem(2085, "https://github.com/dotnet/roslyn-analyzers/issues/2085")]
        public async Task CA1721_StaticAndInstanceMismatchNoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                public class C1
                {
                    public int Value { get; }
                    public static int GetValue(int i) => i;
                }

                public class C2
                {
                    public static int Value { get; }
                    public int GetValue(int i) => i;
                }
                """, TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                Public Class C1
                    Public ReadOnly Property Value As Integer

                    Public Shared Function GetValue(i As Integer) As Integer
                        Return i
                    End Function
                End Class

                Public Class C2
                    Public Shared ReadOnly Property Value As Integer

                    Public Function GetValue(i As Integer) As Integer
                        Return i
                    End Function
                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod, WorkItem(2914, "https://github.com/dotnet/roslyn-analyzers/issues/2914")]
        public async Task CA1721_OverrideNoDiagnosticButVirtualDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                public class BaseClass
                {
                    public virtual int Value { get; }
                    public virtual int GetValue(int i) => i;
                }

                public class C1 : BaseClass
                {
                    public override int Value => 42;
                }

                public class C2 : BaseClass
                {
                    public override int GetValue(int i) => i * 2;
                }

                public class C3 : BaseClass
                {
                    public override int Value => 42;
                    public override int GetValue(int i) => i * 2;
                }

                """, TestContext.CancellationToken,
            GetCA1721CSharpResultAt(line: 4, column: 24, identifierName: "Value", otherIdentifierName: "GetValue"));

            await VerifyVB.VerifyAnalyzerAsync("""

                Public Class BaseClass
                    Public Overridable ReadOnly Property Value As Integer

                    Public Overridable Function GetValue(ByVal i As Integer) As Integer
                        Return i
                    End Function
                End Class

                Public Class C1
                    Inherits BaseClass

                    Public Overrides ReadOnly Property Value As Integer
                        Get
                            Return 42
                        End Get
                    End Property
                End Class

                Public Class C2
                    Inherits BaseClass

                    Public Overrides Function GetValue(ByVal i As Integer) As Integer
                        Return i * 2
                    End Function
                End Class

                Public Class C3
                    Inherits BaseClass

                    Public Overrides ReadOnly Property Value As Integer
                        Get
                            Return 42
                        End Get
                    End Property

                    Public Overrides Function GetValue(ByVal i As Integer) As Integer
                        Return i * 2
                    End Function
                End Class

                """, TestContext.CancellationToken,
        GetCA1721BasicResultAt(line: 3, column: 42, identifierName: "Value", otherIdentifierName: "GetValue"));
        }

        [TestMethod, WorkItem(2914, "https://github.com/dotnet/roslyn-analyzers/issues/2914")]
        public async Task CA1721_OverrideWithLocalMemberDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                public class BaseClass1
                {
                    public virtual int Value { get; }
                }

                public class C1 : BaseClass1
                {
                    public override int Value => 42;
                    public int GetValue(int i) => i;
                }

                public class BaseClass2
                {
                    public virtual int GetValue(int i) => i;
                }

                public class C2 : BaseClass2
                {
                    public int Value => 42;
                    public override int GetValue(int i) => i * 2;
                }

                """, TestContext.CancellationToken,
            GetCA1721CSharpResultAt(line: 10, column: 16, identifierName: "Value", otherIdentifierName: "GetValue"),
            GetCA1721CSharpResultAt(line: 20, column: 16, identifierName: "Value", otherIdentifierName: "GetValue"));

            await VerifyVB.VerifyAnalyzerAsync("""

                Public Class BaseClass1
                    Public Overridable ReadOnly Property Value As Integer
                End Class

                Public Class C1
                    Inherits BaseClass1

                    Public Overrides ReadOnly Property Value As Integer
                        Get
                            Return 42
                        End Get
                    End Property

                    Public Function GetValue(ByVal i As Integer) As Integer
                        Return i
                    End Function
                End Class

                Public Class BaseClass2
                    Public Overridable Function GetValue(ByVal i As Integer) As Integer
                        Return i
                    End Function
                End Class

                Public Class C2
                    Inherits BaseClass2

                    Public ReadOnly Property Value As Integer
                        Get
                            Return 42
                        End Get
                    End Property

                    Public Overrides Function GetValue(ByVal i As Integer) As Integer
                        Return i * 2
                    End Function
                End Class


                """, TestContext.CancellationToken,
            GetCA1721BasicResultAt(line: 15, column: 21, identifierName: "Value", otherIdentifierName: "GetValue"),
            GetCA1721BasicResultAt(line: 29, column: 30, identifierName: "Value", otherIdentifierName: "GetValue"));
        }

        [TestMethod, WorkItem(2914, "https://github.com/dotnet/roslyn-analyzers/issues/2914")]
        public async Task CA1721_OverrideMultiLevelDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                public class MyBaseClass
                {
                    public virtual int GetValue(int i) => i;
                    public virtual int Something { get; }
                }

                public class MyClass : MyBaseClass
                {
                    public virtual int Value { get; }
                    public virtual int GetSomething(int i) => i;
                }

                public class MySubClass : MyClass
                {
                    public override int GetValue(int i) => 2;
                    public override int Value => 2;
                    public override int GetSomething(int i) => 2;
                    public override int Something => 2;
                }

                """, TestContext.CancellationToken,
            GetCA1721CSharpResultAt(line: 10, column: 24, identifierName: "Value", otherIdentifierName: "GetValue"),
            GetCA1721CSharpResultAt(line: 11, column: 24, identifierName: "Something", otherIdentifierName: "GetSomething"));

            await VerifyVB.VerifyAnalyzerAsync("""

                Public Class MyBaseClass
                    Public Overridable Function GetValue(ByVal i As Integer) As Integer
                        Return i
                    End Function

                    Public Overridable ReadOnly Property Something As Integer
                End Class

                Public Class [MyClass]
                    Inherits MyBaseClass

                    Public Overridable ReadOnly Property Value As Integer

                    Public Overridable Function GetSomething(ByVal i As Integer) As Integer
                        Return i
                    End Function
                End Class

                Public Class MySubClass
                    Inherits [MyClass]

                    Public Overrides Function GetValue(ByVal i As Integer) As Integer
                        Return 2
                    End Function

                    Public Overrides ReadOnly Property Value As Integer
                        Get
                            Return 2
                        End Get
                    End Property

                    Public Overrides Function GetSomething(ByVal i As Integer) As Integer
                        Return 2
                    End Function

                    Public Overrides ReadOnly Property Something As Integer
                        Get
                            Return 2
                        End Get
                    End Property
                End Class

                """, TestContext.CancellationToken,
            GetCA1721BasicResultAt(line: 13, column: 42, identifierName: "Value", otherIdentifierName: "GetValue"),
            GetCA1721BasicResultAt(line: 15, column: 33, identifierName: "Something", otherIdentifierName: "GetSomething"));
        }

        [TestMethod, WorkItem(2956, "https://github.com/dotnet/roslyn-analyzers/issues/2956")]
        public async Task CA1721_Obsolete_NoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;

                public class C1
                {
                    [Obsolete("Use the method.")]
                    public int PropertyValue => 1;

                    public int GetPropertyValue()
                    {
                        return 1;
                    }
                }

                public class C2
                {
                    public int PropertyValue => 1;

                    [Obsolete("Use the property.")]
                    public int GetPropertyValue()
                    {
                        return 1;
                    }
                }

                public class C3
                {
                    [Obsolete("Deprecated")]
                    public int PropertyValue => 1;

                    [Obsolete("Deprecated")]
                    public int GetPropertyValue()
                    {
                        return 1;
                    }
                }
                """, TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System

                Public Class C1
                    <Obsolete("Use the method.")>
                    Public ReadOnly Property PropertyValue As Integer
                        Get
                            Return 1
                        End Get
                    End Property

                    Public Function GetPropertyValue() As Integer
                        Return 1
                    End Function
                End Class

                Public Class C2
                    Public ReadOnly Property PropertyValue As Integer
                        Get
                            Return 1
                        End Get
                    End Property

                    <Obsolete("Use the property.")>
                    Public Function GetPropertyValue() As Integer
                        Return 1
                    End Function
                End Class

                Public Class C3
                    <Obsolete("Deprecated")>
                    Public ReadOnly Property PropertyValue As Integer
                        Get
                            Return 1
                        End Get
                    End Property

                    <Obsolete("Deprecated")>
                    Public Function GetPropertyValue() As Integer
                        Return 1
                    End Function
                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod, WorkItem(2956, "https://github.com/dotnet/roslyn-analyzers/issues/2956")]
        public async Task CA1721_OnlyOneOverloadObsolete_DiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;

                public class C
                {
                    public int PropertyValue => 1;

                    [Obsolete("Use the property.")]
                    public int GetPropertyValue()
                    {
                        return 1;
                    }

                    public int GetPropertyValue(int i)
                    {
                        return i;
                    }
                }
                """, TestContext.CancellationToken,
                GetCA1721CSharpResultAt(6, 16, "PropertyValue", "GetPropertyValue"));

            await VerifyVB.VerifyAnalyzerAsync("""

                Imports System

                Public Class C
                    Public ReadOnly Property PropertyValue As Integer
                        Get
                            Return 1
                        End Get
                    End Property

                    <Obsolete("Use the property.")>
                    Public Function GetPropertyValue() As Integer
                        Return 1
                    End Function

                    Public Function GetPropertyValue(i As Integer) As Integer
                        Return i
                    End Function
                End Class
                """, TestContext.CancellationToken,
                GetCA1721BasicResultAt(5, 30, "PropertyValue", "GetPropertyValue"));
        }

        [TestMethod, WorkItem(2956, "https://github.com/dotnet/roslyn-analyzers/issues/2956")]
        public async Task CA1721_AllOverloadsObsolete_NoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;

                public class C
                {
                    public int PropertyValue => 1;

                    [Obsolete("Use the property.")]
                    public int GetPropertyValue()
                    {
                        return 1;
                    }

                    [Obsolete("Use the property.")]
                    public int GetPropertyValue(int i)
                    {
                        return i;
                    }
                }
                """, TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System

                Public Class C
                    Public ReadOnly Property PropertyValue As Integer
                        Get
                            Return 1
                        End Get
                    End Property

                    <Obsolete("Use the property.")>
                    Public Function GetPropertyValue() As Integer
                        Return 1
                    End Function

                    <Obsolete("Use the property.")>
                    Public Function GetPropertyValue(i As Integer) As Integer
                        Return i
                    End Function
                End Class
                """, TestContext.CancellationToken);
        }

        #region Helpers

        private static DiagnosticResult GetCA1721CSharpResultAt(int line, int column, string identifierName, string otherIdentifierName)
#pragma warning disable RS0030 // Do not use banned APIs
            => VerifyCS.Diagnostic()
                .WithLocation(line, column)
#pragma warning restore RS0030 // Do not use banned APIs
                .WithArguments(identifierName, otherIdentifierName);

        private static DiagnosticResult GetCA1721BasicResultAt(int line, int column, string identifierName, string otherIdentifierName)
#pragma warning disable RS0030 // Do not use banned APIs
            => VerifyVB.Diagnostic()
                .WithLocation(line, column)
#pragma warning restore RS0030 // Do not use banned APIs
                .WithArguments(identifierName, otherIdentifierName);

        #endregion
    }
}
