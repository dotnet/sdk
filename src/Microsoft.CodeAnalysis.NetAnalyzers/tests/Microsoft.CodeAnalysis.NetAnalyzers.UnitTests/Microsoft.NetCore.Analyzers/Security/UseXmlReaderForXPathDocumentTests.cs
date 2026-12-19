// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using Microsoft.CodeAnalysis.Testing;
using VerifyCS = Test.Utilities.CSharpSecurityCodeFixVerifier<
    Microsoft.NetCore.Analyzers.Security.UseXmlReaderForXPathDocument,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;

namespace Microsoft.NetCore.Analyzers.Security.UnitTests
{
    [TestClass]
    public class UseXmlReaderForXPathDocumentTests
    {
        public TestContext TestContext { get; set; }

        [TestMethod]
        public async Task TestStreamParameterDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.IO;
                using System.Xml.XPath;

                class TestClass
                {
                    public void TestMethod(Stream stream)
                    {
                        var obj = new XPathDocument(stream);
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(10, 19, "XPathDocument", "XPathDocument"));
        }

        [TestMethod]
        public async Task TestStringParameterDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.Xml.XPath;

                class TestClass
                {
                    public void TestMethod(string uri)
                    {
                        var obj = new XPathDocument(uri);
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(9, 19, "XPathDocument", "XPathDocument"));
        }

        [TestMethod]
        public async Task TestStringAndXmlSpaceParametersDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.Xml;
                using System.Xml.XPath;

                class TestClass
                {
                    public void TestMethod(string uri, XmlSpace space)
                    {
                        var obj = new XPathDocument(uri, space);
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(10, 19, "XPathDocument", "XPathDocument"));
        }

        [TestMethod]
        public async Task TestTextReaderParameterDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.IO;
                using System.Xml.XPath;

                class TestClass
                {
                    public void TestMethod(TextReader reader)
                    {
                        var obj = new XPathDocument(reader);
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(10, 19, "XPathDocument", "XPathDocument"));
        }

        [TestMethod]
        public async Task TestXmlReaderParameterNoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                using System.Xml;
                using System.Xml.XPath;

                class TestClass
                {
                    public void TestMethod(XmlReader reader)
                    {
                        var obj = new XPathDocument(reader);
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task TestXmlReaderAndXmlSpaceParametersNoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                using System.Xml;
                using System.Xml.XPath;

                class TestClass
                {
                    public void TestMethod(XmlReader reader, XmlSpace space)
                    {
                        var obj = new XPathDocument(reader, space);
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
