// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using Microsoft.CodeAnalysis.Testing;
using VerifyCS = Test.Utilities.CSharpSecurityCodeFixVerifier<
    Microsoft.NetCore.Analyzers.Security.DoNotUseDataTableReadXml,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;

namespace Microsoft.NetCore.Analyzers.Security.UnitTests
{
    [TestClass]
    public class DoNotUseDataTableReadXmlTests
    {
        public TestContext TestContext { get; set; }

        [TestMethod]
        public async Task ReadXml_DiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System.IO;
                using System.Data;

                namespace Blah
                {
                    public class Program
                    {
                        public void Unsafe(Stream s)
                        {
                            DataTable dataTable = new DataTable();
                            dataTable.ReadXml(s);
                        }
                    }
                }
                """, TestContext.CancellationToken,
                GetCSharpResultAt(12, 13, "XmlReadMode DataTable.ReadXml(Stream stream)"));
        }

        [TestMethod]
        public async Task DerivedReadXml_DiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System.IO;
                using System.Data;

                namespace Blah
                {
                    public class Program
                    {
                        public void Unsafe(string s)
                        {
                            MyDataTable dataTable = new MyDataTable();
                            dataTable.ReadXml(s);
                        }
                    }

                    public class MyDataTable : DataTable
                    {
                    }
                }
                """, TestContext.CancellationToken,
                GetCSharpResultAt(12, 13, "XmlReadMode DataTable.ReadXml(string fileName)"));
        }

        [TestMethod]
        public async Task RejectChanges_NoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System.IO;
                using System.Data;

                namespace Blah
                {
                    public class Program
                    {
                        public void Safe(Stream s)
                        {
                            DataTable dataTable = new DataTable();
                            dataTable.RejectChanges();
                        }
                    }
                }
                """, TestContext.CancellationToken);
        }

        private static DiagnosticResult GetCSharpResultAt(int line, int column, params string[] arguments)
#pragma warning disable RS0030 // Do not use banned APIs
            => VerifyCS.Diagnostic(DoNotUseDataTableReadXml.RealMethodUsedDescriptor)
                .WithLocation(line, column)
#pragma warning restore RS0030 // Do not use banned APIs
                .WithArguments(arguments);
    }
}
