// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using Microsoft.CodeAnalysis.Testing;
using VerifyCS = Test.Utilities.CSharpCodeFixVerifier<
    Microsoft.CodeQuality.Analyzers.ApiDesignGuidelines.PropertiesShouldNotReturnArraysAnalyzer,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;
using VerifyVB = Test.Utilities.VisualBasicCodeFixVerifier<
    Microsoft.CodeQuality.Analyzers.ApiDesignGuidelines.PropertiesShouldNotReturnArraysAnalyzer,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;

namespace Microsoft.CodeQuality.Analyzers.ApiDesignGuidelines.UnitTests
{
    [TestClass]
    public class PropertiesShouldNotReturnArraysTests
    {
        public TestContext TestContext { get; set; }

        [TestMethod]
        public async Task TestCSharpPropertiesShouldNotReturnArraysWarning1Async()
        {
            //Verify return type is array, warning...
            await VerifyCS.VerifyAnalyzerAsync("""

                    public class Book
                    {
                        private string[] _Pages;
                        public string[] Pages
                        {
                            get { return _Pages; }
                        }
                    }

                """, TestContext.CancellationToken, CreateCSharpResult(5, 25));
        }

        [TestMethod]
        public async Task TestCSharpPropertiesShouldNotReturnArraysNoWarning1Async()
        {
            //Verify if property is override, then no warning...
            await VerifyCS.VerifyAnalyzerAsync("""

                    public abstract class Base
                    {
                        public virtual string[] Pages { get; }
                    }

                    public class Book : Base
                    {
                        public override string[] Pages
                        {
                            get { return null; }
                        }
                    }

                """, TestContext.CancellationToken, CreateCSharpResult(4, 33));
        }

        [TestMethod]
        public async Task TestCSharpPropertiesShouldNotReturnArraysNoWarning2Async()
        {
            //No warning if property definition has no outside visibility
            await VerifyCS.VerifyAnalyzerAsync("""
                public class Outer
                {
                    private class Book
                    {
                        public string[] Pages
                        {
                            get { return null; }
                        }
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task TestCSharpPropertiesShouldNotReturnArraysNoWarning3Async()
        {
            //Attributes can contain properties that return arrays
            await VerifyCS.VerifyAnalyzerAsync("""
                    public class Book : System.Attribute
                    {
                        public string[] Pages
                        {
                            get { return null; }
                        }
                    }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task TestBasicPropertiesShouldNotReturnArraysWarning1Async()
        {
            //Display warning for property return type is Array
            await VerifyVB.VerifyAnalyzerAsync("""

                    Public Class Book
                        Private _Pages As String()
                        Public ReadOnly Property Pages() As String()
                            Get
                                Return _Pages
                            End Get
                        End Property
                    End Class
                """, TestContext.CancellationToken, CreateBasicResult(4, 34));
        }

        [TestMethod]
        public async Task TestBasicPropertiesShouldNotReturnArraysNoWarning1Async()
        {
            //No warning if property definition is override
            await VerifyVB.VerifyAnalyzerAsync("""

                    Public MustInherit Class Base
                        Public Overridable ReadOnly Property Pages() As String()
                    End Class

                    Public Class Book
                        Inherits Base

                        Private _Pages As String()

                        Public Overrides ReadOnly Property Pages() As String()
                            Get
                                Return _Pages
                            End Get
                        End Property
                    End Class
                """, TestContext.CancellationToken
, CreateBasicResult(3, 46));
        }

        [TestMethod]
        public async Task TestBasicPropertiesShouldNotReturnArraysWarning2Async()
        {
            //No warning if property has no outside visibility
            await VerifyVB.VerifyAnalyzerAsync("""
                Public Class Outer
                    Private Class Book
                        Private _Pages As String()
                        Public ReadOnly Property Pages() As String()
                            Get
                                Return _Pages
                            End Get
                        End Property
                    End Class
                End Class
                """, TestContext.CancellationToken);
        }

        private static DiagnosticResult CreateCSharpResult(int line, int col)
#pragma warning disable RS0030 // Do not use banned APIs
            => VerifyCS.Diagnostic()
                .WithLocation(line, col);
#pragma warning restore RS0030 // Do not use banned APIs

        private static DiagnosticResult CreateBasicResult(int line, int col)
#pragma warning disable RS0030 // Do not use banned APIs
            => VerifyVB.Diagnostic()
                .WithLocation(line, col);
#pragma warning restore RS0030 // Do not use banned APIs
    }
}