// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using Microsoft.CodeAnalysis.Testing;
using Test.Utilities;
using VerifyCS = Test.Utilities.CSharpCodeFixVerifier<
    Microsoft.CodeQuality.Analyzers.QualityGuidelines.SealMethodsThatSatisfyPrivateInterfacesAnalyzer,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;
using VerifyVB = Test.Utilities.VisualBasicCodeFixVerifier<
    Microsoft.CodeQuality.Analyzers.QualityGuidelines.SealMethodsThatSatisfyPrivateInterfacesAnalyzer,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;

namespace Microsoft.CodeQuality.Analyzers.QualityGuidelines.UnitTests
{
    [TestClass]
    public class SealMethodsThatSatisfyPrivateInterfacesTests
    {
        public TestContext TestContext { get; set; }

        [TestMethod]
        public async Task TestCSharp_ClassesThatCannotBeSubClassedOutsideThisAssembly_HasNoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                internal interface IFace
                {
                    void M();
                }

                // Declaring type only accessible to this assembly
                internal class C : IFace
                {
                    public virtual void M()
                    {
                    }
                }

                // Declaring type can only be instantiated in this assembly
                public class D : IFace
                {
                    internal D()
                    {
                    }

                    public virtual void M()
                    {
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task TestCSharp_VirtualImplicit_HasDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                internal interface IFace
                {
                    void M();
                }

                public class C : IFace
                {
                    public virtual void M()
                    {
                    }
                }

                """, TestContext.CancellationToken, GetCSharpResultAt(9, 25));
        }

        [TestMethod]
        public async Task TestCSharp_AbstractImplicit_HasDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                internal interface IFace
                {
                    void M();
                }

                public abstract class C : IFace
                {
                    public abstract void M();
                }

                """, TestContext.CancellationToken, GetCSharpResultAt(9, 26));
        }

        [TestMethod]
        public async Task TestCSharp_Explicit_NoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                internal interface IFace
                {
                    void M();
                }

                public class C : IFace
                {
                    void IFace.M()
                    {
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task TestCSharp_NoInterface_NoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                public class C
                {
                    public void M()
                    {
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task TestCSharp_StructImplicit_NoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                internal interface IFace
                {
                    void M();
                }

                public class C : IFace
                {
                    public void M()
                    {
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task TestCSharp_PublicInterface_NoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                public interface IFace
                {
                    void M();
                }

                public class C : IFace
                {
                    public void M()
                    {
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task TestCSharp_OverriddenFromBase_HasDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                internal interface IFace
                {
                    void M();
                }

                public abstract class B
                {
                   public abstract void M();
                }

                public class C : B, IFace
                {
                    public override void M()
                    {
                    }
                }

                """, TestContext.CancellationToken, GetCSharpResultAt(14, 26));
        }

        [TestMethod]
        public async Task TestCSharp_OverriddenFromBaseButMethodIsSealed_NoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                internal interface IFace
                {
                    void M();
                }

                public abstract class B
                {
                   public abstract void M();
                }

                public class C : B, IFace
                {
                    public sealed override void M()
                    {
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task TestCSharp_OverriddenFromBaseButClassIsSealed_NoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                internal interface IFace
                {
                    void M();
                }

                public abstract class B
                {
                   public abstract void M();
                }

                public sealed class C : B, IFace
                {
                    public override void M()
                    {
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task TestCSharp_ImplicitlyImplementedFromBaseMember_HasDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                internal interface IFace
                {
                    void M();
                }

                public class B
                {
                    public virtual void M()
                    {
                    }
                }

                public class C : B, IFace
                {
                }

                """, TestContext.CancellationToken, GetCSharpResultAt(14, 14));
        }

        [TestMethod]
        public async Task TestCSharp_ImplicitlyImplementedFromBaseMember_Public_NoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                public interface IFace
                {
                    void M();
                }

                public class B
                {
                    public virtual void M()
                    {
                    }
                }

                class C : B, IFace
                {
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task TestVB_Overridable_HasDiagnosticAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""

                Friend Interface IFace
                    Sub M()
                End Interface

                Public Class C
                    Implements IFace

                    Public Overridable Sub M() Implements IFace.M
                    End Sub
                End Class

                """, TestContext.CancellationToken, GetBasicResultAt(9, 28));
        }

        [TestMethod]
        public async Task TestVB_MustOverride_HasDiagnosticAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""

                Friend Interface IFace
                    Sub M()
                End Interface

                Public MustInherit Class C
                    Implements IFace

                    Public MustOverride Sub M() Implements IFace.M
                End Class

                """, TestContext.CancellationToken, GetBasicResultAt(9, 29));
        }

        [TestMethod]
        public async Task TestVB_OverridenFromBase_HasDiagnosticAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""

                Friend Interface IFace
                    Sub M()
                End Interface

                Public MustInherit Class B
                    Public MustOverride Sub M()
                End Class

                Public Class C
                    Inherits B
                    Implements IFace

                    Public Overrides Sub M() Implements IFace.M
                    End Sub
                End Class

                """, TestContext.CancellationToken, GetBasicResultAt(14, 26));
        }

        [TestMethod]
        public async Task TestVB_OverridenFromBaseButNotOverridable_NoDiagnosticAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""
                Friend Interface IFace
                    Sub M()
                End Interface

                Public MustInherit Class B
                    Public MustOverride Sub M()
                End Class

                Public Class C
                    Inherits B
                    Implements IFace

                    Public NotOverridable Overrides Sub M() Implements IFace.M
                    End Sub
                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task TestVB_NotExplicit_NoDiagnosticAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""
                Friend Interface IFace
                    Sub M()
                End Interface

                Public MustInherit Class C
                    Implements IFace

                    Public MustOverride Sub M()

                    Public Sub IFace_M() Implements IFace.M
                    End Sub
                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task TestVB_PrivateMethod_NoDiagnosticAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""
                Friend Interface IFace
                    Sub M()
                End Interface

                Public Class C
                    Implements IFace

                    Private Sub M() Implements IFace.M
                    End Sub
                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task TestVB_PublicMethod_NoDiagnosticAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""
                Friend Interface IFace
                    Sub M()
                End Interface

                Public Class C
                    Implements IFace

                    Public Sub M() Implements IFace.M
                    End Sub
                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task TestVB_FriendMethod_NoDiagnosticAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""
                Friend Interface IFace
                    Sub M()
                End Interface

                Public Class C
                    Implements IFace

                    Friend Sub M() Implements IFace.M
                    End Sub
                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task TestVB_PublicInterface_NoDiagnosticAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""
                Public Interface IFace
                    Sub M()
                End Interface

                Public Class C
                    Implements IFace

                    Public Overridable Sub M() Implements IFace.M
                    End Sub
                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod, WorkItem(4406, "https://github.com/dotnet/roslyn-analyzers/issues/4406")]
        public async Task CA2119_ExtendedInterfaceAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                namespace FxCopRule
                {
                    internal interface IInternal1
                    {
                        void Method();
                    }

                    internal interface IInternal2 : IInternal1
                    {
                    }

                    public abstract class ImplementationBase : IInternal2
                    {
                        public abstract void [|Method|]();
                    }
                }
                """, TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                Namespace FxCopRule
                    Friend Interface IInternal1
                        Sub Method()
                    End Interface

                    Friend Interface IInternal2
                        Inherits IInternal1
                    End Interface

                    Public MustInherit Class ImplementationBase
                        Implements IInternal2

                        Public MustOverride Sub [|Method|]() Implements IInternal1.Method
                    End Class
                End Namespace
                """, TestContext.CancellationToken);
        }

        // TODO:

        // sealed overrides - no diagnostic

        [TestMethod, WorkItem(4566, "https://github.com/dotnet/roslyn-analyzers/issues/4566")]
        public async Task CA2119_BaseClassInterface_NoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                namespace NS
                {
                    internal interface IInternal
                    {
                        void Method1();
                    }

                    public class C : IInternal
                    {
                        public virtual void [|Method1|]() { }
                    }

                    public class InheritFromC : C
                    {
                    }
                }
                """, TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                Namespace NS
                    Friend Interface IInternal
                        Sub Method1()
                    End Interface

                    Public Class C
                        Implements IInternal

                        Public Overridable Sub [|Method1|]() Implements IInternal.Method1
                        End Sub
                    End Class

                    Public Class InheritFromC
                        Inherits C
                    End Class
                End Namespace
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