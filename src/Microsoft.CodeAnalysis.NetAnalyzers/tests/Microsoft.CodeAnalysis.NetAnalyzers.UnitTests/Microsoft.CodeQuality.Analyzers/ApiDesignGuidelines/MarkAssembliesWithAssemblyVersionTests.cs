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
    public class MarkAssembliesWithAssemblyVersionAttributeTests
    {
        public TestContext TestContext { get; set; }

        [TestMethod]
        public async Task CA1016BasicTestWithNoComplianceAttributeAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync(
"""
    imports System.IO
    imports System.Reflection
    imports System

    < Assembly: CLSCompliant(true)>
        class Program

            Sub Main
            End Sub
        End class
    """, TestContext.CancellationToken,
                VerifyVB.Diagnostic(MarkAssembliesWithAttributesDiagnosticAnalyzer.CA1016Rule));
        }

        [TestMethod]
        public async Task CA1016CSharpTestWithVersionAttributeNotFromBCLAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync(
"""
    using System;
    [assembly:System.CLSCompliantAttribute(true)]
    [assembly:AssemblyVersion("1.2.3.4")]
        class Program
        {
            static void Main(string[] args)
            {
            }
        }
    class AssemblyVersionAttribute : Attribute {
        public AssemblyVersionAttribute(string s) {}
    }
    """, TestContext.CancellationToken,
                VerifyCS.Diagnostic(MarkAssembliesWithAttributesDiagnosticAnalyzer.CA1016Rule));
        }

        [TestMethod]
        public async Task CA1016CSharpTestWithNoVersionAttributeAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync(
"""
    [assembly:System.CLSCompliantAttribute(true)]

        class Program
        {
            static void Main(string[] args)
            {
            }
        }
    """, TestContext.CancellationToken,
                VerifyCS.Diagnostic(MarkAssembliesWithAttributesDiagnosticAnalyzer.CA1016Rule));
        }

        [TestMethod]
        public async Task CA1016CSharpTestWithVersionAttributeAsync()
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
        public async Task CA1016CSharpTestWithTwoFilesWithAttributeAsync()
        {
            await new VerifyCS.Test
            {
                TestState =
                {
                    Sources =
                    {
"""
    [assembly:System.CLSCompliantAttribute(true)]

        class Program
        {
            static void Main(string[] args)
            {
            }
        }
    """,
"""
    using System.Reflection;
    [assembly: AssemblyVersionAttribute("1.2.3.4")]
    """
                    }
                }
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA1016CSharpTestWithVersionAttributeTruncatedAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync(
"""
    using System.Reflection;
    [assembly:AssemblyVersion("1.2.3.4")]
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
        public async Task CA1016CSharpTestWithVersionAttributeFullyQualifiedAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync(
"""
    [assembly:System.CLSCompliantAttribute(true)]

    [assembly:System.Reflection.AssemblyVersion("1.2.3.4")]
        class Program
        {
            static void Main(string[] args)
            {
            }
        }
    """, TestContext.CancellationToken);
        }

        [TestMethod, WorkItem(2143, "https://github.com/dotnet/roslyn-analyzers/issues/2143")]
        public async Task CA1016CSharpTestWithRazorCompiledItemAttributeAsync()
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
