// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using Microsoft.CodeAnalysis.Testing;
using Test.Utilities;
using VerifyCS = Test.Utilities.CSharpCodeFixVerifier<
    Microsoft.CodeQuality.Analyzers.ApiDesignGuidelines.UriPropertiesShouldNotBeStringsAnalyzer,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;
using VerifyVB = Test.Utilities.VisualBasicCodeFixVerifier<
    Microsoft.CodeQuality.Analyzers.ApiDesignGuidelines.UriPropertiesShouldNotBeStringsAnalyzer,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;

namespace Microsoft.CodeQuality.Analyzers.ApiDesignGuidelines.UnitTests
{
    [TestClass]
    public class UriPropertiesShouldNotBeStringsTests
    {
        public TestContext TestContext { get; set; }

        [TestMethod]
        public async Task CA1056NoWarningWithUrlAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                    using System;

                    public class A
                    {
                        public Uri SampleUri { get; set; }
                    }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA1056NoWarningWithUrlNotStringTypeAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                    using System;

                    public class A
                    {
                        public int SampleUri { get; set; }
                    }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA1056WarningWithUrlAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                    using System;

                    public class A
                    {
                        public string SampleUri { get; set; }
                    }

                """, TestContext.CancellationToken, GetCA1056CSharpResultAt(6, 23, "A.SampleUri"));
        }

        [TestMethod]
        public async Task CA1056NoWarningWithNoUrlAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                    using System;

                    public class A
                    {
                        public string Sample { get; set; }
                    }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA1056NoWarningNotPublicAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                    using System;

                    public class A
                    {
                        private string SampleUrl { get; set; }

                        public int CompareTo(object obj) { throw new NotImplementedException(); }
                    }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA1056NoWarningDerivedFromAttributeAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                    using System;

                    public class A : Attribute
                    {
                        private string SampleUrl { get; set; }
                    }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA1056NoWarningOverrideAsync()
        {
            // warning is from base type not overriden one
            await VerifyCS.VerifyAnalyzerAsync("""

                    using System;

                    public class Base
                    {
                        protected virtual string SampleUrl { get; set; }
                    }

                    public class A : Base
                    {
                        protected override string SampleUrl { get; set; }
                    }

                """, TestContext.CancellationToken, GetCA1056CSharpResultAt(6, 34, "Base.SampleUrl"));
        }

        [TestMethod]
        public async Task CA1056WarningVBAsync()
        {
            // C# and VB shares same implementation. so just one vb test
            await VerifyVB.VerifyAnalyzerAsync("""

                    Imports System

                    Public Module A
                        Public ReadOnly Property SampleUrl As String
                                Get
                                    Return Nothing
                                End Get
                            End Property
                    End Module

                """, TestContext.CancellationToken, GetCA1056BasicResultAt(5, 34, "A.SampleUrl"));
        }

        [TestMethod, WorkItem(3146, "https://github.com/dotnet/roslyn-analyzers/issues/3146")]
        public async Task DoNotReportOnInterfaceImplementationAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                public interface IPath
                {
                    string UrlPathSegment { get; }
                }

                public class SomeClass : IPath
                {
                    public string UrlPathSegment { get; }
                }
                """, TestContext.CancellationToken,
                GetCA1056CSharpResultAt(4, 12, "IPath.UrlPathSegment"));

            await VerifyVB.VerifyAnalyzerAsync("""

                Public Interface IPath
                    Property UrlPathSegment As String
                End Interface

                Public Class SomeClass
                    Implements IPath

                    Public Property UrlPathSegment As String Implements IPath.UrlPathSegment
                End Class
                """, TestContext.CancellationToken,
                GetCA1056BasicResultAt(3, 14, "IPath.UrlPathSegment"));
        }

        [TestMethod, WorkItem(6005, "https://github.com/dotnet/roslyn-analyzers/issues/6005")]
        [DataRow("")]
        [DataRow("dotnet_code_quality.excluded_symbol_names = SampleUri")]
        [DataRow("dotnet_code_quality.CA1056.excluded_symbol_names = SampleUri")]
        [DataRow("dotnet_code_quality.CA1056.excluded_symbol_names = Sample*")]
        public async Task CA1056_EditorConfigConfiguration_ExcludedSymbolNamesWithValueOptionAsync(string editorConfigText)
        {
            var csharpTest = new VerifyCS.Test
            {
                TestState =
                {
                    Sources =
                    {
                        """

                            using System;

                            public class A
                            {
                                public string SampleUri { get; set; }
                            }

                            """                    },
                    AnalyzerConfigFiles = { ("/.editorconfig", $"""
                        root = true

                        [*]
                        {editorConfigText}

                        """) }
                }
            };

            if (editorConfigText.Length == 0)
            {
                csharpTest.ExpectedDiagnostics.Add(GetCA1056CSharpResultAt(6, 19, "A.SampleUri"));
            }

            await csharpTest.RunAsync(TestContext.CancellationToken);

            var basicTest = new VerifyVB.Test
            {
                TestState =
                {
                    Sources =
                    {
                        """

                            Imports System

                            Public Module A
                                Public ReadOnly Property SampleUri As String
                                    Get
                                        Return Nothing
                                    End Get
                                End Property
                            End Module
                            """
                    },
                    AnalyzerConfigFiles = { ("/.editorconfig", $"""
                        root = true

                        [*]
                        {editorConfigText}

                        """) }
                }
            };

            if (editorConfigText.Length == 0)
            {
                basicTest.ExpectedDiagnostics.Add(GetCA1056BasicResultAt(5, 30, "A.SampleUri"));
            }

            await basicTest.RunAsync(TestContext.CancellationToken);
        }

        private static DiagnosticResult GetCA1056CSharpResultAt(int line, int column, params string[] args)
#pragma warning disable RS0030 // Do not use banned APIs
            => VerifyCS.Diagnostic()
                .WithLocation(line, column)
#pragma warning restore RS0030 // Do not use banned APIs
                .WithArguments(args);

        private static DiagnosticResult GetCA1056BasicResultAt(int line, int column, params string[] args)
#pragma warning disable RS0030 // Do not use banned APIs
            => VerifyVB.Diagnostic()
                .WithLocation(line, column)
#pragma warning restore RS0030 // Do not use banned APIs
                .WithArguments(args);
    }
}