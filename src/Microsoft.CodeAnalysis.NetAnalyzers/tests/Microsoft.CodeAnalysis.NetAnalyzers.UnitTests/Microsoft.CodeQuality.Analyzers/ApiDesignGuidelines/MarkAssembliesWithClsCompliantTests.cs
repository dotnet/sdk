// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using Test.Utilities;
using VerifyCS = Test.Utilities.CSharpCodeFixVerifier<
    Microsoft.CodeQuality.Analyzers.ApiDesignGuidelines.MarkAssembliesWithAttributesDiagnosticAnalyzer,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;
using VerifyVB = Test.Utilities.VisualBasicCodeFixVerifier<
    Microsoft.CodeQuality.Analyzers.ApiDesignGuidelines.MarkAssembliesWithAttributesDiagnosticAnalyzer,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;

namespace Microsoft.CodeQuality.Analyzers.ApiDesignGuidelines.UnitTests
{
    [TestClass]
    public class MarkAssembliesWithCLSCompliantAttributeTests
    {
        public TestContext TestContext { get; set; }

        [TestMethod]
        public async Task CA1014CA1016BasicTestWithCLSCompliantAttributeNoneAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync(
"""
    imports System.Reflection

        class Program

            Sub Main
            End Sub
        End class
    """, TestContext.CancellationToken,
            VerifyVB.Diagnostic(MarkAssembliesWithAttributesDiagnosticAnalyzer.CA1016Rule), VerifyVB.Diagnostic(MarkAssembliesWithAttributesDiagnosticAnalyzer.CA1014Rule));
        }

        [TestMethod]
        public async Task CA1014BasicTestWithNoVersionAttributeAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync(
"""
    imports System.Reflection

    < Assembly: AssemblyVersionAttribute("1.1.3.4")>
        class Program

            Sub Main
            End Sub
        End class
    """, TestContext.CancellationToken,
                VerifyVB.Diagnostic(MarkAssembliesWithAttributesDiagnosticAnalyzer.CA1014Rule));
        }

        [TestMethod]
        public async Task CA1014CSharpTestWithComplianceAttributeNotFromBCLAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync(
"""
    using System;
    using System.Reflection;
    [assembly:AssemblyVersionAttribute("1.2.3.4")]

    [assembly:CLSCompliant(true)]
        class Program
        {
            static void Main(string[] args)
            {
            }
        }
    class CLSCompliantAttribute : Attribute {
        public CLSCompliantAttribute(bool s) {}
    }
    """, TestContext.CancellationToken,
                VerifyCS.Diagnostic(MarkAssembliesWithAttributesDiagnosticAnalyzer.CA1014Rule));
        }

        [TestMethod]
        public async Task CA1014CSharpTestWithNoCLSComplianceAttributeAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync(
"""
    using System.Reflection;
    [assembly:AssemblyVersionAttribute("1.2.3.4")]

    class Program
    {
        static void Main(string[] args)
        {
        }
    }
    """, TestContext.CancellationToken,
                VerifyCS.Diagnostic(MarkAssembliesWithAttributesDiagnosticAnalyzer.CA1014Rule));
        }

        [TestMethod]
        public async Task CA1014CSharpTestWithCLSCompliantAttributeAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync(
"""
    using System;
    using System.Reflection;
    [assembly:AssemblyVersionAttribute("1.2.3.4")]

    [assembly:CLSCompliantAttribute(true)]
    class Program
    {
        static void Main(string[] args)
        {
        }
    }
    """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA1014CSharpTestWithTwoFilesWithAttributeAsync()
        {
            await new VerifyCS.Test
            {
                TestState =
                {
                    Sources =
                    {
"""
    using System.Reflection;
    [assembly:AssemblyVersionAttribute("1.2.3.4")]

    class Program
    {
        static void Main(string[] args)
        {
        }
    }
    """,
"""
    using System;
    [assembly:CLSCompliantAttribute(true)]
    """
                    }
                }
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA1014CSharpTestWithCLSCompliantAttributeTruncatedAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync(
"""
    using System;
    using System.Reflection;
    [assembly:AssemblyVersionAttribute("1.2.3.4")]

    [assembly:CLSCompliant(true)]
    class Program
    {
        static void Main(string[] args)
        {
        }
    }
    """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA1014CSharpTestWithCLSCompliantAttributeFullyQualifiedAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync(
"""
    using System.Reflection;
    [assembly:AssemblyVersionAttribute("1.2.3.4")]
    [assembly:System.CLSCompliantAttribute(true)]
    class Program
    {
        static void Main(string[] args)
        {
        }
    }
    """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA1014CSharpTestWithCLSCompliantAttributeNoneAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync(
"""
    using System.Reflection;
    class Program
    {
        static void Main(string[] args)
        {
        }
    }
    """, TestContext.CancellationToken,
            VerifyCS.Diagnostic(MarkAssembliesWithAttributesDiagnosticAnalyzer.CA1016Rule), VerifyCS.Diagnostic(MarkAssembliesWithAttributesDiagnosticAnalyzer.CA1014Rule));
        }

        [TestMethod, WorkItem(2143, "https://github.com/dotnet/roslyn-analyzers/issues/2143")]
        public async Task CA1014CSharpTestWithRazorCompiledItemAttributeAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync(
"""
    using System;

    [assembly:Microsoft.AspNetCore.Razor.Hosting.RazorCompiledItemAttribute((Type)null, null, null)]

    namespace Microsoft.AspNetCore.Razor.Hosting
    {
        public class RazorCompiledItemAttribute : Attribute
        {
            public RazorCompiledItemAttribute(Type type, string kind, string identifier)
            {
            }
        }
    }

    public class C
    {
    }
    """, TestContext.CancellationToken);
        }
    }
}
