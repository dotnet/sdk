// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using Microsoft.CodeAnalysis.Testing;
using Test.Utilities;
using VerifyCS = Test.Utilities.CSharpCodeFixVerifier<
    Microsoft.CodeQuality.Analyzers.QualityGuidelines.DoNotCallOverridableMethodsInConstructorsAnalyzer,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;
using VerifyVB = Test.Utilities.VisualBasicCodeFixVerifier<
    Microsoft.CodeQuality.Analyzers.QualityGuidelines.DoNotCallOverridableMethodsInConstructorsAnalyzer,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;

namespace Microsoft.CodeQuality.Analyzers.QualityGuidelines.UnitTests
{
    [TestClass]
    public class DoNotCallOverridableMethodsInConstructorsTests
    {
        public TestContext TestContext { get; set; }

        [TestMethod]
        public async Task CA2214VirtualMethodCSharpAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                class C
                {
                    C()
                    {
                        SomeMethod();
                    }

                    protected virtual void SomeMethod() { }
                }

                """, TestContext.CancellationToken,
            GetCA2214CSharpResultAt(6, 9));
        }

        [TestMethod]
        public async Task CA2214VirtualMethodCSharpWithScopeAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                class C
                {
                    C()
                    {
                        [|SomeMethod()|];
                    }

                    protected virtual void SomeMethod() { }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA2214VirtualMethodBasicAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""

                Class C
                    Public Sub New()
                        SomeMethod()
                    End Sub
                    Overridable Sub SomeMethod()
                    End Sub
                End Class

                """, TestContext.CancellationToken,
            GetCA2214BasicResultAt(4, 9));
        }

        [TestMethod]
        public async Task CA2214VirtualMethodBasicwithScopeAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""
                Class C
                    Public Sub New()
                        [|SomeMethod()|]
                    End Sub
                    Overridable Sub SomeMethod()
                    End Sub
                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA2214AbstractMethodCSharpAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                abstract class C
                {
                    C()
                    {
                        SomeMethod();
                    }

                    protected abstract void SomeMethod();
                }

                """, TestContext.CancellationToken,
            GetCA2214CSharpResultAt(6, 9));
        }

        [TestMethod]
        public async Task CA2214AbstractMethodBasicAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""

                MustInherit Class C
                    Public Sub New()
                        SomeMethod()
                    End Sub
                    MustOverride Sub SomeMethod()
                End Class

                """, TestContext.CancellationToken,
            GetCA2214BasicResultAt(4, 9));
        }

        [TestMethod]
        public async Task CA2214MultipleInstancesCSharpAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                abstract class C
                {
                    C()
                    {
                        SomeMethod();
                        SomeOtherMethod();
                    }

                    protected abstract void SomeMethod();
                    protected virtual void SomeOtherMethod() { }
                }

                """, TestContext.CancellationToken,
            GetCA2214CSharpResultAt(6, 9),
            GetCA2214CSharpResultAt(7, 9));
        }

        [TestMethod]
        public async Task CA2214MultipleInstancesBasicAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""

                MustInherit Class C
                    Public Sub New()
                        SomeMethod()
                        SomeOtherMethod()
                    End Sub
                    MustOverride Sub SomeMethod()
                    Overridable Sub SomeOtherMethod()
                    End Sub
                End Class

                """, TestContext.CancellationToken,
           GetCA2214BasicResultAt(4, 9),
           GetCA2214BasicResultAt(5, 9));
        }

        [TestMethod]
        public async Task CA2214NotTopLevelCSharpAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                abstract class C
                {
                    C()
                    {
                        if (true)
                        {
                            SomeMethod();
                        }

                        if (false)
                        {
                            SomeMethod(); // also check unreachable code
                        }
                    }

                    protected abstract void SomeMethod();
                }

                """, TestContext.CancellationToken,
            GetCA2214CSharpResultAt(8, 13),
            GetCA2214CSharpResultAt(13, 13));
        }

        [TestMethod]
        public async Task CA2214NotTopLevelBasicAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""

                MustInherit Class C
                    Public Sub New()
                        If True Then
                            SomeMethod()
                        End If

                        If False Then
                            SomeMethod() ' also check unreachable code
                        End If
                    End Sub
                    MustOverride Sub SomeMethod()
                End Class

                """, TestContext.CancellationToken,
            GetCA2214BasicResultAt(5, 13),
            GetCA2214BasicResultAt(9, 13));
        }

        [TestMethod]
        public async Task CA2214NoDiagnosticsOutsideConstructorCSharpAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                abstract class C
                {
                    protected abstract void SomeMethod();

                    void Method()
                    {
                        SomeMethod();
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA2214NoDiagnosticsOutsideConstructorBasicAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""
                MustInherit Class C
                    MustOverride Sub SomeMethod()

                    Sub Method()
                        SomeMethod()
                    End Sub
                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA2214SpecialInheritanceCSharp_WebAsync()
        {
            await new VerifyCS.Test
            {
                ReferenceAssemblies = AdditionalMetadataReferences.DefaultWithSystemWeb,
                TestState =
                {
                    Sources =
                    {
                        """
                            abstract class C : System.Web.UI.Control
                            {
                                C()
                                {
                                    // no diagnostics because we inherit from System.Web.UI.Control
                                    SomeMethod();
                                    OnLoad(null);
                                }

                                protected abstract void SomeMethod();
                            }

                            abstract class F : System.ComponentModel.Component
                            {
                                F()
                                {
                                    // no diagnostics because we inherit from System.ComponentModel.Component
                                    SomeMethod();
                                }

                                protected abstract void SomeMethod();
                            }
                            """
                    },
                }
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA2214SpecialInheritanceCSharp_WinFormsAsync()
        {
            await new VerifyCS.Test
            {
                ReferenceAssemblies = AdditionalMetadataReferences.DefaultWithWinForms,
                TestState =
                {
                    Sources =
                    {
                        """
                            abstract class D : System.Windows.Forms.Control
                            {
                                D()
                                {
                                    // no diagnostics because we inherit from System.Windows.Forms.Control
                                    SomeMethod();
                                    OnPaint(null);
                                }

                                protected abstract void SomeMethod();
                            }

                            class ControlBase : System.Windows.Forms.Control
                            {
                            }

                            class E : ControlBase
                            {
                                E()
                                {
                                    OnGotFocus(null); // no diagnostics when we're not an immediate descendant of a special class
                                }
                            }

                            abstract class F : System.ComponentModel.Component
                            {
                                F()
                                {
                                    // no diagnostics because we inherit from System.ComponentModel.Component
                                    SomeMethod();
                                }

                                protected abstract void SomeMethod();
                            }
                            """
                    },
                }
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA2214SpecialInheritanceBasic_WinFormsAsync()
        {
            await new VerifyVB.Test
            {
                ReferenceAssemblies = AdditionalMetadataReferences.DefaultWithWinForms,
                TestState =
                {
                    Sources =
                    {
                        """
                            MustInherit Class D
                                Inherits System.Windows.Forms.Control
                                Public Sub New()
                                    ' no diagnostics because we inherit from System.Windows.Forms.Control
                                    SomeMethod()
                                    OnPaint(Nothing)
                                End Sub
                                MustOverride Sub SomeMethod()
                            End Class

                            Class ControlBase
                                Inherits System.Windows.Forms.Control
                            End Class

                            Class E
                                Inherits ControlBase
                                Public Sub New()
                                    OnGotFocus(Nothing) ' no diagnostics when we're not an immediate descendant of a special class
                                End Sub
                            End Class

                            MustInherit Class F
                                Inherits System.ComponentModel.Component
                                Public Sub New()
                                    ' no diagnostics because we inherit from System.ComponentModel.Component
                                    SomeMethod()
                                End Sub
                                MustOverride Sub SomeMethod()
                            End Class
                            """
                    },
                }
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA2214SpecialInheritanceBasic_WebAsync()
        {
            await new VerifyVB.Test
            {
                ReferenceAssemblies = AdditionalMetadataReferences.DefaultWithSystemWeb,
                TestState =
                {
                    Sources =
                    {
                        """
                            MustInherit Class C
                                Inherits System.Web.UI.Control
                                Public Sub New()
                                    ' no diagnostics because we inherit from System.Web.UI.Control
                                    SomeMethod()
                                    OnLoad(Nothing)
                                End Sub
                                MustOverride Sub SomeMethod()
                            End Class

                            MustInherit Class F
                                Inherits System.ComponentModel.Component
                                Public Sub New()
                                    ' no diagnostics because we inherit from System.ComponentModel.Component
                                    SomeMethod()
                                End Sub
                                MustOverride Sub SomeMethod()
                            End Class
                            """
                    },
                }
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA2214VirtualOnOtherClassesCSharpAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                class D
                {
                    public virtual void SomeMethod() {}
                }

                class C
                {
                    public C(object obj, D d)
                    {
                        if (obj.Equals(d))
                        {
                            d.SomeMethod();
                        }
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA2214VirtualOnOtherClassesBasicAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""
                Class D
                    Public Overridable Sub SomeMethod()
                    End Sub
                End Class

                Class C
                    Public Sub New(obj As Object, d As D)
                        If obj.Equals(d) Then
                            d.SomeMethod()
                        End If
                    End Sub
                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod, WorkItem(1652, "https://github.com/dotnet/roslyn-analyzers/issues/1652")]
        public async Task CA2214VirtualInvocationsInLambdaCSharpAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;

                internal abstract class A
                {
                    private readonly Lazy<int> _lazyField;
                    protected A()
                    {
                        _lazyField = new Lazy<int>(() => M());
                    }

                    protected abstract int M();
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod, WorkItem(1652, "https://github.com/dotnet/roslyn-analyzers/issues/1652")]
        public async Task CA2214VirtualInvocationsInLambdaBasicAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System

                Friend MustInherit Class A
                    Private ReadOnly _lazyField As Lazy(Of Integer)

                    Protected Sub New()
                        _lazyField = New Lazy(Of Integer)(Function() M())
                    End Sub

                    Protected MustOverride Function M() As Integer
                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod, WorkItem(4142, "https://github.com/dotnet/roslyn-analyzers/issues/4142")]
        public async Task CA2214_VirtualInvocationsInLambdaAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                using System.Threading;
                using System.Threading.Tasks;

                public class C
                {
                    private readonly Lazy<Task> _initialization;

                    protected C()
                    {
                        Task RunInit() => this.InitializeAsync(this.DisposeCts.Token);
                        this._initialization = new Lazy<Task>(() => Task.Run(RunInit, this.DisposeCts.Token), isThreadSafe: true);
                    }

                    protected CancellationTokenSource DisposeCts { get; } = new CancellationTokenSource();

                    protected Task Initialization => this._initialization.Value;

                    protected virtual async Task InitializeAsync(CancellationToken cancellationToken)
                    {
                        // Content doesn't matter
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod, WorkItem(5286, "https://github.com/dotnet/roslyn-analyzers/issues/5286")]
        public async Task CA2214VirtualOnOtherSameClassesCSharp()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                class C
                {
                    public C(C d)
                    {
                        d.SomeMethod();
                    }
                    public virtual void SomeMethod() {}
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod, WorkItem(5286, "https://github.com/dotnet/roslyn-analyzers/issues/5286")]
        public async Task CA2214VirtualOnOtherSameClassesBasic()
        {
            await VerifyVB.VerifyAnalyzerAsync("""
                Class C
                    Public Sub New(d As C)
                        d.SomeMethod()
                    End Sub
                    Public Overridable Sub SomeMethod()
                    End Sub
                End Class
                """, TestContext.CancellationToken);
        }

        private static DiagnosticResult GetCA2214CSharpResultAt(int line, int column)
#pragma warning disable RS0030 // Do not use banned APIs
            => VerifyCS.Diagnostic()
                .WithLocation(line, column);
#pragma warning restore RS0030 // Do not use banned APIs

        private static DiagnosticResult GetCA2214BasicResultAt(int line, int column)
#pragma warning disable RS0030 // Do not use banned APIs
            => VerifyVB.Diagnostic()
                .WithLocation(line, column);
#pragma warning restore RS0030 // Do not use banned APIs
    }
}