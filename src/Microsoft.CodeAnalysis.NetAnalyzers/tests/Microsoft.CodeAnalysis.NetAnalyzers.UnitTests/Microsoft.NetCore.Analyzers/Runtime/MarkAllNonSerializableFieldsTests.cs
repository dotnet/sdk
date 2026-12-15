// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using Microsoft.CodeAnalysis.Testing;
using Test.Utilities;
using VerifyCS = Test.Utilities.CSharpCodeFixVerifier<
    Microsoft.NetCore.Analyzers.Runtime.SerializationRulesDiagnosticAnalyzer,
    Microsoft.NetCore.CSharp.Analyzers.Runtime.CSharpMarkAllNonSerializableFieldsFixer>;
using VerifyVB = Test.Utilities.VisualBasicCodeFixVerifier<
    Microsoft.NetCore.Analyzers.Runtime.SerializationRulesDiagnosticAnalyzer,
    Microsoft.NetCore.VisualBasic.Analyzers.Runtime.BasicMarkAllNonSerializableFieldsFixer>;

namespace Microsoft.NetCore.Analyzers.Runtime.UnitTests
{
    [TestClass]
    public class MarkAllNonSerializableFieldsTests
    {
        public TestContext TestContext { get; set; }

        [TestMethod]
        [WorkItem(858655, "DevDiv")]
        public async Task CA2235WithOnlyPrimitiveFieldsAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                                using System;

                                [Serializable]
                                public class CA2235WithOnlyPrimitiveFields
                                {
                                    public string s1;
                                    internal string s2;
                                    private string s3;

                                    public int i1;
                                    internal int i2;
                                    private int i3;

                                    public bool b1;
                                    internal bool b2;
                                    private bool b3;
                                }
                """, TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                                Imports System

                                <Serializable>
                                Public Class CA2235WithOnlyPrimitiveFields

                                    Public s1 As String
                                    Friend s2 As String
                                    Private s3 As String

                                    Public i1 As Integer
                                    Friend i2 As Integer
                                    Private i3 As Integer

                                    Public b1 As Boolean
                                    Friend b2 As Boolean
                                    Private b3 As Boolean
                                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA2235WithConstPrimitiveFieldsAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                                using System;

                                [Serializable]
                                public class CA2235WithConstPrimitiveFields
                                {
                                    public const int i1 = 42;
                                    internal const int i2 = 54;
                                    private const int i3 = 96;
                                }
                """, TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                                Imports System

                                <Serializable>
                                Public Class CA2235WithConstPrimitiveFields

                                    Public Const i1 As Integer = 42
                                    Friend Const i2 As Integer = 54
                                    Private Const i3 As Integer = 96
                                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA2235WithPrimitiveGetOnlyPropertiesAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                                using System;

                                [Serializable]
                                public class CA2235WithPrimitiveGetOnlyProperties
                                {
                                    public int I1 { get; } = 42;
                                    internal int I2 { get; } = 54;
                                    private int I3 { get; } = 96;
                                }
                """, TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                                Imports System

                                <Serializable>
                                Public Class CA2235WithPrimitiveGetOnlyProperties

                                    Public ReadOnly Property I1 As Integer
                                        Get
                                            Return 42
                                        End Get
                                    End Property

                                    Friend ReadOnly Property I2 As Integer
                                        Get
                                            Return 54
                                        End Get
                                    End Property

                                    Private ReadOnly Property I3 As Integer
                                        Get
                                            Return 96
                                        End Get
                                    End Property

                                   ' Using auto-implemented property syntax
                                    Public Property AI1 As Integer = 42
                                    Friend Property AI2 As Integer = 54
                                    Private Property AI3 As Integer = 96
                                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA2235WithSerializableLibraryTypesAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                                using System;
                                using System.Text.RegularExpressions;

                                [Serializable]
                                public class CA2235WithSerializableLibraryTypes
                                {
                                    public Regex R = new Regex(@"\w+");
                                    public Nullable<int> NI = new Nullable<int>(42);
                                    public bool? NB = true;
                                    public Version V = new Version(1, 1, 12, 2);
                                }
                """, TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                                Imports System
                                Imports System.Text.RegularExpressions

                                <Serializable>
                                Public Class CA2235WithSerializableLibraryTypes
                                    Public R As Regex = New Regex("\w+")
                                    Public NI As Nullable(Of Integer) = new Nullable(Of Integer)(42)
                                    Public NB As Boolean? = true
                                    Public V As Version = New Version(1, 1, 12, 2)
                                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        [WorkItem(279, "https://github.com/dotnet/roslyn-analyzers/issues/279")]
        public async Task CA2235WithNonSerializedAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                                using System;

                                [Serializable]
                                public class CA2235WithOnlyPrimitiveFields
                                {
                                        [NonSerialized]
                                        public Action<string> SomeAction;
                                }
                """, TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                                Imports System

                                <Serializable>
                                Public Class CA2235WithOnlyPrimitiveFields
                                        <NonSerialized>
                                        Public SomeAction As Action(Of String)
                                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA2235WithOnlySerializableFieldsAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                                using System;
                                [Serializable]
                                public class SerializableType { }

                                [Serializable]
                                public class CA2235WithOnlySerializableFields
                                {
                                    public SerializableType s1;
                                    internal SerializableType s2;
                                    private SerializableType s3;
                                }
                """, TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                                Imports System
                                <Serializable>
                                Public Class SerializableType
                                End Class

                                <Serializable>
                                Public Class CA2235WithOnlySerializableFields

                                    Public s1 As SerializableType
                                    Friend s2 As SerializableType
                                    Private s3 As SerializableType
                                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA2235WithNonPublicNonSerializableFieldsAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                                using System;
                                public class NonSerializableType { }

                                [Serializable]
                                public class SerializableType { }

                                [Serializable]
                                public class CA2235WithNonPublicNonSerializableFields
                                {
                                    public SerializableType s1;
                                    internal NonSerializableType s2;
                                    private NonSerializableType s3;
                                }
                """, TestContext.CancellationToken,
                GetCA2235CSharpResultAt(12, 50, "s2", "CA2235WithNonPublicNonSerializableFields", "NonSerializableType"),
                GetCA2235CSharpResultAt(13, 49, "s3", "CA2235WithNonPublicNonSerializableFields", "NonSerializableType"));

            await VerifyVB.VerifyAnalyzerAsync("""

                                Imports System
                                Public Class NonSerializableType
                                End Class
                                <Serializable>
                                Public Class SerializableType
                                End Class

                                <Serializable>
                                Public Class CA2235WithNonPublicNonSerializableFields
                                    Public s1 As SerializableType
                                    Friend s2 As NonSerializableType
                                    Private s3 As NonSerializableType
                                End Class
                """, TestContext.CancellationToken,
                GetCA2235BasicResultAt(12, 28, "s2", "CA2235WithNonPublicNonSerializableFields", "NonSerializableType"),
                GetCA2235BasicResultAt(13, 29, "s3", "CA2235WithNonPublicNonSerializableFields", "NonSerializableType"));
        }

        [TestMethod]
        public async Task CA2235WithNonPublicNonSerializableFieldsWithScopeAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                                using System;
                                public class NonSerializableType { }

                                [Serializable]
                                public class SerializableType { }

                                [Serializable]
                                public class CA2235WithNonPublicNonSerializableFields
                                {
                                    public SerializableType s1;
                                    internal NonSerializableType s2;
                                    private NonSerializableType s3;
                                }

                                [Serializable]
                                public class Sample
                                {
                                    public SerializableType s1;
                                    internal NonSerializableType {|CA2235:s2|};
                                    private NonSerializableType {|CA2235:s3|};
                                }
                """, TestContext.CancellationToken,
                GetCA2235CSharpResultAt(12, 50, "s2", "CA2235WithNonPublicNonSerializableFields", "NonSerializableType"),
                GetCA2235CSharpResultAt(13, 49, "s3", "CA2235WithNonPublicNonSerializableFields", "NonSerializableType"));

            await VerifyVB.VerifyAnalyzerAsync("""

                                Imports System
                                Public Class NonSerializableType
                                End Class
                                <Serializable>
                                Public Class SerializableType
                                End Class

                                <Serializable>
                                Public Class CA2235WithNonPublicNonSerializableFields
                                    Public s1 As SerializableType
                                    Friend s2 As NonSerializableType
                                    Private s3 As NonSerializableType
                                End Class

                                <Serializable>
                                Public Class Sample
                                    Public s1 As SerializableType
                                    Friend {|CA2235:s2|} As NonSerializableType
                                    Private {|CA2235:s3|} As NonSerializableType
                                End Class
                """, TestContext.CancellationToken,
                GetCA2235BasicResultAt(12, 28, "s2", "CA2235WithNonPublicNonSerializableFields", "NonSerializableType"),
                GetCA2235BasicResultAt(13, 29, "s3", "CA2235WithNonPublicNonSerializableFields", "NonSerializableType"));
        }

        [TestMethod]
        public async Task CA2235InternalWithNonPublicNonSerializableFieldsAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                                using System;
                                public class NonSerializableType { }

                                [Serializable]
                                public class SerializableType { }

                                [Serializable]
                                internal class CA2235InternalWithNonPublicNonSerializableFields
                                {
                                    public NonSerializableType s1;
                                    internal SerializableType s2;
                                    private NonSerializableType s3;
                                }
                """, TestContext.CancellationToken,
                GetCA2235CSharpResultAt(11, 48, "s1", "CA2235InternalWithNonPublicNonSerializableFields", "NonSerializableType"),
                GetCA2235CSharpResultAt(13, 49, "s3", "CA2235InternalWithNonPublicNonSerializableFields", "NonSerializableType"));

            await VerifyVB.VerifyAnalyzerAsync("""

                                Imports System
                                Public Class NonSerializableType
                                End Class
                                <Serializable>
                                Public Class SerializableType
                                End Class

                                <Serializable>
                                Friend Class CA2235InternalWithNonPublicNonSerializableFields
                                    Public s1 As NonSerializableType
                                    Friend s2 As SerializableType
                                    Private s3 As NonSerializableType
                                End Class
                """, TestContext.CancellationToken,
                GetCA2235BasicResultAt(11, 28, "s1", "CA2235InternalWithNonPublicNonSerializableFields", "NonSerializableType"),
                GetCA2235BasicResultAt(13, 29, "s3", "CA2235InternalWithNonPublicNonSerializableFields", "NonSerializableType"));
        }

        [TestMethod]
        public async Task CA2235WithNonSerializableAutoPropertiesAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                                using System;
                                public class NonSerializableType { }

                                [Serializable]
                                public class SerializableType { }

                                [Serializable]
                                internal class CA2235WithNonSerializableAutoProperties
                                {
                                    public SerializableType s1;
                                    internal NonSerializableType s2 {get; set; }
                                }
                """, TestContext.CancellationToken,
                GetCA2235CSharpResultAt(12, 50, "s2", "CA2235WithNonSerializableAutoProperties", "NonSerializableType"));

            await VerifyVB.VerifyAnalyzerAsync("""

                                Imports System
                                Public Class NonSerializableType
                                End Class
                                <Serializable>
                                Public Class SerializableType
                                End Class

                                <Serializable>
                                Friend Class CA2235WithNonSerializableAutoProperties
                                    Public s1 As SerializableType
                                    Friend Property s2 As NonSerializableType
                                End Class
                """, TestContext.CancellationToken,
                GetCA2235BasicResultAt(12, 37, "s2", "CA2235WithNonSerializableAutoProperties", "NonSerializableType"));
        }

        [TestMethod]
        public async Task CA2235WithArrayTypeAsync()
        {
            await new VerifyCS.Test
            {
                ReferenceAssemblies = ReferenceAssemblies.NetFramework.Net472.Default,
                TestCode = """

                                    using System;
                                    public class NonSerializableType { }

                                    [Serializable]
                                    public class SerializableType { }

                                    [Serializable]
                                    internal class CA2235WithNonSerializableArray
                                    {
                                        public SerializableType[] s1;
                                        internal NonSerializableType[] s2;
                                    }
                    """,
                ExpectedDiagnostics =
                {
                    // Test0.cs(12,52): warning CA2235: Field s2 is a member of type CA2235WithNonSerializableArray which is serializable but is of type NonSerializableType[] which is not serializable
                    GetCA2235CSharpResultAt(12, 52, "s2", "CA2235WithNonSerializableArray", "NonSerializableType[]"),
                },
            }.RunAsync(TestContext.CancellationToken);

            await new VerifyVB.Test
            {
                ReferenceAssemblies = ReferenceAssemblies.NetFramework.Net472.Default,
                TestCode = """

                                    Imports System
                                    Public Class NonSerializableType
                                    End Class
                                    <Serializable>
                                    Public Class SerializableType
                                    End Class

                                    <Serializable>
                                    Friend Class CA2235WithNonSerializableArray
                                        Public s1 As SerializableType()
                                        Friend Property s2 As NonSerializableType()
                                    End Class
                    """,
                ExpectedDiagnostics =
                {
                    // Test0.vb(12,37): warning CA2235: Field s2 is a member of type CA2235WithNonSerializableArray which is serializable but is of type NonSerializableType() which is not serializable
                    GetCA2235BasicResultAt(12, 37, "s2", "CA2235WithNonSerializableArray", "NonSerializableType()"),
                },
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA2235WithEnumTypeAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                                using System;
                                internal enum E1
                                {
                                    F1 = 0
                                }

                                internal enum E2 : long
                                {
                                    F1 = 0
                                }

                                [Serializable]
                                internal class CA2235WithEnumFields
                                {
                                    public E1 s1;
                                    internal E2 s2;
                                }
                """, TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                                Imports System
                                Friend Enum E1
                                    F1 = 0
                                End Enum

                                Friend Enum E2 As Long
                                    F1 = 0
                                End Enum

                                <Serializable>
                                Friend Class CA2235WithEnumFields
                                    Public s1 As E1
                                    Friend Property s2 As E2
                                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod, WorkItem(1510, "https://github.com/dotnet/roslyn-analyzers/issues/1510")]
        public async Task CA2235WithDateTimeTypeAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                                using System;

                                [Serializable]
                                internal class CA2235WithDateTimeField
                                {
                                    public DateTime s1;
                                }
                """, TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                                Imports System

                                <Serializable>
                                Friend Class CA2235WithDateTimeField
                                    Public s1 As DateTime
                                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod, WorkItem(1510, "https://github.com/dotnet/roslyn-analyzers/issues/1510")]
        public async Task CA2235WithNullableTypeAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                                using System;

                                [Serializable]
                                internal class CA2235WithNullableField
                                {
                                    public long? s1;
                                }
                """, TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                                Imports System

                                <Serializable>
                                Friend Class CA2235WithNullableField
                                    Public s1 As Long?
                                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA2235WithSpecialSerializableTypeFieldsAsync()
        {
            // Interface, type parameter and delegate fields are always considered serializable.
            await VerifyCS.VerifyAnalyzerAsync("""
                                using System;
                                interface I
                                {
                                }

                                [Serializable]
                                internal class GenericType<T>
                                {
                                    public I s1;
                                    internal T s2;
                                    private delegate void s3();
                                }
                """, TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                                Imports System
                                Friend Interface I
                                End Interface

                                <Serializable>
                                Friend Class GenericType(Of T)
                                    Public s1 As I
                                    Friend s2 As T
                                    Private Delegate Sub s3()
                                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod, WorkItem(1883, "https://github.com/dotnet/roslyn-analyzers/issues/1883")]
        public async Task CA2235WithNonInstanceFieldsOfNonSerializableTypeAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                                using System;
                                public class NonSerializableType { }

                                [Serializable]
                                internal class CA2235WithNonInstanceFieldsOfNonSerializableType
                                {
                                    public const NonSerializableType s1 = null;
                                    public static NonSerializableType s2;
                                }
                """, TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                                Imports System
                                Public Class NonSerializableType
                                End Class

                                <Serializable>
                                Friend Class CA2235WithNonInstanceFieldsOfNonSerializableType
                                    Public Const s1 As Object = Nothing
                                    Public Shared s2 As NonSerializableType
                                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod, WorkItem(1970, "https://github.com/dotnet/roslyn-analyzers/issues/1970")]
        public async Task CA2235WithISerializableImplementationAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                                using System;
                                using System.Runtime.Serialization;
                                public class NonSerializableType { }

                                [Serializable]
                                internal class CA2235WithISerializableImplementation : ISerializable
                                {
                                    private NonSerializableType _nonSerializable;
                                    public CA2235WithISerializableImplementation(SerializationInfo info, StreamingContext context) { }
                                    public void GetObjectData(SerializationInfo info, StreamingContext context) { }
                                }
                """, TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                                Imports System
                                Imports System.Runtime.Serialization
                                Public Class NonSerializableType
                                End Class

                                <Serializable>
                                Friend Class CA2235WithISerializableImplementation
                                    Implements ISerializable
                                    Private _nonSerializable As NonSerializableType
                                    Private Sub New(Info As SerializationInfo, Context As StreamingContext)
                                    End Sub
                                    Private Sub GetObjectData(Info As SerializationInfo, Context As StreamingContext) Implements ISerializable.GetObjectData
                                    End Sub
                                End Class
                """, TestContext.CancellationToken);
        }

        internal static readonly string CA2235Message = MicrosoftNetCoreAnalyzersResources.MarkAllNonSerializableFieldsMessage;

        private static DiagnosticResult GetCA2235CSharpResultAt(int line, int column, string fieldName, string containerName, string typeName) =>
#pragma warning disable RS0030 // Do not use banned APIs
            VerifyCS.Diagnostic(SerializationRulesDiagnosticAnalyzer.RuleCA2235)
                .WithLocation(line, column)
#pragma warning restore RS0030 // Do not use banned APIs
                .WithArguments(fieldName, containerName, typeName);

        private static DiagnosticResult GetCA2235BasicResultAt(int line, int column, string fieldName, string containerName, string typeName) =>
#pragma warning disable RS0030 // Do not use banned APIs
            VerifyVB.Diagnostic(SerializationRulesDiagnosticAnalyzer.RuleCA2235)
                .WithLocation(line, column)
#pragma warning restore RS0030 // Do not use banned APIs
                .WithArguments(fieldName, containerName, typeName);
    }
}
