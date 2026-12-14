// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis.Testing;
using VerifyCS = Test.Utilities.CSharpSecurityCodeFixVerifier<
    Microsoft.NetFramework.Analyzers.DoNotUseInsecureDtdProcessingInApiDesignAnalyzer,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;
using VerifyVB = Test.Utilities.VisualBasicSecurityCodeFixVerifier<
    Microsoft.NetFramework.Analyzers.DoNotUseInsecureDtdProcessingInApiDesignAnalyzer,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;

namespace Microsoft.NetFramework.Analyzers.UnitTests
{
    public partial class DoNotUseInsecureDtdProcessingInApiDesignAnalyzerTests
    {
        private static DiagnosticResult GetCA3077XmlTextReaderDerivedClassSetInsecureSettingsInMethodCSharpResultAt(int line, int column, string name)
#pragma warning disable RS0030 // Do not use banned APIs
            => VerifyCS.Diagnostic().WithLocation(line, column).WithArguments(string.Format(CultureInfo.CurrentCulture, MicrosoftNetFrameworkAnalyzersResources.XmlTextReaderDerivedClassSetInsecureSettingsInMethodMessage, name));
#pragma warning restore RS0030 // Do not use banned APIs

        private static DiagnosticResult GetCA3077XmlTextReaderDerivedClassSetInsecureSettingsInMethodBasicResultAt(int line, int column, string name)
#pragma warning disable RS0030 // Do not use banned APIs
            => VerifyVB.Diagnostic().WithLocation(line, column).WithArguments(string.Format(CultureInfo.CurrentCulture, MicrosoftNetFrameworkAnalyzersResources.XmlTextReaderDerivedClassSetInsecureSettingsInMethodMessage, name));
#pragma warning restore RS0030 // Do not use banned APIs

        [TestMethod]
        public async Task XmlTextReaderDerivedTypeWithEmptyConstructorPriorToNet452ShouldGenerateDiagnosticAsync()
        {
            await new VerifyCS.Test
            {
                ReferenceAssemblies = ReferenceAssemblies.NetFramework.Net45.Default,
                TestCode = """

                    using System;
                    using System.Xml;

                    namespace TestNamespace
                    {
                        class TestClass : XmlTextReader
                        {
                            public TestClass () {}
                        }
                    }
                    """,
                ExpectedDiagnostics =
                {
                    GetCA3077ConstructorCSharpResultAt(9, 16, "TestClass"),
                },
            }.RunAsync(TestContext.CancellationToken);

            await new VerifyVB.Test
            {
                ReferenceAssemblies = ReferenceAssemblies.NetFramework.Net45.Default,
                TestCode = """

                    Imports System.Xml

                    Namespace TestNamespace
                        Class TestClass
                            Inherits XmlTextReader
                            Public Sub New()
                            End Sub
                        End Class
                    End Namespace
                    """,
                ExpectedDiagnostics =
                {
                    GetCA3077ConstructorBasicResultAt(7, 20, "TestClass"),
                },
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task XmlTextReaderDerivedTypeWithEmptyConstructorAfterNet452ShouldNotGenerateDiagnosticAsync()
        {
            await new VerifyCS.Test
            {
                ReferenceAssemblies = ReferenceAssemblies.NetFramework.Net452.Default,
                TestCode = """
                    using System;
                    using System.Xml;

                    namespace TestNamespace
                    {
                        class TestClass : XmlTextReader
                        {
                            public TestClass () {}
                        }
                    }
                    """,
            }.RunAsync(TestContext.CancellationToken);

            await new VerifyVB.Test
            {
                ReferenceAssemblies = ReferenceAssemblies.NetFramework.Net452.Default,
                TestCode = """
                    Imports System.Xml

                    Namespace TestNamespace
                        Class TestClass
                            Inherits XmlTextReader
                            Public Sub New()
                            End Sub
                        End Class
                    End Namespace
                    """,
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task XmlTextReaderDerivedTypeNoCtorSetUrlResolverToXmlResolverMethodShouldGenerateDiagnosticAsync()
        {
            await VerifyCSharpAnalyzerAsync("""

                using System;
                using System.Xml;

                namespace TestNamespace
                {
                    class TestClass : XmlTextReader
                    {
                        public void method()
                        {
                            XmlResolver = new XmlUrlResolver();
                        }
                    }
                }
                """,
                GetCA3077XmlTextReaderDerivedClassSetInsecureSettingsInMethodCSharpResultAt(11, 13, "method")
            );

            await VerifyVisualBasicAnalyzerAsync("""

                Imports System.Xml

                Namespace TestNamespace
                    Class TestClass
                        Inherits XmlTextReader
                        Public Sub method()
                            XmlResolver = New XmlUrlResolver()
                        End Sub
                    End Class
                End Namespace
                """,
                GetCA3077XmlTextReaderDerivedClassSetInsecureSettingsInMethodBasicResultAt(8, 13, "method")
            );
        }

        [TestMethod]
        public async Task XmlTextReaderDerivedTypeSetUrlResolverToXmlResolverMethodShouldGenerateDiagnosticAsync()
        {
            await VerifyCSharpAnalyzerAsync("""

                using System;
                using System.Xml;

                namespace TestNamespace
                {
                    class TestClass : XmlTextReader
                    {
                        public TestClass()
                        {
                            this.XmlResolver = null;
                            this.DtdProcessing = DtdProcessing.Prohibit;
                        }

                        public void method()
                        {
                            XmlResolver = new XmlUrlResolver();
                        }
                    }
                }
                """,
                GetCA3077XmlTextReaderDerivedClassSetInsecureSettingsInMethodCSharpResultAt(17, 13, "method")
            );

            await VerifyVisualBasicAnalyzerAsync("""

                Imports System.Xml

                Namespace TestNamespace
                    Class TestClass
                        Inherits XmlTextReader
                        Public Sub New()
                            Me.XmlResolver = Nothing
                            Me.DtdProcessing = DtdProcessing.Prohibit
                        End Sub

                        Public Sub method()
                            XmlResolver = New XmlUrlResolver()
                        End Sub
                    End Class
                End Namespace
                """,
                GetCA3077XmlTextReaderDerivedClassSetInsecureSettingsInMethodBasicResultAt(13, 13, "method")
            );
        }

        [TestMethod]
        public async Task XmlTextReaderDerivedTypeSetDtdProcessingToParseMethodShouldGenerateDiagnosticAsync()
        {
            await VerifyCSharpAnalyzerAsync("""

                using System;
                using System.Xml;

                namespace TestNamespace
                {
                    class TestClass : XmlTextReader
                    {
                        public TestClass()
                        {
                            this.XmlResolver = null;
                            this.DtdProcessing = DtdProcessing.Prohibit;
                        }

                        public void method()
                        {
                            DtdProcessing = DtdProcessing.Parse;
                        }
                    }
                }
                """,
                GetCA3077XmlTextReaderDerivedClassSetInsecureSettingsInMethodCSharpResultAt(17, 13, "method")
            );

            await VerifyVisualBasicAnalyzerAsync("""

                Imports System.Xml

                Namespace TestNamespace
                    Class TestClass
                        Inherits XmlTextReader
                        Public Sub New()
                            Me.XmlResolver = Nothing
                            Me.DtdProcessing = DtdProcessing.Prohibit
                        End Sub

                        Public Sub method()
                            DtdProcessing = DtdProcessing.Parse
                        End Sub
                    End Class
                End Namespace
                """,
                GetCA3077XmlTextReaderDerivedClassSetInsecureSettingsInMethodBasicResultAt(13, 13, "method")
            );
        }

        [TestMethod]
        public async Task XmlTextReaderDerivedTypeSetUrlResolverToThisXmlResolverMethodShouldGenerateDiagnosticAsync()
        {
            await VerifyCSharpAnalyzerAsync("""

                using System;
                using System.Xml;

                namespace TestNamespace
                {
                    class TestClass : XmlTextReader
                    {
                        public TestClass()
                        {
                            this.XmlResolver = null;
                            this.DtdProcessing = DtdProcessing.Prohibit;
                        }

                        public void method()
                        {
                            this.XmlResolver = new XmlUrlResolver();
                        }
                    }
                }
                """,
                GetCA3077XmlTextReaderDerivedClassSetInsecureSettingsInMethodCSharpResultAt(17, 13, "method")
            );

            await VerifyVisualBasicAnalyzerAsync("""

                Imports System.Xml

                Namespace TestNamespace
                    Class TestClass
                        Inherits XmlTextReader
                        Public Sub New()
                            Me.XmlResolver = Nothing
                            Me.DtdProcessing = DtdProcessing.Prohibit
                        End Sub

                        Public Sub method()
                            Me.XmlResolver = New XmlUrlResolver()
                        End Sub
                    End Class
                End Namespace
                """,
                GetCA3077XmlTextReaderDerivedClassSetInsecureSettingsInMethodBasicResultAt(13, 13, "method")
            );
        }

        [TestMethod]
        public async Task XmlTextReaderDerivedTypeSetUrlResolverToBaseXmlResolverMethodShouldGenerateDiagnosticAsync()
        {
            await VerifyCSharpAnalyzerAsync("""

                using System;
                using System.Xml;

                namespace TestNamespace
                {
                    class TestClass : XmlTextReader
                    {
                        public TestClass()
                        {
                            this.XmlResolver = null;
                            this.DtdProcessing = DtdProcessing.Prohibit;
                        }

                        public void method()
                        {
                            base.XmlResolver = new XmlUrlResolver();
                        }
                    }
                }
                """,
                GetCA3077XmlTextReaderDerivedClassSetInsecureSettingsInMethodCSharpResultAt(17, 13, "method")
            );

            await VerifyVisualBasicAnalyzerAsync("""

                Imports System.Xml

                Namespace TestNamespace
                    Class TestClass
                        Inherits XmlTextReader
                        Public Sub New()
                            Me.XmlResolver = Nothing
                            Me.DtdProcessing = DtdProcessing.Prohibit
                        End Sub

                        Public Sub method()
                            MyBase.XmlResolver = New XmlUrlResolver()
                        End Sub
                    End Class
                End Namespace
                """,
                GetCA3077XmlTextReaderDerivedClassSetInsecureSettingsInMethodBasicResultAt(13, 13, "method")
            );
        }

        [TestMethod]
        public async Task XmlTextReaderDerivedTypeSetXmlResolverToNullMethodShouldNotGenerateDiagnosticAsync()
        {
            await VerifyCSharpAnalyzerAsync("""
                using System;
                using System.Xml;

                namespace TestNamespace
                {
                    class TestClass : XmlTextReader
                    {
                        public TestClass()
                        {
                            this.XmlResolver = null;
                            this.DtdProcessing = DtdProcessing.Prohibit;
                        }

                        public void method()
                        {
                            XmlResolver = null;
                        }
                    }
                }
                """
            );

            await VerifyVisualBasicAnalyzerAsync("""
                Imports System.Xml

                Namespace TestNamespace
                    Class TestClass
                        Inherits XmlTextReader
                        Public Sub New()
                            Me.XmlResolver = Nothing
                            Me.DtdProcessing = DtdProcessing.Prohibit
                        End Sub

                        Public Sub method()
                            XmlResolver = Nothing
                        End Sub
                    End Class
                End Namespace
                """);
        }

        [TestMethod]
        public async Task XmlTextReaderDerivedTypeSetDtdProcessingToProhibitMethodShouldNotGenerateDiagnosticAsync()
        {
            await VerifyCSharpAnalyzerAsync("""
                using System;
                using System.Xml;

                namespace TestNamespace
                {
                    class TestClass : XmlTextReader
                    {
                        public TestClass()
                        {
                            this.XmlResolver = null;
                            this.DtdProcessing = DtdProcessing.Prohibit;
                        }

                        public void method()
                        {
                            DtdProcessing = DtdProcessing.Prohibit;
                        }
                    }
                }
                """
            );

            await VerifyVisualBasicAnalyzerAsync("""
                Imports System.Xml

                Namespace TestNamespace
                    Class TestClass
                        Inherits XmlTextReader
                        Public Sub New()
                            Me.XmlResolver = Nothing
                            Me.DtdProcessing = DtdProcessing.Prohibit
                        End Sub

                        Public Sub method()
                            DtdProcessing = DtdProcessing.Prohibit
                        End Sub
                    End Class
                End Namespace
                """);
        }

        [TestMethod]
        public async Task XmlTextReaderDerivedTypeSetDtdProcessingToTypoMethodShouldNotGenerateDiagnosticAsync()
        {
            await VerifyCSharpAnalyzerAsync("""
                using System;
                using System.Xml;

                namespace TestNamespace
                {
                    class TestClass : XmlTextReader
                    {
                        public TestClass()
                        {
                            this.XmlResolver = null;
                            this.DtdProcessing = DtdProcessing.{|CS1061:Prohib|};
                        }

                        public void method()
                        {
                            DtdProcessing = DtdProcessing.{|CS1061:Prohib|};
                        }
                    }
                }
                """);

            await VerifyVisualBasicAnalyzerAsync("""
                Imports System.Xml

                Namespace TestNamespace
                    Class TestClass
                        Inherits XmlTextReader
                        Public Sub New()
                            Me.XmlResolver = Nothing
                            Me.DtdProcessing = {|BC30456:DtdProcessing.Prohib|}
                        End Sub

                        Public Sub method()
                            DtdProcessing = {|BC30456:DtdProcessing.Prohib|}
                        End Sub
                    End Class
                End Namespace
                """);
        }

        [TestMethod]
        public async Task XmlTextReaderDerivedTypeParseAndNullResolverMethodShouldNotGenerateDiagnosticAsync()
        {
            await VerifyCSharpAnalyzerAsync("""
                using System;
                using System.Xml;

                namespace TestNamespace
                {
                    class TestClass : XmlTextReader
                    {
                        public TestClass()
                        {
                            this.XmlResolver = null;
                            this.DtdProcessing = DtdProcessing.Prohibit;
                        }

                        public void method()
                        {
                            DtdProcessing = DtdProcessing.Parse;
                            XmlResolver = null;
                        }
                    }
                }
                """
            );

            await VerifyVisualBasicAnalyzerAsync("""
                Imports System.Xml

                Namespace TestNamespace
                    Class TestClass
                        Inherits XmlTextReader
                        Public Sub New()
                            Me.XmlResolver = Nothing
                            Me.DtdProcessing = DtdProcessing.Prohibit
                        End Sub

                        Public Sub method()
                            DtdProcessing = DtdProcessing.Parse
                            XmlResolver = Nothing
                        End Sub
                    End Class
                End Namespace
                """);
        }

        [TestMethod]
        public async Task XmlTextReaderDerivedTypeIgnoreAndUrlResolverMethodShouldNotGenerateDiagnosticAsync()
        {
            await VerifyCSharpAnalyzerAsync("""
                using System;
                using System.Xml;

                namespace TestNamespace
                {
                    class TestClass : XmlTextReader
                    {
                        public TestClass()
                        {
                            this.XmlResolver = null;
                            this.DtdProcessing = DtdProcessing.Prohibit;
                        }

                        public void method()
                        {
                            DtdProcessing = DtdProcessing.Ignore;
                            XmlResolver = new XmlUrlResolver();
                        }
                    }
                }
                """
            );

            await VerifyVisualBasicAnalyzerAsync("""
                Imports System.Xml

                Namespace TestNamespace
                    Class TestClass
                        Inherits XmlTextReader
                        Public Sub New()
                            Me.XmlResolver = Nothing
                            Me.DtdProcessing = DtdProcessing.Prohibit
                        End Sub

                        Public Sub method()
                            DtdProcessing = DtdProcessing.Ignore
                            XmlResolver = New XmlUrlResolver()
                        End Sub
                    End Class
                End Namespace
                """);
        }

        [TestMethod]
        public async Task XmlTextReaderDerivedTypeParseAndUrlResolverMethodShouldGenerateDiagnosticAsync()
        {
#pragma warning disable RS0030 // Do not use banned APIs
            DiagnosticResult diagWith2Locations = GetCA3077XmlTextReaderDerivedClassSetInsecureSettingsInMethodCSharpResultAt(17, 13, "method")
                .WithLocation(18, 13);
#pragma warning restore RS0030 // Do not use banned APIs

            await VerifyCSharpAnalyzerAsync("""

                using System;
                using System.Xml;

                namespace TestNamespace
                {
                    class TestClass : XmlTextReader
                    {
                        public TestClass()
                        {
                            this.XmlResolver = null;
                            this.DtdProcessing = DtdProcessing.Prohibit;
                        }

                        public void method()
                        {
                            DtdProcessing = DtdProcessing.Parse;
                            XmlResolver = new XmlUrlResolver();
                        }
                    }
                }
                """,
                diagWith2Locations
            );

#pragma warning disable RS0030 // Do not use banned APIs
            diagWith2Locations = GetCA3077XmlTextReaderDerivedClassSetInsecureSettingsInMethodBasicResultAt(13, 13, "method")
                .WithLocation(14, 13);
#pragma warning restore RS0030 // Do not use banned APIs

            await VerifyVisualBasicAnalyzerAsync("""

                Imports System.Xml

                Namespace TestNamespace
                    Class TestClass
                        Inherits XmlTextReader
                        Public Sub New()
                            Me.XmlResolver = Nothing
                            Me.DtdProcessing = DtdProcessing.Prohibit
                        End Sub

                        Public Sub method()
                            DtdProcessing = DtdProcessing.Parse
                            XmlResolver = New XmlUrlResolver()
                        End Sub
                    End Class
                End Namespace
                """,
                diagWith2Locations
            );
        }

        [TestMethod]
        public async Task XmlTextReaderDerivedTypeSecureResolverInOnePathMethodShouldNotGenerateDiagnosticAsync()
        {
            await VerifyCSharpAnalyzerAsync("""
                using System;
                using System.Xml;

                namespace TestNamespace
                {
                    class TestClass : XmlTextReader
                    {
                        public TestClass()
                        {
                            this.XmlResolver = null;
                            this.DtdProcessing = DtdProcessing.Prohibit;
                        }

                        public void method(bool flag)
                        {
                            DtdProcessing = DtdProcessing.Parse;
                            if (flag)
                            {
                                XmlResolver = null;
                            }
                            else
                            {
                                XmlResolver = new XmlUrlResolver();   // intended false negative, due to the lack of flow analysis
                            }
                        }
                    }
                }
                """
            );

            await VerifyVisualBasicAnalyzerAsync("""
                Imports System.Xml

                Namespace TestNamespace
                    Class TestClass
                        Inherits XmlTextReader
                        Public Sub New()
                            Me.XmlResolver = Nothing
                            Me.DtdProcessing = DtdProcessing.Prohibit
                        End Sub

                        Public Sub method(flag As Boolean)
                            DtdProcessing = DtdProcessing.Parse
                            If flag Then
                                XmlResolver = Nothing
                            Else
                                    ' intended false negative, due to the lack of flow analysis
                                XmlResolver = New XmlUrlResolver()
                            End If
                        End Sub
                    End Class
                End Namespace
                """);
        }

        [TestMethod]
        public async Task XmlTextReaderDerivedTypeSetInsecureSettingsInSeperatePathsMethodShouldNotGenerateDiagnosticAsync()
        {
            await VerifyCSharpAnalyzerAsync("""
                using System;
                using System.Xml;

                namespace TestNamespace
                {
                    class TestClass : XmlTextReader
                    {
                        public TestClass()
                        {
                            this.XmlResolver = null;
                            this.DtdProcessing = DtdProcessing.Prohibit;
                        }

                        public void method(bool flag)
                        {
                            if (flag)
                            {
                                // secure
                                DtdProcessing = DtdProcessing.Ignore;
                                XmlResolver = null;
                            }
                            else
                            {
                                // insecure
                                DtdProcessing = DtdProcessing.Parse;
                                XmlResolver = new XmlUrlResolver();   // intended false negative, due to the lack of flow analysis
                            }
                        }
                    }
                }
                """
            );

            await VerifyVisualBasicAnalyzerAsync("""
                Imports System.Xml

                Namespace TestNamespace
                    Class TestClass
                        Inherits XmlTextReader
                        Public Sub New()
                            Me.XmlResolver = Nothing
                            Me.DtdProcessing = DtdProcessing.Prohibit
                        End Sub

                        Public Sub method(flag As Boolean)
                            If flag Then
                                ' secure
                                DtdProcessing = DtdProcessing.Ignore
                                XmlResolver = Nothing
                            Else
                                ' insecure
                                DtdProcessing = DtdProcessing.Parse
                                    ' intended false negative, due to the lack of flow analysis
                                XmlResolver = New XmlUrlResolver()
                            End If
                        End Sub
                    End Class
                End Namespace
                """);
        }
    }
}

