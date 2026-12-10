// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Testing;
using Test.Utilities;
using VerifyCS = Test.Utilities.CSharpSecurityCodeFixVerifier<
    Microsoft.NetCore.Analyzers.Security.DoNotUseInsecureDeserializerJsonNetWithoutBinder,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;
using VerifyVB = Test.Utilities.VisualBasicSecurityCodeFixVerifier<
    Microsoft.NetCore.Analyzers.Security.DoNotUseInsecureDeserializerJsonNetWithoutBinder,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;

namespace Microsoft.NetCore.Analyzers.Security.UnitTests
{
    [TestProperty(Traits.DataflowAnalysis, Traits.Dataflow.PropertySetAnalysis)]
    [TestClass]
    public class DoNotUseInsecureDeserializerJsonNetWithoutBinderTests
    {
        public TestContext TestContext { get; set; }

        private static readonly DiagnosticDescriptor DefinitelyRule =
            DoNotUseInsecureDeserializerJsonNetWithoutBinder.DefinitelyInsecureSerializer;
        private static readonly DiagnosticDescriptor MaybeRule =
            DoNotUseInsecureDeserializerJsonNetWithoutBinder.MaybeInsecureSerializer;

        [TestMethod]
        [CombinatorialData]
        public async Task SafeConstructorWithUnrelatedByteArrays_CSharp_NoDiagnosticAsync(NewtonsoftJsonVersion version)
        {
            string calls = string.Concat(Enumerable.Repeat("Bytes(1, 2, 3, 4);\n", 64));
            Assert.AreEqual(0, await GetValueContentAnalysisCountAsync(version, $$"""
                using Newtonsoft.Json;

                class C
                {
                    static void Bytes(params byte[] values) { }

                    void Method()
                    {
                        {{calls}}
                        JsonSerializer serializer = new JsonSerializer();
                    }
                }
                """));
        }

        [TestMethod]
        [CombinatorialData]
        public async Task TypeNameHandlingSetInHelper_CSharp_DiagnosticAsync(NewtonsoftJsonVersion version)
        {
            int count = await GetValueContentAnalysisCountAsync(version, """
                using Newtonsoft.Json;

                class C
                {
                    static void Configure(JsonSerializer serializer)
                    {
                        serializer.TypeNameHandling = TypeNameHandling.All;
                    }

                    object Method(JsonReader reader)
                    {
                        JsonSerializer serializer = new JsonSerializer();
                        Configure(serializer);
                        return serializer.Deserialize(reader);
                    }
                }
                """,
                GetCSharpResultAt(14, 16, DefinitelyRule));
            Assert.IsGreaterThan(0, count);
        }

        [TestMethod]
        [CombinatorialData]
        public async Task TypeNameHandlingSetInHelper_VB_DiagnosticAsync(NewtonsoftJsonVersion version)
        {
            await VerifyBasicWithJsonNetAsync(version, """
                Imports Newtonsoft.Json

                Public Class C
                    Private Shared Sub Configure(serializer As JsonSerializer)
                        serializer.TypeNameHandling = TypeNameHandling.All
                    End Sub

                    Public Function Method(reader As JsonReader) As Object
                        Dim serializer As New JsonSerializer()
                        Configure(serializer)
                        Return serializer.Deserialize(reader)
                    End Function
                End Class
                """,
                GetBasicResultAt(11, 16, DefinitelyRule));
        }

        [TestMethod]
        [CombinatorialData]
        public async Task DocSample1_CSharp_ViolationAsync(NewtonsoftJsonVersion version)
        {
            await VerifyCSharpWithJsonNetAsync(version, """

                using Newtonsoft.Json;

                public class BookRecord
                {
                    public string Title { get; set; }
                    public object Location { get; set; }
                }

                public abstract class Location
                {
                    public string StoreId { get; set; }
                }

                public class AisleLocation : Location
                {
                    public char Aisle { get; set; }
                    public byte Shelf { get; set; }
                }

                public class WarehouseLocation : Location
                {
                    public string Bay { get; set; }
                    public byte Shelf { get; set; }
                }

                public class ExampleClass
                {
                    public BookRecord DeserializeBookRecord(JsonReader reader)
                    {
                        JsonSerializer jsonSerializer = new JsonSerializer();
                        jsonSerializer.TypeNameHandling = TypeNameHandling.Auto;
                        return jsonSerializer.Deserialize<BookRecord>(reader);    // CA2329 violation
                    }
                }

                """,
            GetCSharpResultAt(33, 16, DefinitelyRule));
        }

        [TestMethod]
        [CombinatorialData]
        public async Task DocSample1_VB_ViolationAsync(NewtonsoftJsonVersion version)
        {
            await VerifyBasicWithJsonNetAsync(version, """

                Imports Newtonsoft.Json

                Public Class BookRecord
                    Public Property Title As String
                    Public Property Location As Location
                End Class

                Public MustInherit Class Location
                    Public Property StoreId As String
                End Class

                Public Class AisleLocation
                    Inherits Location

                    Public Property Aisle As Char
                    Public Property Shelf As Byte
                End Class

                Public Class WarehouseLocation
                    Inherits Location

                    Public Property Bay As String
                    Public Property Shelf As Byte
                End Class

                Public Class ExampleClass
                    Public Function DeserializeBookRecord(reader As JsonReader) As BookRecord
                        Dim jsonSerializer As JsonSerializer = New JsonSerializer()
                        jsonSerializer.TypeNameHandling = TypeNameHandling.Auto
                        Return JsonSerializer.Deserialize(Of BookRecord)(reader)    ' CA2329 violation
                    End Function
                End Class

                """,
                GetBasicResultAt(31, 16, DefinitelyRule));
        }

        [TestMethod]
        [CombinatorialData]
        public async Task DocSample1_CSharp_SolutionAsync(NewtonsoftJsonVersion version)
        {
            await VerifyCSharpWithJsonNetAsync(version, """
                using System;
                using Newtonsoft.Json;
                using Newtonsoft.Json.Serialization;

                public class BookRecordSerializationBinder : ISerializationBinder
                {
                    // To maintain backwards compatibility with serialized data before using an ISerializationBinder.
                    private static readonly DefaultSerializationBinder Binder = new DefaultSerializationBinder();

                    public void BindToName(Type serializedType, out string assemblyName, out string typeName)
                    {
                        Binder.BindToName(serializedType, out assemblyName, out typeName);
                    }

                    public Type BindToType(string assemblyName, string typeName)
                    {
                        // If the type isn't expected, then stop deserialization.
                        if (typeName != "BookRecord" && typeName != "AisleLocation" && typeName != "WarehouseLocation")
                        {
                            return null;
                        }

                        return Binder.BindToType(assemblyName, typeName);
                    }
                }

                public class BookRecord
                {
                    public string Title { get; set; }
                    public object Location { get; set; }
                }

                public abstract class Location
                {
                    public string StoreId { get; set; }
                }

                public class AisleLocation : Location
                {
                    public char Aisle { get; set; }
                    public byte Shelf { get; set; }
                }

                public class WarehouseLocation : Location
                {
                    public string Bay { get; set; }
                    public byte Shelf { get; set; }
                }

                public class ExampleClass
                {
                    public BookRecord DeserializeBookRecord(JsonReader reader)
                    {
                        JsonSerializer jsonSerializer = new JsonSerializer();
                        jsonSerializer.TypeNameHandling = TypeNameHandling.Auto;
                        jsonSerializer.SerializationBinder = new BookRecordSerializationBinder();
                        return jsonSerializer.Deserialize<BookRecord>(reader);
                    }
                }
                """);
        }

        [TestMethod]
        [CombinatorialData]
        public async Task DocSample1_VB_SolutionAsync(NewtonsoftJsonVersion version)
        {
            await VerifyBasicWithJsonNetAsync(version, """
                Imports System
                Imports Newtonsoft.Json
                Imports Newtonsoft.Json.Serialization

                Public Class BookRecordSerializationBinder
                    Implements ISerializationBinder

                    ' To maintain backwards compatibility with serialized data before using an ISerializationBinder.
                    Private Shared ReadOnly Property Binder As New DefaultSerializationBinder()

                    Public Sub BindToName(serializedType As Type, ByRef assemblyName As String, ByRef typeName As String) Implements ISerializationBinder.BindToName
                        Binder.BindToName(serializedType, assemblyName, typeName)
                    End Sub

                    Public Function BindToType(assemblyName As String, typeName As String) As Type Implements ISerializationBinder.BindToType
                        ' If the type isn't expected, then stop deserialization.
                        If typeName <> "BookRecord" AndAlso typeName <> "AisleLocation" AndAlso typeName <> "WarehouseLocation" Then
                            Return Nothing
                        End If

                        Return Binder.BindToType(assemblyName, typeName)
                    End Function
                End Class

                Public Class BookRecord
                    Public Property Title As String
                    Public Property Location As Location
                End Class

                Public MustInherit Class Location
                    Public Property StoreId As String
                End Class

                Public Class AisleLocation
                    Inherits Location

                    Public Property Aisle As Char
                    Public Property Shelf As Byte
                End Class

                Public Class WarehouseLocation
                    Inherits Location

                    Public Property Bay As String
                    Public Property Shelf As Byte
                End Class

                Public Class ExampleClass
                    Public Function DeserializeBookRecord(reader As JsonReader) As BookRecord
                        Dim jsonSerializer As JsonSerializer = New JsonSerializer()
                        jsonSerializer.TypeNameHandling = TypeNameHandling.Auto
                        jsonSerializer.SerializationBinder = New BookRecordSerializationBinder()
                        Return jsonSerializer.Deserialize(Of BookRecord)(reader)
                    End Function
                End Class
                """);
        }

        [TestMethod]
        [CombinatorialData]
        public async Task DocSample2_CSharp_ViolationAsync(NewtonsoftJsonVersion version)
        {
            await VerifyCSharpWithJsonNetAsync(version, """

                using System;
                using Newtonsoft.Json;
                using Newtonsoft.Json.Serialization;

                public class BookRecordSerializationBinder : ISerializationBinder
                {
                    // To maintain backwards compatibility with serialized data before using an ISerializationBinder.
                    private static readonly DefaultSerializationBinder Binder = new DefaultSerializationBinder();

                    public void BindToName(Type serializedType, out string assemblyName, out string typeName)
                    {
                        Binder.BindToName(serializedType, out assemblyName, out typeName);
                    }

                    public Type BindToType(string assemblyName, string typeName)
                    {
                        // If the type isn't expected, then stop deserialization.
                        if (typeName != "BookRecord" && typeName != "AisleLocation" && typeName != "WarehouseLocation")
                        {
                            return null;
                        }

                        return Binder.BindToType(assemblyName, typeName);
                    }
                }

                public class BookRecord
                {
                    public string Title { get; set; }
                    public object Location { get; set; }
                }

                public abstract class Location
                {
                    public string StoreId { get; set; }
                }

                public class AisleLocation : Location
                {
                    public char Aisle { get; set; }
                    public byte Shelf { get; set; }
                }

                public class WarehouseLocation : Location
                {
                    public string Bay { get; set; }
                    public byte Shelf { get; set; }
                }

                public static class Binders
                {
                    public static ISerializationBinder BookRecord = new BookRecordSerializationBinder();
                }

                public class ExampleClass
                {
                    public BookRecord DeserializeBookRecord(JsonReader reader)
                    {
                        JsonSerializer jsonSerializer = new JsonSerializer();
                        jsonSerializer.TypeNameHandling = TypeNameHandling.Auto;
                        jsonSerializer.SerializationBinder = Binders.BookRecord;
                        return jsonSerializer.Deserialize<BookRecord>(reader);    // CA2330 -- SerializationBinder might be null
                    }
                }

                """,
                GetCSharpResultAt(63, 16, MaybeRule));
        }

        [TestMethod]
        [CombinatorialData]
        public async Task DocSample2_VB_ViolationAsync(NewtonsoftJsonVersion version)
        {
            await VerifyBasicWithJsonNetAsync(version, """

                Imports System
                Imports Newtonsoft.Json
                Imports Newtonsoft.Json.Serialization

                Public Class BookRecordSerializationBinder
                    Implements ISerializationBinder

                    ' To maintain backwards compatibility with serialized data before using an ISerializationBinder.
                    Private Shared ReadOnly Property Binder As New DefaultSerializationBinder()

                    Public Sub BindToName(serializedType As Type, ByRef assemblyName As String, ByRef typeName As String) Implements ISerializationBinder.BindToName
                        Binder.BindToName(serializedType, assemblyName, typeName)
                    End Sub

                    Public Function BindToType(assemblyName As String, typeName As String) As Type Implements ISerializationBinder.BindToType
                        ' If the type isn't expected, then stop deserialization.
                        If typeName <> "BookRecord" AndAlso typeName <> "AisleLocation" AndAlso typeName <> "WarehouseLocation" Then
                            Return Nothing
                        End If

                        Return Binder.BindToType(assemblyName, typeName)
                    End Function
                End Class

                Public Class BookRecord
                    Public Property Title As String
                    Public Property Location As Location
                End Class

                Public MustInherit Class Location
                    Public Property StoreId As String
                End Class

                Public Class AisleLocation
                    Inherits Location

                    Public Property Aisle As Char
                    Public Property Shelf As Byte
                End Class

                Public Class WarehouseLocation
                    Inherits Location

                    Public Property Bay As String
                    Public Property Shelf As Byte
                End Class

                Public Class Binders
                    Public Shared Property BookRecord As ISerializationBinder = New BookRecordSerializationBinder()
                End Class

                Public Class ExampleClass
                    Public Function DeserializeBookRecord(reader As JsonReader) As BookRecord
                        Dim jsonSerializer As JsonSerializer = New JsonSerializer()
                        jsonSerializer.TypeNameHandling = TypeNameHandling.Auto
                        jsonSerializer.SerializationBinder = Binders.BookRecord
                        Return jsonSerializer.Deserialize(Of BookRecord)(reader)    ' CA2330 -- SerializationBinder might be null
                    End Function
                End Class

                """,
                GetBasicResultAt(58, 16, MaybeRule));
        }

        [TestMethod]
        [CombinatorialData]
        public async Task DocSample2_CSharp_SolutionAsync(NewtonsoftJsonVersion version)
        {
            await VerifyCSharpWithJsonNetAsync(version, """
                using System;
                using Newtonsoft.Json;
                using Newtonsoft.Json.Serialization;

                public class BookRecordSerializationBinder : ISerializationBinder
                {
                    // To maintain backwards compatibility with serialized data before using an ISerializationBinder.
                    private static readonly DefaultSerializationBinder Binder = new DefaultSerializationBinder();

                    public void BindToName(Type serializedType, out string assemblyName, out string typeName)
                    {
                        Binder.BindToName(serializedType, out assemblyName, out typeName);
                    }

                    public Type BindToType(string assemblyName, string typeName)
                    {
                        // If the type isn't expected, then stop deserialization.
                        if (typeName != "BookRecord" && typeName != "AisleLocation" && typeName != "WarehouseLocation")
                        {
                            return null;
                        }

                        return Binder.BindToType(assemblyName, typeName);
                    }
                }

                public class BookRecord
                {
                    public string Title { get; set; }
                    public object Location { get; set; }
                }

                public abstract class Location
                {
                    public string StoreId { get; set; }
                }

                public class AisleLocation : Location
                {
                    public char Aisle { get; set; }
                    public byte Shelf { get; set; }
                }

                public class WarehouseLocation : Location
                {
                    public string Bay { get; set; }
                    public byte Shelf { get; set; }
                }

                public static class Binders
                {
                    public static ISerializationBinder BookRecord = new BookRecordSerializationBinder();
                }

                public class ExampleClass
                {
                    public BookRecord DeserializeBookRecord(JsonReader reader)
                    {
                        JsonSerializer jsonSerializer = new JsonSerializer();
                        jsonSerializer.TypeNameHandling = TypeNameHandling.Auto;

                        // Ensure that SerializationBinder is assigned non-null before deserializing
                        jsonSerializer.SerializationBinder = Binders.BookRecord ?? throw new Exception("Expected non-null");

                        return jsonSerializer.Deserialize<BookRecord>(reader);
                    }
                }
                """);
        }

        [TestMethod]
        [CombinatorialData]
        public async Task DocSample2_VB_SolutionAsync(NewtonsoftJsonVersion version)
        {
            await VerifyBasicWithJsonNetAsync(version, """
                Imports System
                Imports Newtonsoft.Json
                Imports Newtonsoft.Json.Serialization

                Public Class BookRecordSerializationBinder
                    Implements ISerializationBinder

                    ' To maintain backwards compatibility with serialized data before using an ISerializationBinder.
                    Private Shared ReadOnly Property Binder As New DefaultSerializationBinder()

                    Public Sub BindToName(serializedType As Type, ByRef assemblyName As String, ByRef typeName As String) Implements ISerializationBinder.BindToName
                        Binder.BindToName(serializedType, assemblyName, typeName)
                    End Sub

                    Public Function BindToType(assemblyName As String, typeName As String) As Type Implements ISerializationBinder.BindToType
                        ' If the type isn't expected, then stop deserialization.
                        If typeName <> "BookRecord" AndAlso typeName <> "AisleLocation" AndAlso typeName <> "WarehouseLocation" Then
                            Return Nothing
                        End If

                        Return Binder.BindToType(assemblyName, typeName)
                    End Function
                End Class

                Public Class BookRecord
                    Public Property Title As String
                    Public Property Location As Location
                End Class

                Public MustInherit Class Location
                    Public Property StoreId As String
                End Class

                Public Class AisleLocation
                    Inherits Location

                    Public Property Aisle As Char
                    Public Property Shelf As Byte
                End Class

                Public Class WarehouseLocation
                    Inherits Location

                    Public Property Bay As String
                    Public Property Shelf As Byte
                End Class

                Public Class Binders
                    Public Shared Property BookRecord As ISerializationBinder = New BookRecordSerializationBinder()
                End Class

                Public Class ExampleClass
                    Public Function DeserializeBookRecord(reader As JsonReader) As BookRecord
                        Dim jsonSerializer As JsonSerializer = New JsonSerializer()
                        jsonSerializer.TypeNameHandling = TypeNameHandling.Auto

                        ' Ensure SerializationBinder is non-null before deserializing
                        jsonSerializer.SerializationBinder = If(Binders.BookRecord, New Exception("Expected non-null"))

                        Return jsonSerializer.Deserialize(Of BookRecord)(reader)
                    End Function
                End Class
                """);
        }

        [TestMethod]
        [CombinatorialData]
        public async Task Insecure_JsonSerializer_Deserialize_DefinitelyDiagnosticAsync(NewtonsoftJsonVersion version)
        {
            await VerifyCSharpWithJsonNetAsync(version, """

                using Newtonsoft.Json;

                class Blah
                {
                    object Method(JsonReader jr)
                    {
                        JsonSerializer serializer = new JsonSerializer();
                        serializer.TypeNameHandling = TypeNameHandling.All;
                        return serializer.Deserialize(jr);
                    }
                }
                """,
                GetCSharpResultAt(10, 16, DefinitelyRule));
        }

        [TestMethod]
        [CombinatorialData]
        public async Task ExplicitlyNone_JsonSerializer_Deserialize_NoDiagnosticAsync(NewtonsoftJsonVersion version)
        {
            await VerifyCSharpWithJsonNetAsync(version, """
                using Newtonsoft.Json;

                class Blah
                {
                    object Method(JsonReader jr)
                    {
                        JsonSerializer serializer = new JsonSerializer();
                        serializer.TypeNameHandling = TypeNameHandling.None;
                        return serializer.Deserialize(jr);
                    }
                }
                """);
        }

        [TestMethod]
        [CombinatorialData]
        public async Task AllAndBinder_JsonSerializer_Deserialize_NoDiagnosticAsync(NewtonsoftJsonVersion version)
        {
            await VerifyCSharpWithJsonNetAsync(version, """
                using System;
                using Newtonsoft.Json;
                using Newtonsoft.Json.Serialization;

                class Blah
                {
                    private Func<ISerializationBinder> SbGetter;

                    object Method(JsonReader jr)
                    {
                        ISerializationBinder sb = SbGetter();
                        if (sb != null)
                        {
                            JsonSerializer serializer = new JsonSerializer();
                            serializer.TypeNameHandling = TypeNameHandling.All;
                            serializer.SerializationBinder = sb;
                            return serializer.Deserialize(jr);
                        }
                        else
                        {
                            return null;
                        }
                    }
                }
                """);
        }

        [TestMethod]
        [CombinatorialData]
        public async Task InitializeField_JsonSerializer_DiagnosticAsync(NewtonsoftJsonVersion version)
        {
            await VerifyCSharpWithJsonNetAsync(version, """

                using Newtonsoft.Json;

                class Blah
                {
                    JsonSerializer MyJsonSerializer;

                    void Init()
                    {
                        this.MyJsonSerializer = new JsonSerializer();
                        this.MyJsonSerializer.TypeNameHandling = TypeNameHandling.All;
                    }
                }
                """,
                GetCSharpResultAt(10, 9, DefinitelyRule));
        }

        [TestMethod]
        [CombinatorialData]
        public async Task Insecure_JsonSerializer_Populate_MaybeDiagnosticAsync(NewtonsoftJsonVersion version)
        {
            await VerifyCSharpWithJsonNetAsync(version, """

                using System;
                using Newtonsoft.Json;
                using Newtonsoft.Json.Serialization;

                class Blah
                {
                    private Func<ISerializationBinder> SbGetter;

                    object Method(JsonReader jr)
                    {
                        JsonSerializer serializer = new JsonSerializer();
                        serializer.TypeNameHandling = TypeNameHandling.All;
                        serializer.SerializationBinder = SbGetter();
                        object o = new object();
                        serializer.Populate(jr, o);
                        return o;
                    }
                }
                """,
                GetCSharpResultAt(16, 9, MaybeRule));
        }

        [TestMethod]
        [CombinatorialData]
        public async Task Insecure_JsonSerializer_DeserializeGeneric_MaybeDiagnosticAsync(NewtonsoftJsonVersion version)
        {
            await VerifyCSharpWithJsonNetAsync(version, """

                using System;
                using Newtonsoft.Json;
                using Newtonsoft.Json.Serialization;

                class Blah
                {
                    private Func<ISerializationBinder> SbGetter;

                    T Method<T>(JsonReader jr)
                    {
                        JsonSerializer serializer = new JsonSerializer();
                        serializer.TypeNameHandling = TypeNameHandling.All;
                        serializer.SerializationBinder = SbGetter();
                        return serializer.Deserialize<T>(jr);
                    }
                }
                """,
                GetCSharpResultAt(15, 16, MaybeRule));
        }

        // Ideally, we'd transfer the JsonSerializerSettings' TypeNameHandling's state to the JsonSerializer's TypeNameHandling's state.
        [TestMethod]
        [CombinatorialData]
        public async Task Insecure_JsonSerializer_FromInsecureSettings_DeserializeGeneric_NoDiagnosticAsync(NewtonsoftJsonVersion version)
        {
            await VerifyCSharpWithJsonNetAsync(version, """
                using System;
                using Newtonsoft.Json;
                using Newtonsoft.Json.Serialization;

                class Blah
                {
                    private Func<ISerializationBinder> SbGetter;

                    T Method<T>(JsonReader jr)
                    {
                        JsonSerializerSettings settings = new JsonSerializerSettings()
                        {
                            TypeNameHandling = TypeNameHandling.Arrays,
                        };
                        JsonSerializer serializer = JsonSerializer.Create(settings);
                        return serializer.Deserialize<T>(jr);
                    }
                }
                """);
        }

        [TestMethod]
        [CombinatorialData]
        public async Task TypeNameHandlingNoneBinderNonNull_JsonSerializer_Populate_NoDiagnosticAsync(NewtonsoftJsonVersion version)
        {
            string serializationNamespace = "using System.Runtime.Serialization;";
#if NETCOREAPP
            if (version < NewtonsoftJsonVersion.Version12)
            {
                serializationNamespace = "";
            }
#endif

            await VerifyCSharpWithJsonNetAsync(version, $$"""
                using System;
                {{serializationNamespace}}
                using Newtonsoft.Json;

                class Blah
                {
                    private Func<SerializationBinder> SbGetter;

                    object Method(JsonReader jr)
                    {
                        SerializationBinder sb = SbGetter();
                        if (sb != null)
                        {
                            JsonSerializer serializer = new JsonSerializer();
                            serializer.Binder = sb;
                            object o = new object();
                            serializer.Populate(jr, o);
                            return o;
                        }
                        else
                        {
                            return null;
                        }
                    }
                }
                """);
        }

        [TestMethod]
        [DataRow("")]
        [DataRow("dotnet_code_quality.excluded_symbol_names = Method")]
        [DataRow("""
            dotnet_code_quality.CA2329.excluded_symbol_names = Method
                                  dotnet_code_quality.CA2330.excluded_symbol_names = Method
            """)]
        [DataRow("""
            dotnet_code_quality.CA2329.excluded_symbol_names = Met*
                                  dotnet_code_quality.CA2330.excluded_symbol_names = Met*
            """)]
        [DataRow("dotnet_code_quality.dataflow.excluded_symbol_names = Method")]
        public async Task EditorConfigConfiguration_ExcludedSymbolNamesWithValueOptionAsync(string editorConfigText)
        {
            var csharpTest = new VerifyCS.Test
            {
                ReferenceAssemblies = AdditionalMetadataReferences.DefaultWithNewtonsoftJson12,
                TestState =
                {
                    Sources =
                    {
                        """

                            using Newtonsoft.Json;

                            class Blah
                            {
                                object Method(JsonReader jr)
                                {
                                    JsonSerializer serializer = new JsonSerializer();
                                    serializer.TypeNameHandling = TypeNameHandling.All;
                                    return serializer.Deserialize(jr);
                                }
                            }
                            """
                    },
                    AnalyzerConfigFiles = { ("/.editorconfig", $"""
                        root = true

                        [*]
                        {editorConfigText}

                        """) }
                },
            };

            if (editorConfigText.Length == 0)
            {
                csharpTest.ExpectedDiagnostics.Add(
                    GetCSharpResultAt(10, 16, DefinitelyRule)
                );
            }

            await csharpTest.RunAsync(TestContext.CancellationToken);
        }

        private async Task<int> GetValueContentAnalysisCountAsync(
            NewtonsoftJsonVersion version, string source, params DiagnosticResult[] expected)
        {
            int count = 0;
            var test = new CountingCSharpSecurityAnalyzerTest<DoNotUseInsecureDeserializerJsonNetWithoutBinder>(() =>
                new DoNotUseInsecureDeserializerJsonNetWithoutBinder
                {
                    ValueContentAnalysisStarted = () => Interlocked.Increment(ref count),
                })
            {
                ReferenceAssemblies = version switch
                {
                    NewtonsoftJsonVersion.Version10 => AdditionalMetadataReferences.DefaultWithNewtonsoftJson10,
                    NewtonsoftJsonVersion.Version12 => AdditionalMetadataReferences.DefaultWithNewtonsoftJson12,
                    _ => throw new NotSupportedException(),
                },
                TestCode = source,
            };
            test.ExpectedDiagnostics.AddRange(expected);
            await test.RunAsync(TestContext.CancellationToken);
            return Volatile.Read(ref count);
        }

        private async Task VerifyCSharpWithJsonNetAsync(NewtonsoftJsonVersion version, string source, params DiagnosticResult[] expected)
        {
            var csharpTest = new VerifyCS.Test
            {
                ReferenceAssemblies = version switch
                {
                    NewtonsoftJsonVersion.Version10 => AdditionalMetadataReferences.DefaultWithNewtonsoftJson10,
                    NewtonsoftJsonVersion.Version12 => AdditionalMetadataReferences.DefaultWithNewtonsoftJson12,
                    _ => throw new NotSupportedException(),
                },
                TestState =
                {
                    Sources = { source },
                },
            };

            csharpTest.ExpectedDiagnostics.AddRange(expected);

            await csharpTest.RunAsync(TestContext.CancellationToken);
        }

        private async Task VerifyBasicWithJsonNetAsync(NewtonsoftJsonVersion version, string source, params DiagnosticResult[] expected)
        {
            var vbTest = new VerifyVB.Test
            {
                ReferenceAssemblies = version switch
                {
                    NewtonsoftJsonVersion.Version10 => AdditionalMetadataReferences.DefaultWithNewtonsoftJson10,
                    NewtonsoftJsonVersion.Version12 => AdditionalMetadataReferences.DefaultWithNewtonsoftJson12,
                    _ => throw new NotSupportedException(),
                },
                TestState =
                {
                    Sources = { source },
                },
            };

            vbTest.ExpectedDiagnostics.AddRange(expected);

            await vbTest.RunAsync(TestContext.CancellationToken);
        }

        private static DiagnosticResult GetCSharpResultAt(int line, int column, DiagnosticDescriptor rule)
#pragma warning disable RS0030 // Do not use banned APIs
           => VerifyCS.Diagnostic(rule)
               .WithLocation(line, column);
#pragma warning restore RS0030 // Do not use banned APIs

        private static DiagnosticResult GetBasicResultAt(int line, int column, DiagnosticDescriptor rule)
#pragma warning disable RS0030 // Do not use banned APIs
           => VerifyVB.Diagnostic(rule)
               .WithLocation(line, column);
#pragma warning restore RS0030 // Do not use banned APIs
    }
}
