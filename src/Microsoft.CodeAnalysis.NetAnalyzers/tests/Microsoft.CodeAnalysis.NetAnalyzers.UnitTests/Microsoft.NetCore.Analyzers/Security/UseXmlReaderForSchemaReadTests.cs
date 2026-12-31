// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using Microsoft.CodeAnalysis.Testing;
using VerifyCS = Test.Utilities.CSharpSecurityCodeFixVerifier<
    Microsoft.NetCore.Analyzers.Security.UseXmlReaderForSchemaRead,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;

namespace Microsoft.NetCore.Analyzers.Security.UnitTests
{
    [TestClass]
    public class UseXmlReaderForSchemaReadTests
    {
        public TestContext TestContext { get; set; }

        [TestMethod]
        public async Task TestReadWithStreamAndValidationEventHandlerParametersDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.IO;
                using System.Xml.Schema;

                class TestClass
                {
                    public void TestMethod(Stream stream, ValidationEventHandler validationEventHandler)
                    {
                        XmlSchema.Read(stream, validationEventHandler);
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(10, 9, "XmlSchema", "Read"));
        }

        [TestMethod]
        public async Task TestTextReaderAndValidationEventHandlerParametersDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.IO;
                using System.Xml.Schema;

                class TestClass
                {
                    public void TestMethod(TextReader reader, ValidationEventHandler validationEventHandler)
                    {
                        XmlSchema.Read(reader, validationEventHandler);
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(10, 9, "XmlSchema", "Read"));
        }

        [TestMethod]
        public async Task TestXmlReaderAndValidationEventHandlerParametersNoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                using System.Xml;
                using System.Xml.Schema;

                class TestClass
                {
                    public void TestMethod(XmlReader reader, ValidationEventHandler validationEventHandler)
                    {
                        XmlSchema.Read(reader, validationEventHandler);
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task XmlSchemaReadDocSample1_SolutionAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System.IO;
                using System.Xml;
                using System.Xml.Schema;

                class TestClass
                {
                    public XmlSchema Test
                    {
                        get
                        {
                            var src = "";
                            TextReader tr = new StreamReader(src);
                            XmlReader reader = XmlReader.Create(tr, new XmlReaderSettings() { XmlResolver = null });
                            XmlSchema schema = XmlSchema.Read(reader , null);
                            return schema;
                        }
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
    }
}
