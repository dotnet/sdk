// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using Microsoft.CodeAnalysis.Testing;
using VerifyCS = Test.Utilities.CSharpSecurityCodeFixVerifier<
    Microsoft.NetCore.Analyzers.Security.UseXmlReaderForDataSetReadXml,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;
using VerifyVB = Test.Utilities.VisualBasicSecurityCodeFixVerifier<
    Microsoft.NetCore.Analyzers.Security.UseXmlReaderForDataSetReadXml,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;

namespace Microsoft.NetCore.Analyzers.Security.UnitTests
{
    [TestClass]
    public class UseXmlReaderForDataSetReadXmlTests
    {
        public TestContext TestContext { get; set; }

        [TestMethod]
        public async Task TestReadXmlWithStreamParameterDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.Data;
                using System.IO;

                class TestClass
                {
                    public void TestMethod()
                    {
                        new DataSet().ReadXml(new FileStream("xmlFilename", FileMode.Open));
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(10, 9, "DataSet", "ReadXml"));

            await VerifyVB.VerifyAnalyzerAsync("""

                Imports System
                Imports System.Data
                Imports System.IO

                Class TestClass
                    Public Sub TestMethod()
                        Dim dataSet As new DataSet
                        dataSet.ReadXml(new FileStream("xmlFilename", FileMode.Open))
                    End Sub
                End Class
                """, TestContext.CancellationToken,
            GetBasicResultAt(9, 9, "DataSet", "ReadXml"));
        }

        [TestMethod]
        public async Task TestReadXmlWithStreamAndXmlReadModeParametersDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.IO;
                using System.Data;

                class TestClass
                {
                    public void TestMethod()
                    {
                        new DataSet().ReadXml(new FileStream("xmlFilename", FileMode.Open), XmlReadMode.Auto);
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(10, 9, "DataSet", "ReadXml"));
        }

        [TestMethod]
        public async Task TestReadXmlWithStringParameterDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.Data;

                class TestClass
                {
                    public void TestMethod()
                    {
                        new DataSet().ReadXml("Filename");
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(9, 9, "DataSet", "ReadXml"));
        }

        [TestMethod]
        public async Task TestReadXmlWithStringXmlReadModeParametersDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.Data;

                class TestClass
                {
                    public void TestMethod()
                    {
                        new DataSet().ReadXml("Filename", XmlReadMode.Auto);
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(9, 9, "DataSet", "ReadXml"));
        }

        [TestMethod]
        public async Task TestReadXmlWithTextReaderParameterDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.Data;
                using System.IO;

                class TestClass
                {
                    public void TestMethod()
                    {
                        new DataSet().ReadXml(new StreamReader("TestFile.txt"));
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(10, 9, "DataSet", "ReadXml"));
        }

        [TestMethod]
        public async Task TestReadXmlWithTextReaderAndXmlReadModeParametersDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.Data;
                using System.IO;

                class TestClass
                {
                    public void TestMethod()
                    {
                        new DataSet().ReadXml(new StreamReader("TestFile.txt"), XmlReadMode.Auto);
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(10, 9, "DataSet", "ReadXml"));
        }

        [TestMethod]
        public async Task TestReadXmlSchemaWithStreamParameterDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.Data;
                using System.IO;

                class TestClass
                {
                    public void TestMethod()
                    {
                        new DataSet().ReadXmlSchema(new FileStream("xmlFilename", FileMode.Open));
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(10, 9, "DataSet", "ReadXmlSchema"));
        }

        [TestMethod]
        public async Task TestReadXmlSchemaWithStringParameterDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.Data;

                class TestClass
                {
                    public void TestMethod()
                    {
                        new DataSet().ReadXmlSchema("Filename");
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(9, 9, "DataSet", "ReadXmlSchema"));
        }

        [TestMethod]
        public async Task TestReadXmlSchemaWithTextReaderParameterDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.Data;
                using System.IO;

                class TestClass
                {
                    public void TestMethod()
                    {
                        new DataSet().ReadXmlSchema(new StreamReader("TestFile.txt"));
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(10, 9, "DataSet", "ReadXmlSchema"));
        }

        [TestMethod]
        public async Task TestReadXmlWithXmlReaderParameterNoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                using System.Data;
                using System.IO;
                using System.Xml;

                class TestClass
                {
                    public void TestMethod()
                    {
                        new DataSet().ReadXml(new XmlTextReader(new FileStream("xmlFilename", FileMode.Open)));
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task TestReadXmlWithXmlReaderAndXmlReadModeParametersNoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                using System.Data;
                using System.IO;
                using System.Xml;

                class TestClass
                {
                    public void TestMethod()
                    {
                        new DataSet().ReadXml(new XmlTextReader(new FileStream("xmlFilename", FileMode.Open)), XmlReadMode.Auto);
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task TestReadXmlSchemaWithXmlReaderParameterNoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                using System.Data;
                using System.IO;
                using System.Xml;

                class TestClass
                {
                    public void TestMethod()
                    {
                        new DataSet().ReadXmlSchema(new XmlTextReader(new FileStream("xmlFilename", FileMode.Open)));
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task TestReadXmlSerializableWithXmlReaderParameterNoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                using System.Data;
                using System.IO;
                using System.Xml;

                class TestClass : DataSet
                {
                    protected override void ReadXmlSerializable(XmlReader xmlReader)
                    {
                    }

                    public void TestMethod()
                    {
                        ReadXmlSerializable(new XmlTextReader(new FileStream("xmlFilename", FileMode.Open)));
                    }
                }
                """, TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System
                Imports System.Data
                Imports System.IO
                Imports System.Xml

                Class TestClass
                    Inherits DataSet
                    Protected Overrides Sub ReadXmlSerializable(xmlReader As XmlReader)
                    End Sub

                    Public Sub TestMethod()
                        ReadXmlSerializable(new XmlTextReader(new FileStream("xmlFilename", FileMode.Open)))
                    End Sub
                End Class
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

                class TestClass
                {
                    protected virtual void ReadXmlSerializable(XmlReader xmlReader)
                    {
                    }
                }

                class SubTestClass : TestClass
                {
                    protected override void ReadXmlSerializable(XmlReader xmlReader)
                    {
                    }

                    public void TestMethod()
                    {
                        ReadXmlSerializable(new XmlTextReader(new FileStream("xmlFilename", FileMode.Open)));
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task TestTwoLevelsOfInheritanceAndOverridesNoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                using System.Data;
                using System.IO;
                using System.Xml;

                class TestClass : DataSet
                {
                    protected override void ReadXmlSerializable(XmlReader xmlReader)
                    {
                    }
                }

                class SubTestClass : TestClass
                {
                    protected override void ReadXmlSerializable(XmlReader xmlReader)
                    {
                    }

                    public void TestMethod()
                    {
                        ReadXmlSerializable(new XmlTextReader(new FileStream("xmlFilename", FileMode.Open)));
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

                class TestClass
                {
                    public void ReadXml (XmlReader reader)
                    {
                    }

                    public void TestMethod()
                    {
                        var testClass = new TestClass();
                        testClass.ReadXml(new XmlTextReader(new FileStream("xmlFilename", FileMode.Open)));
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
