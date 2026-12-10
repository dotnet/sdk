// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using Microsoft.CodeAnalysis.Testing;
using VerifyCS = Test.Utilities.CSharpSecurityCodeFixVerifier<
    Microsoft.NetCore.Analyzers.Security.DoNotAddSchemaByURL,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;
using VerifyVB = Test.Utilities.VisualBasicSecurityCodeFixVerifier<
    Microsoft.NetCore.Analyzers.Security.DoNotAddSchemaByURL,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;

namespace Microsoft.NetCore.Analyzers.Security.UnitTests
{
    [TestClass]
    public class DoNotAddSchemaByURLTests
    {
        public TestContext TestContext { get; set; }

        [TestMethod]
        public async Task TestAddWithStringStringParametersDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.Xml.Schema;

                class TestClass
                {
                    public void TestMethod()
                    {
                        XmlSchemaCollection xsc = new XmlSchemaCollection();
                        xsc.Add("urn: bookstore - schema", "books.xsd");
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(10, 9));

            await VerifyVB.VerifyAnalyzerAsync("""

                Imports System
                Imports System.Xml.Schema

                class TestClass
                    public Sub TestMethod
                        Dim xsc As New XmlSchemaCollection
                        xsc.Add("urn: bookstore - schema", "books.xsd")
                    End Sub
                End Class
                """, TestContext.CancellationToken,
            GetBasicResultAt(8, 9));
        }

        [TestMethod]
        public async Task TestAddWithNullStringParametersDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.Xml.Schema;

                class TestClass
                {
                    public void TestMethod()
                    {
                        XmlSchemaCollection xsc = new XmlSchemaCollection();
                        xsc.Add(null, "books.xsd");
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(10, 9));

            await VerifyVB.VerifyAnalyzerAsync("""

                Imports System
                Imports System.Xml.Schema

                class TestClass
                    public Sub TestMethod
                        Dim xsc As New XmlSchemaCollection
                        xsc.Add(Nothing, "books.xsd")
                    End Sub
                End Class
                """, TestContext.CancellationToken,
            GetBasicResultAt(8, 9));
        }

        [TestMethod]
        public async Task TestAddWithXmlSchemaCollectionParameterNoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                using System.Xml.Schema;

                class TestClass
                {
                    public void TestMethod()
                    {
                        XmlSchemaCollection xsc = new XmlSchemaCollection();
                        xsc.Add(xsc);
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task TestAddWithXmlSchemaParameterNoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                using System.Xml.Schema;

                class TestClass
                {
                    public void TestMethod()
                    {
                        XmlSchemaCollection xsc = new XmlSchemaCollection();
                        xsc.Add(new XmlSchema());
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task TestNormalAddMethodNoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                using System.Xml.Schema;

                class TestClass
                {
                    public static void Add (string ns, string uri)
                    {
                    }

                    public void TestMethod()
                    {
                        TestClass.Add("urn: bookstore - schema", "books.xsd");
                    }
                }
                """, TestContext.CancellationToken);
        }

        private static DiagnosticResult GetCSharpResultAt(int line, int column)
#pragma warning disable RS0030 // Do not use banned APIs
            => VerifyCS.Diagnostic()
                .WithLocation(line, column);
#pragma warning restore RS0030 // Do not use banned APIs

        private static DiagnosticResult GetBasicResultAt(int line, int column)
#pragma warning disable RS0030 // Do not use banned APIs
            => VerifyVB.Diagnostic()
                .WithLocation(line, column);
#pragma warning restore RS0030 // Do not use banned APIs
    }
}
