// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Testing;
using VerifyCS = Test.Utilities.CSharpCodeFixVerifier<
    Microsoft.CodeQuality.Analyzers.ApiDesignGuidelines.IdentifiersShouldNotMatchKeywordsAnalyzer,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;
using VerifyVB = Test.Utilities.VisualBasicCodeFixVerifier<
    Microsoft.CodeQuality.Analyzers.ApiDesignGuidelines.IdentifiersShouldNotMatchKeywordsAnalyzer,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;

namespace Microsoft.CodeQuality.Analyzers.ApiDesignGuidelines.UnitTests
{
    /// <summary>
    /// Contains those unit tests for the IdentifiersShouldNotMatchKeywords analyzer that
    /// pertain to the MemberRule, which applies to the names of type members.
    /// </summary>
    [TestClass]
    public class IdentifiersShouldNotMatchKeywordsMemberRuleTests
    {
        public TestContext TestContext { get; set; }

        [TestMethod]
        public async Task CSharpDiagnosticForKeywordNamedPublicVirtualMethodInPublicClassAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                public class C
                {
                    public virtual void @internal() {}
                }
                """, TestContext.CancellationToken,
                GetCSharpResultAt(4, 25, IdentifiersShouldNotMatchKeywordsAnalyzer.MemberRule, "C.internal()", "internal"));
        }

        [TestMethod]
        public async Task BasicDiagnosticForKeywordNamedPublicVirtualMethodInPublicClassAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""

                Public Class C
                    Public Overridable Sub internal()
                    End Sub
                End Class

                """, TestContext.CancellationToken,
                GetBasicResultAt(3, 28, IdentifiersShouldNotMatchKeywordsAnalyzer.MemberRule, "C.internal()", "internal"));
        }

        [TestMethod]
        public async Task CSharpNoDiagnosticForCaseSensitiveKeywordNamedPublicVirtualMethodInPublicClassWithDifferentCasingAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                public class C
                {
                    public virtual void @iNtErNaL() {}
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task BasicNoDiagnosticForCaseSensitiveKeywordNamedPublicVirtualMethodInPublicClassWithDifferentCasingAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""
                Public Class C
                    Public Overridable Sub iNtErNaL()
                    End Sub
                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CSharpDiagnosticForCaseInsensitiveKeywordNamedPublicVirtualMethodInPublicClassAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                public class C
                {
                    // Matches VB AddHandler keyword:
                    public virtual void aDdHaNdLeR() {}
                }
                """, TestContext.CancellationToken,
                GetCSharpResultAt(5, 25, IdentifiersShouldNotMatchKeywordsAnalyzer.MemberRule, "C.aDdHaNdLeR()", "AddHandler"));
        }

        [TestMethod]
        public async Task BasicDiagnosticForCaseInsensitiveKeywordNamedPublicVirtualMethodInPublicClassAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""

                Public Class C
                    ' Matches VB AddHandler keyword:
                    Public Overridable Sub [aDdHaNdLeR]()
                    End Sub
                End Class
                """, TestContext.CancellationToken,
                GetBasicResultAt(4, 28, IdentifiersShouldNotMatchKeywordsAnalyzer.MemberRule, "C.aDdHaNdLeR()", "AddHandler"));
        }

        [TestMethod]
        public async Task CSharpDiagnosticForKeywordNamedProtectedVirtualMethodInPublicClassAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                public class C
                {
                    protected virtual void @for() {}
                }
                """, TestContext.CancellationToken,
                GetCSharpResultAt(4, 28, IdentifiersShouldNotMatchKeywordsAnalyzer.MemberRule, "C.for()", "for"));
        }

        [TestMethod]
        public async Task BasicDiagnosticForKeywordNamedProtectedVirtualMethodInPublicClassAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""

                Public Class C
                    Protected Overridable Sub [for]()
                    End Sub
                End Class
                """, TestContext.CancellationToken,
                GetBasicResultAt(3, 31, IdentifiersShouldNotMatchKeywordsAnalyzer.MemberRule, "C.for()", "for"));
        }

        [TestMethod]
        public async Task CSharpNoDiagnosticForKeywordNamedInternalVirtualMethodInPublicClassAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                public class C
                {
                    internal virtual void @for() {}
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task BasicNoDiagnosticForKeywordNamedInternalVirtualMethodInPublicClassAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""
                Public Class C
                    Friend Overridable Sub [for]()
                    End Sub
                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CSharpNoDiagnosticForKeywordNamedPublicNonVirtualMethodInPublicClassAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                public class C
                {
                    public void @for() {}
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task BasicNoDiagnosticForKeywordNamedPublicNonVirtualMethodInPublicClassAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""
                Public Class C
                    Public Sub [for]()
                    End Sub
                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CSharpNoDiagnosticForNonKeywordNamedPublicVirtualMethodInPublicClassAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                public class C
                {
                    public virtual void fort() {}
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task BasicNoDiagnosticForNonKeywordNamedPublicVirtualMethodInPublicClassAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""
                Public Class C
                    Public Overridable Sub fort()
                    End Sub
                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CSharpNoDiagnosticForKeywordNamedVirtualMethodInInternalClassAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                internal class C
                {
                    public virtual void @for() {}
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task BasicNoDiagnosticForKeywordNamedVirtualMethodInInternalClassAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""
                Friend Class C
                    Public Overridable Sub [for]()
                    End Sub
                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CSharpDiagnosticForKeywordNamedMethodInPublicInterfaceAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                public interface I
                {
                    void @for();
                }
                """, TestContext.CancellationToken,
                GetCSharpResultAt(4, 10, IdentifiersShouldNotMatchKeywordsAnalyzer.MemberRule, "I.for()", "for"));
        }

        [TestMethod]
        public async Task BasicDiagnosticForKeywordNamedMethodInPublicInterfaceAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""

                Public Interface I
                    Sub [for]()
                End Interface
                """, TestContext.CancellationToken,
                GetBasicResultAt(3, 9, IdentifiersShouldNotMatchKeywordsAnalyzer.MemberRule, "I.for()", "for"));
        }

        [TestMethod]
        public async Task CSharpNoDiagnosticForKeywordNamedMethodOfInternalInterfaceAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                internal interface I
                {
                    void @for();
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task BasicNoDiagnosticForKeywordNamedMethodOfInternalInterfaceAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""
                Friend Interface I
                    Sub [for]()
                End Interface
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CSharpDiagnosticForKeyWordNamedPublicVirtualPropertyOfPublicClassAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                public class C
                {
                    private int _for;
                    public virtual int @for
                    {
                        get
                        {
                            return _for;
                        }
                        set
                        {
                            _for = value;
                        }
                    }
                }
                """, TestContext.CancellationToken,
                GetCSharpResultAt(5, 24, IdentifiersShouldNotMatchKeywordsAnalyzer.MemberRule, "C.for", "for"));
        }

        [TestMethod]
        public async Task BasicDiagnosticForKeyWordNamedPublicVirtualPropertyOfPublicClassAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""

                Public Class C
                    Private _for As Integer
                    Public Overridable Property [Sub] As Integer
                        Get
                            Return _for
                        End Get
                        Set(value As Integer)
                            _for = value
                        End Set
                    End Property
                End Class
                """, TestContext.CancellationToken,
                GetBasicResultAt(4, 33, IdentifiersShouldNotMatchKeywordsAnalyzer.MemberRule, "C.Sub", "Sub"));
        }

        [TestMethod]
        public async Task CSharpDiagnosticForKeyWordNamedPublicVirtualAutoPropertyOfPublicClassAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                public class C
                {
                    public virtual int @for { get; set; }
                }
                """, TestContext.CancellationToken,
                GetCSharpResultAt(4, 24, IdentifiersShouldNotMatchKeywordsAnalyzer.MemberRule, "C.for", "for"));
        }

        [TestMethod]
        public async Task BasicDiagnosticForKeyWordNamedPublicVirtualAutoPropertyOfPublicClassAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""

                Public Class C
                    Public Overridable Property [Sub] As Integer
                End Class
                """, TestContext.CancellationToken,
                GetBasicResultAt(3, 33, IdentifiersShouldNotMatchKeywordsAnalyzer.MemberRule, "C.Sub", "Sub"));
        }

        [TestMethod]
        public async Task CSharpDiagnosticForKeyWordNamedPublicVirtualReadOnlyPropertyOfPublicClassAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                public class C
                {
                    private int _for;
                    public virtual int @for
                    {
                        get
                        {
                            return _for;
                        }
                    }
                }
                """, TestContext.CancellationToken,
                GetCSharpResultAt(5, 24, IdentifiersShouldNotMatchKeywordsAnalyzer.MemberRule, "C.for", "for"));
        }

        [TestMethod]
        public async Task BasicDiagnosticForKeyWordNamedPublicVirtualReadOnlyPropertyOfPublicClassAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""

                Public Class C
                    Private _for As Integer
                    Public Overridable ReadOnly Property [Sub] As Integer
                        Get
                            Return _for
                        End Get
                    End Property
                End Class
                """, TestContext.CancellationToken,
                GetBasicResultAt(4, 42, IdentifiersShouldNotMatchKeywordsAnalyzer.MemberRule, "C.Sub", "Sub"));
        }

        [TestMethod]
        public async Task CSharpDiagnosticForKeyWordNamedPublicVirtualWriteOnlyPropertyOfPublicClassAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                public class C
                {
                    private int _for;
                    public virtual int @for
                    {
                        set
                        {
                            _for = value;
                        }
                    }
                }
                """, TestContext.CancellationToken,
                GetCSharpResultAt(5, 24, IdentifiersShouldNotMatchKeywordsAnalyzer.MemberRule, "C.for", "for"));
        }

        [TestMethod]
        public async Task BasicDiagnosticForKeyWordNamedPublicVirtualWriteOnlyPropertyOfPublicClassAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""

                Public Class C
                    Private _for As Integer
                    Public Overridable WriteOnly Property [Sub] As Integer
                        Set(value As Integer)
                            _for = value
                        End Set
                    End Property
                End Class
                """, TestContext.CancellationToken,
                GetBasicResultAt(4, 43, IdentifiersShouldNotMatchKeywordsAnalyzer.MemberRule, "C.Sub", "Sub"));
        }

        [TestMethod]
        public async Task CSharpDiagnosticForKeyWordNamedPublicVirtualExpressionBodyPropertyOfPublicClassAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                public class C
                {
                    private int _for;
                    public virtual int @for => _for;
                }
                """, TestContext.CancellationToken,
                GetCSharpResultAt(5, 24, IdentifiersShouldNotMatchKeywordsAnalyzer.MemberRule, "C.for", "for"));
        }

        [TestMethod]
        public async Task CSharpNoDiagnosticForOverrideOfKeywordNamedPublicVirtualMethodOfPublicClassAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                public class C
                {
                    public virtual void @internal() {}
                }

                public class D : C
                {
                    public override void @internal() {}
                }
                """, TestContext.CancellationToken,
                // Diagnostic for the virtual in C, but none for the override in D.
                GetCSharpResultAt(4, 25, IdentifiersShouldNotMatchKeywordsAnalyzer.MemberRule, "C.internal()", "internal"));
        }

        [TestMethod]
        public async Task BasicNoDiagnosticForOverrideOfKeywordNamedPublicVirtualMethodOfPublicClassAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""

                Public Class C
                    Public Overridable Sub [internal]()
                    End Sub
                End Class

                Public Class D
                    Inherits C
                    Public Overrides Sub [internal]()
                    End Sub
                End Class
                """, TestContext.CancellationToken,
                // Diagnostic for the virtual in C, but none for the override in D.
                GetBasicResultAt(3, 28, IdentifiersShouldNotMatchKeywordsAnalyzer.MemberRule, "C.internal()", "internal"));
        }

        [TestMethod]
        public async Task CSharpNoDiagnosticForSealedOverrideOfKeywordNamedPublicVirtualMethodOfPublicClassAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                public class C
                {
                    public virtual void @internal() {}
                }

                public class D : C
                {
                    public sealed override void @internal() {}
                }
                """, TestContext.CancellationToken,
                // Diagnostic for the virtual in C, but none for the sealed override in D.
                GetCSharpResultAt(4, 25, IdentifiersShouldNotMatchKeywordsAnalyzer.MemberRule, "C.internal()", "internal"));
        }

        [TestMethod]
        public async Task BasicNoDiagnosticForSealedOverrideOfKeywordNamedPublicVirtualMethodOfPublicClassAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""

                Public Class C
                    Public Overridable Sub [friend]()
                    End Sub
                End Class

                Public Class D
                    Inherits C
                    Public NotOverridable Overrides Sub [friend]()
                    End Sub
                End Class
                """, TestContext.CancellationToken,
                // Diagnostic for the virtual in C, but none for the sealed override in D.
                GetBasicResultAt(3, 28, IdentifiersShouldNotMatchKeywordsAnalyzer.MemberRule, "C.friend()", "friend"));
        }

        [TestMethod]
        public async Task CSharpDiagnosticForEachOverloadOfCaseSensitiveKeywordNamedPublicVirtualMethodInPublicClassAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                public class C
                {
                    public virtual void @internal() {}
                    public virtual void @internal(int n) {}
                }
                """, TestContext.CancellationToken,
                GetCSharpResultAt(4, 25, IdentifiersShouldNotMatchKeywordsAnalyzer.MemberRule, "C.internal()", "internal"),
                GetCSharpResultAt(5, 25, IdentifiersShouldNotMatchKeywordsAnalyzer.MemberRule, "C.internal(int)", "internal"));
        }

        [TestMethod]
        public async Task BasicDiagnosticForEachOverloadOfCaseSensitiveKeywordNamedPublicVirtualMethodInPublicClassAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""

                Public Class C
                    Public Overridable Sub internal()
                    End Sub
                    Public Overridable Sub internal(n As Integer)
                    End Sub
                End Class
                """, TestContext.CancellationToken,
                GetBasicResultAt(3, 28, IdentifiersShouldNotMatchKeywordsAnalyzer.MemberRule, "C.internal()", "internal"),
                GetBasicResultAt(5, 28, IdentifiersShouldNotMatchKeywordsAnalyzer.MemberRule, "C.internal(Integer)", "internal"));
        }

        [TestMethod]
        public async Task CSharpNoDiagnosticForKeywordNamedNewMethodInPublicClassAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                public class C
                {
                    public virtual void @for() {}
                }

                public class D : C
                {
                    public new void @for() {}
                }
                """, TestContext.CancellationToken,
                // Diagnostic for the virtual in C, but none for the new method in D.
                GetCSharpResultAt(4, 25, IdentifiersShouldNotMatchKeywordsAnalyzer.MemberRule, "C.for()", "for"));
        }

        [TestMethod]
        public async Task BasicNoDiagnosticForKeywordNamedNewMethodInPublicClassAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""

                Public Class C
                    Public Overridable Sub [for]()
                    End Sub
                End Class

                Public Class D
                    Inherits C

                    Public Shadows Sub [for]()
                    End Sub
                End Class
                """, TestContext.CancellationToken,
                // Diagnostic for the virtual in C, but none for the new method in D.
                GetBasicResultAt(3, 28, IdentifiersShouldNotMatchKeywordsAnalyzer.MemberRule, "C.for()", "for"));
        }

        [TestMethod]
        public async Task CSharpDiagnosticForVirtualNewMethodAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                public class C
                {
                    public virtual void @for() {}
                }

                public class D : C
                {
                    public virtual new void @for() {}
                }
                """, TestContext.CancellationToken,
                // Diagnostics for both the virtual in C, and the virtual new method in D.
                GetCSharpResultAt(4, 25, IdentifiersShouldNotMatchKeywordsAnalyzer.MemberRule, "C.for()", "for"),
                GetCSharpResultAt(9, 29, IdentifiersShouldNotMatchKeywordsAnalyzer.MemberRule, "D.for()", "for"));
        }

        [TestMethod]
        public async Task BasicDiagnosticForVirtualNewMethodAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""

                Public Class C
                    Public Overridable Sub [for]()
                    End Sub
                End Class

                Public Class D
                    Inherits C

                    Public Overridable Shadows Sub [for]()
                    End Sub
                End Class
                """, TestContext.CancellationToken,
                // Diagnostics for both the virtual in C, and the virtual new method in D.
                GetBasicResultAt(3, 28, IdentifiersShouldNotMatchKeywordsAnalyzer.MemberRule, "C.for()", "for"),
                GetBasicResultAt(10, 36, IdentifiersShouldNotMatchKeywordsAnalyzer.MemberRule, "D.for()", "for"));
        }

        [TestMethod]
        public async Task CSharpDiagnosticForKeywordNamedProtectedVirtualMethodInProtectedTypeNestedInPublicClassAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                public class C
                {
                    protected class D
                    {
                        protected virtual void @protected() {}
                    }
                }
                """, TestContext.CancellationToken,
                GetCSharpResultAt(6, 32, IdentifiersShouldNotMatchKeywordsAnalyzer.MemberRule, "C.D.protected()", "protected"));
        }

        [TestMethod]
        public async Task BasicDiagnosticForKeywordNamedProtectedVirtualMethodInProtectedTypeNestedInPublicClassAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""

                Public Class C
                    Protected Class D
                        Protected Overridable Sub [Protected]()
                        End Sub
                    End Class
                End Class
                """, TestContext.CancellationToken,
                GetBasicResultAt(4, 35, IdentifiersShouldNotMatchKeywordsAnalyzer.MemberRule, "C.D.Protected()", "Protected"));
        }

        [TestMethod]
        public async Task CSharpDiagnosticForKeywordNamedPublicVirtualEventInPublicClassAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                public class C
                {
                    public delegate void Callback(object sender, System.EventArgs e);
                    public virtual event Callback @float;
                }
                """, TestContext.CancellationToken,
                // Diagnostics for both the virtual in C, and the virtual new method in D.
                GetCSharpResultAt(5, 35, IdentifiersShouldNotMatchKeywordsAnalyzer.MemberRule, "C.float", "float"));
        }

        // These tests are just to verify that the formatting of the displayed member name
        // is consistent with FxCop, for the case where the class is in a namespace.
        [TestMethod]
        public async Task CSharpDiagnosticForVirtualPublicMethodInPublicClassInNamespaceAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                namespace N
                {
                    public class C
                    {
                        public virtual void @for() {}
                    }
                }
                """, TestContext.CancellationToken,
                // Don't include the namespace name.
                GetCSharpResultAt(6, 29, IdentifiersShouldNotMatchKeywordsAnalyzer.MemberRule, "C.for()", "for"));
        }

        [TestMethod]
        public async Task BasicDiagnosticForVirtualPublicMethodInPublicClassInNamespaceAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""

                Namespace N
                    Public Class C
                        Public Overridable Sub [for]()
                        End Sub
                    End Class
                End Namespace
                """, TestContext.CancellationToken,
                // Don't include the namespace name.
                GetBasicResultAt(4, 32, IdentifiersShouldNotMatchKeywordsAnalyzer.MemberRule, "C.for()", "for"));
        }

        // These tests are just to verify that the formatting of the displayed member name
        // is consistent with FxCop, for the case where the class is generic.
        [TestMethod]
        public async Task CSharpDiagnosticForVirtualPublicMethodInPublicGenericClassAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                public class C<T> where T : class
                {
                    public virtual void @for() {}
                }
                """, TestContext.CancellationToken,
                // Include the type parameter name but not the constraint.
                GetCSharpResultAt(4, 25, IdentifiersShouldNotMatchKeywordsAnalyzer.MemberRule, "C<T>.for()", "for"));
        }

        [TestMethod]
        public async Task BasicDiagnosticForVirtualPublicMethodInPublicGenericClassAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""

                Public Class C(Of T As Class)
                    Public Overridable Sub [for]()
                    End Sub
                End Class
                """, TestContext.CancellationToken,
                // Include the type parameter name but not the constraint.
                GetBasicResultAt(3, 28, IdentifiersShouldNotMatchKeywordsAnalyzer.MemberRule, "C(Of T).for()", "for"));
        }

        [TestMethod]
        [DataRow("dotnet_code_quality.analyzed_symbol_kinds = NamedType")]
        [DataRow("dotnet_code_quality.analyzed_symbol_kinds = NamedType, Property")]
        [DataRow("dotnet_code_quality.CA1716.analyzed_symbol_kinds = NamedType")]
        [DataRow("dotnet_code_quality.CA1716.analyzed_symbol_kinds = NamedType, Property")]
        public async Task UserOptionDoesNotIncludeMethod_NoDiagnosticAsync(string editorConfigText)
        {
            await new VerifyCS.Test
            {
                TestState =
                {
                    Sources =
                    {
                        """
                            public class C
                            {
                                public virtual void @internal() {}
                            }
                            """,
                    },
                    AnalyzerConfigFiles = { ("/.editorconfig", $"""
                        root = true

                        [*]
                        {editorConfigText}
                        """) },
                },
            }.RunAsync(TestContext.CancellationToken);

            await new VerifyVB.Test
            {
                TestState =
                {
                    Sources =
                    {
                        """
                            Public Class C
                                Public Overridable Sub internal()
                                End Sub
                            End Class
                            """,
            },
                    AnalyzerConfigFiles = { ("/.editorconfig", $"""
                        root = true

                        [*]
                        {editorConfigText}
                        """) },
                },
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        [DataRow("dotnet_code_quality.analyzed_symbol_kinds = Method")]
        [DataRow("dotnet_code_quality.analyzed_symbol_kinds = NamedType, Method")]
        [DataRow("dotnet_code_quality.CA1716.analyzed_symbol_kinds = Method")]
        [DataRow("dotnet_code_quality.CA1716.analyzed_symbol_kinds = NamedType, Method")]
        public async Task UserOptionIncludesMethod_DiagnosticAsync(string editorConfigText)
        {
            await new VerifyCS.Test
            {
                TestState =
                {
                    Sources =
                    {
                        """

                            public class C
                            {
                                public virtual void @internal() {}
                            }

                            """,
                    },
                    AnalyzerConfigFiles = { ("/.editorconfig", $"""
                        root = true

                        [*]
                        {editorConfigText}

                        """) },
                    ExpectedDiagnostics = { GetCSharpResultAt(4, 25, IdentifiersShouldNotMatchKeywordsAnalyzer.MemberRule, "C.internal()", "internal"), },
                },
            }.RunAsync(TestContext.CancellationToken);

            await new VerifyVB.Test
            {
                TestState =
                {
                    Sources =
                    {
                        """

                            Public Class C
                                Public Overridable Sub internal()
                                End Sub
                            End Class
                            """,
            },
                    AnalyzerConfigFiles = { ("/.editorconfig", $"""
                        root = true

                        [*]
                        {editorConfigText}

                        """) },
                    ExpectedDiagnostics = { GetBasicResultAt(3, 28, IdentifiersShouldNotMatchKeywordsAnalyzer.MemberRule, "C.internal()", "internal"), },
                },
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        [DataRow("dotnet_code_quality.analyzed_symbol_kinds = NamedType")]
        [DataRow("dotnet_code_quality.analyzed_symbol_kinds = NamedType, Method")]
        [DataRow("dotnet_code_quality.CA1716.analyzed_symbol_kinds = NamedType")]
        [DataRow("dotnet_code_quality.CA1716.analyzed_symbol_kinds = NamedType, Method")]
        public async Task UserOptionDoesNotIncludeProperty_NoDiagnosticAsync(string editorConfigText)
        {
            await new VerifyCS.Test
            {
                TestState =
                {
                    Sources =
                    {
                        """
                            public class C
                            {
                                public virtual int @for { get; set; }
                            }
                            """,
                    },
                    AnalyzerConfigFiles = { ("/.editorconfig", $"""
                        root = true

                        [*]
                        {editorConfigText}
                        """) },
                },
            }.RunAsync(TestContext.CancellationToken);

            await new VerifyVB.Test
            {
                TestState =
                {
                    Sources =
                    {
                        """
                            Public Class C
                                Public Overridable Property [Sub] As Integer
                            End Class
                            """,
            },
                    AnalyzerConfigFiles = { ("/.editorconfig", $"""
                        root = true

                        [*]
                        {editorConfigText}
                        """) },
                },
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        [DataRow("dotnet_code_quality.analyzed_symbol_kinds = Property")]
        [DataRow("dotnet_code_quality.analyzed_symbol_kinds = NamedType, Property")]
        [DataRow("dotnet_code_quality.CA1716.analyzed_symbol_kinds = Property")]
        [DataRow("dotnet_code_quality.CA1716.analyzed_symbol_kinds = NamedType, Property")]
        public async Task UserOptionIncludesProperty_DiagnosticAsync(string editorConfigText)
        {
            await new VerifyCS.Test
            {
                TestState =
                {
                    Sources =
                    {
                        """

                            public class C
                            {
                                public virtual int @for { get; set; }
                            }

                            """,
                    },
                    AnalyzerConfigFiles = { ("/.editorconfig", $"""
                        root = true

                        [*]
                        {editorConfigText}

                        """) },
                    ExpectedDiagnostics = { GetCSharpResultAt(4, 24, IdentifiersShouldNotMatchKeywordsAnalyzer.MemberRule, "C.for", "for"), },
                },
            }.RunAsync(TestContext.CancellationToken);

            await new VerifyVB.Test
            {
                TestState =
                {
                    Sources =
                    {
                        """

                            Public Class C
                                Public Overridable Property [Sub] As Integer
                            End Class
                            """,
            },
                    AnalyzerConfigFiles = { ("/.editorconfig", $"""
                        root = true

                        [*]
                        {editorConfigText}

                        """) },
                    ExpectedDiagnostics = { GetBasicResultAt(3, 33, IdentifiersShouldNotMatchKeywordsAnalyzer.MemberRule, "C.Sub", "Sub"), },
                },
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        [DataRow("dotnet_code_quality.analyzed_symbol_kinds = NamedType")]
        [DataRow("dotnet_code_quality.analyzed_symbol_kinds = NamedType, Property")]
        [DataRow("dotnet_code_quality.CA1716.analyzed_symbol_kinds = NamedType")]
        [DataRow("dotnet_code_quality.CA1716.analyzed_symbol_kinds = NamedType, Property")]
        public async Task UserOptionDoesNotIncludeEvent_NoDiagnosticAsync(string editorConfigText)
        {
            await new VerifyCS.Test
            {
                TestState =
                {
                    Sources =
                    {
                        """
                            public class C
                            {
                                public delegate void Callback(object sender, System.EventArgs e);
                                public virtual event Callback @float;
                            }
                            """,
                    },
                    AnalyzerConfigFiles = { ("/.editorconfig", $"""
                        root = true

                        [*]
                        {editorConfigText}
                        """) },
                },
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        [DataRow("dotnet_code_quality.analyzed_symbol_kinds = Event")]
        [DataRow("dotnet_code_quality.analyzed_symbol_kinds = NamedType, Event")]
        [DataRow("dotnet_code_quality.CA1716.analyzed_symbol_kinds = Event")]
        [DataRow("dotnet_code_quality.CA1716.analyzed_symbol_kinds = NamedType, Event")]
        public async Task UserOptionIncludesEvent_DiagnosticAsync(string editorConfigText)
        {
            await new VerifyCS.Test
            {
                TestState =
                {
                    Sources =
                    {
                        """

                            public class C
                            {
                                public delegate void Callback(object sender, System.EventArgs e);
                                public virtual event Callback @float;
                            }

                            """,
                    },
                    AnalyzerConfigFiles = { ("/.editorconfig", $"""
                        root = true

                        [*]
                        {editorConfigText}

                        """) },
                    ExpectedDiagnostics = { GetCSharpResultAt(5, 35, IdentifiersShouldNotMatchKeywordsAnalyzer.MemberRule, "C.float", "float"), },
                },
            }.RunAsync(TestContext.CancellationToken);
        }

        private static DiagnosticResult GetCSharpResultAt(int line, int column, DiagnosticDescriptor rule, params string[] arguments)
#pragma warning disable RS0030 // Do not use banned APIs
            => VerifyCS.Diagnostic(rule)
                .WithLocation(line, column)
#pragma warning restore RS0030 // Do not use banned APIs
                .WithArguments(arguments);

        private static DiagnosticResult GetBasicResultAt(int line, int column, DiagnosticDescriptor rule, params string[] arguments)
#pragma warning disable RS0030 // Do not use banned APIs
            => VerifyVB.Diagnostic(rule)
                .WithLocation(line, column)
#pragma warning restore RS0030 // Do not use banned APIs
                .WithArguments(arguments);
    }
}