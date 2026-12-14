// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using Microsoft.CodeAnalysis.Testing;
using VerifyCS = Test.Utilities.CSharpSecurityCodeFixVerifier<
    Microsoft.NetCore.Analyzers.Security.UseXmlReaderForDeserialize,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;
using VerifyVB = Test.Utilities.VisualBasicSecurityCodeFixVerifier<
    Microsoft.NetCore.Analyzers.Security.UseXmlReaderForDeserialize,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;

namespace Microsoft.NetCore.Analyzers.Security.UnitTests
{
    [TestClass]
    public class UseXmlReaderForDeserializeTests
    {
        public TestContext TestContext { get; set; }

        [TestMethod]
        public async Task TestDeserializeWithStreamParameterDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.IO;
                using System.Xml.Serialization;

                class TestClass
                {
                    public void TestMethod(Stream stream)
                    {
                        new XmlSerializer(typeof(TestClass)).Deserialize(stream);
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(10, 9, "XmlSerializer", "Deserialize"));
        }

        [TestMethod]
        public async Task TestDeserializeWithTextReaderParameterDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.IO;
                using System.Xml.Serialization;

                class TestClass
                {
                    public void TestMethod(TextReader textReader)
                    {
                        new XmlSerializer(typeof(TestClass)).Deserialize(textReader);
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(10, 9, "XmlSerializer", "Deserialize"));
        }

        [TestMethod]
        public async Task TestBaseClassInvokesDeserializeWithXmlSerializationReaderParameterDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.IO;
                using System.Xml.Serialization;

                class TestClass : XmlSerializer
                {
                    protected override object Deserialize(XmlSerializationReader xmlSerializationReader)
                    {
                        return base.Deserialize(xmlSerializationReader);
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(10, 16, "XmlSerializer", "Deserialize"));

            await VerifyVB.VerifyAnalyzerAsync("""

                Imports System
                Imports System.IO
                Imports System.Xml.Serialization

                Class TestClass
                    Inherits XmlSerializer
                    Protected Overrides Function Deserialize(xmlSerializationReader As XmlSerializationReader) As Object
                        Deserialize = MyBase.Deserialize(xmlSerializationReader)
                    End Function
                End Class
                """, TestContext.CancellationToken,
            GetBasicResultAt(9, 23, "XmlSerializer", "Deserialize"));
        }

        [TestMethod]
        public async Task TesDerivedClassInvokesDeserializeWithXmlSerializationReaderParameterDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.IO;
                using System.Xml.Serialization;

                class TestClass : XmlSerializer
                {
                    protected override object Deserialize(XmlSerializationReader xmlSerializationReader)
                    {
                        return new TestClass();
                    }

                    public void TestMethod(XmlSerializationReader xmlSerializationReader)
                    {
                        Deserialize(xmlSerializationReader);
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(15, 9, "TestClass", "Deserialize"));

            await VerifyVB.VerifyAnalyzerAsync("""

                Imports System
                Imports System.IO
                Imports System.Xml.Serialization

                Class TestClass
                    Inherits XmlSerializer
                    Protected Overrides Function Deserialize(xmlSerializationReader As XmlSerializationReader) As Object
                        Deserialize = new TestClass()
                    End Function

                    Public Sub TestMethod(xmlSerializationReader As XmlSerializationReader)
                        Deserialize(xmlSerializationReader)
                    End Sub
                End Class
                """, TestContext.CancellationToken,
            GetBasicResultAt(13, 9, "TestClass", "Deserialize"));
        }

        [TestMethod]
        public async Task TestWithTwoLevelsOfInheritanceAndOverridesDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.IO;
                using System.Xml.Serialization;

                class TestClass : XmlSerializer
                {
                    protected override object Deserialize(XmlSerializationReader xmlSerializationReader)
                    {
                        return new TestClass();
                    }
                }

                class SubTestClass : TestClass
                {
                    protected override object Deserialize(XmlSerializationReader xmlSerializationReader)
                    {
                        return new TestClass();
                    }

                    public void TestMethod(XmlSerializationReader xmlSerializationReader)
                    {
                        Deserialize(xmlSerializationReader);
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(23, 9, "SubTestClass", "Deserialize"));
        }

        [TestMethod]
        public async Task TestDeserializeWithXmlReaderParameterNoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                using System.IO;
                using System.Xml;
                using System.Xml.Serialization;

                class TestClass
                {
                    public void TestMethod(XmlReader xmlReader)
                    {
                        new XmlSerializer(typeof(TestClass)).Deserialize(xmlReader);
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task TestDeserializeWithXmlReaderAndStringParametersNoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                using System.IO;
                using System.Xml;
                using System.Xml.Serialization;

                class TestClass
                {
                    public void TestMethod(XmlReader xmlReader, string str)
                    {
                        var xmlSerializer = new XmlSerializer(typeof(TestClass));
                        new XmlSerializer(typeof(TestClass)).Deserialize(xmlReader, str);
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task TestDeserializeWithXmlReaderAndXmlDeserializationEventsParametersNoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                using System.IO;
                using System.Xml;
                using System.Xml.Serialization;

                class TestClass
                {
                    public void TestMethod(XmlReader xmlReader, XmlDeserializationEvents xmlDeserializationEvents)
                    {
                        new XmlSerializer(typeof(TestClass)).Deserialize(xmlReader, xmlDeserializationEvents);
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task TestDeserializeWithXmlReaderAndStringAndXmlDeserializationEventsParametersNoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                using System.IO;
                using System.Xml;
                using System.Xml.Serialization;

                class TestClass
                {
                    public void TestMethod(XmlReader xmlReader, string str, XmlDeserializationEvents xmlDeserializationEvents)
                    {
                        new XmlSerializer(typeof(TestClass)).Deserialize(xmlReader, str, xmlDeserializationEvents);
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task TestDerivedFromANormalClassNoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                using System.Data;
                using System.IO;
                using System.Xml;
                using System.Xml.Serialization;

                class TestClass
                {
                    protected virtual object Deserialize (XmlSerializationReader xmlSerializationReader)
                    {
                        return new TestClass();
                    }
                }

                class SubTestClass : TestClass
                {
                    protected override object Deserialize(XmlSerializationReader xmlSerializationReader)
                    {
                        return new SubTestClass();
                    }

                    public void TestMethod(XmlSerializationReader xmlSerializationReader)
                    {
                        Deserialize(xmlSerializationReader);
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task TestNormalClassReadXmlWithXmlReaderParameterNoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                using System.Data;
                using System.IO;
                using System.Xml;
                using System.Xml.Serialization;

                class TestClass
                {
                    public object Deserialize (XmlSerializationReader xmlSerializationReader)
                    {
                        return new TestClass();
                    }

                    public void TestMethod(XmlSerializationReader xmlSerializationReader)
                    {
                        new TestClass().Deserialize(xmlSerializationReader);
                    }
                }
                """, TestContext.CancellationToken);
        }

        private static DiagnosticResult GetCSharpResultAt(int line, int column, params string[] arguments)
#pragma warning disable RS0030 // Do not use banned APIs
            => VerifyCS.Diagnostic()
                .WithLocation(line, column)
#pragma warning restore RS0030 // Do not use banned APIs
                .WithArguments(arguments);

        private static DiagnosticResult GetBasicResultAt(int line, int column, params string[] arguments)
#pragma warning disable RS0030 // Do not use banned APIs
            => VerifyVB.Diagnostic()
                .WithLocation(line, column)
#pragma warning restore RS0030 // Do not use banned APIs
                .WithArguments(arguments);
    }
}
