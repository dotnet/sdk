// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using Test.Utilities;
using VerifyCS = Test.Utilities.CSharpCodeFixVerifier<
    Microsoft.CodeQuality.Analyzers.QualityGuidelines.SealMethodsThatSatisfyPrivateInterfacesAnalyzer,
    Microsoft.CodeQuality.Analyzers.QualityGuidelines.SealMethodsThatSatisfyPrivateInterfacesFixer>;
using VerifyVB = Test.Utilities.VisualBasicCodeFixVerifier<
    Microsoft.CodeQuality.Analyzers.QualityGuidelines.SealMethodsThatSatisfyPrivateInterfacesAnalyzer,
    Microsoft.CodeQuality.VisualBasic.Analyzers.QualityGuidelines.BasicSealMethodsThatSatisfyPrivateInterfacesFixer>;

namespace Microsoft.CodeQuality.Analyzers.QualityGuidelines.UnitTests
{
    [TestClass]
    public class SealMethodsThatSatisfyPrivateInterfacesFixerTests
    {
        [TestMethod]
        public async Task TestCSharp_OverriddenMethodChangedToSealedAsync()
        {
            await VerifyCS.VerifyCodeFixAsync(
@"internal interface IFace
{
    void M();
}

public abstract class B
{
    public abstract void M();
}

public class C : B, IFace
{
    public override void [|M|]()
    {
    }
}",

@"internal interface IFace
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
}");
        }

        [TestMethod]
        public async Task TestCSharp_VirtualMethodChangedToNotVirtualAsync()
        {
            await VerifyCS.VerifyCodeFixAsync(
@"internal interface IFace
{
    void M();
}

public class C : IFace
{
    public virtual void [|M|]()
    {
    }
}",

@"internal interface IFace
{
    void M();
}

public class C : IFace
{
    public void M()
    {
    }
}");
        }

        [TestMethod]
        public async Task TestCSharp_AbstractMethodChangedToNotAbstractAsync()
        {
            await VerifyCS.VerifyCodeFixAsync(
@"internal interface IFace
{
    void M();
}

public abstract class C : IFace
{
    public abstract void [|M|]();
}",

@"internal interface IFace
{
    void M();
}

public abstract class C : IFace
{
    public void M()
    {
    }
}");
        }

        [TestMethod]
        public async Task TestCSharp_AbstractPropertyChangedToNotAbstractAsync()
        {
            await VerifyCS.VerifyCodeFixAsync("""
                internal interface IFace
                {
                    int P { get; set; }
                }

                public abstract class C : IFace
                {
                    public abstract int [|P|] { [|get|]; [|set|]; }
                }
                """,
                """
                internal interface IFace
                {
                    int P { get; set; }
                }

                public abstract class C : IFace
                {
                    public int P { get; set; }
                }
                """);
        }

        [TestMethod]
        public async Task TestCSharp_AbstractGetOnlyPropertyChangedToNotAbstractAsync()
        {
            await VerifyCS.VerifyCodeFixAsync("""
                internal interface IFace
                {
                    int P { get; }
                }

                public abstract class C : IFace
                {
                    public abstract int [|P|] { [|get|]; }
                }
                """,
                """
                internal interface IFace
                {
                    int P { get; }
                }

                public abstract class C : IFace
                {
                    public int P { get; }
                }
                """);
        }

        [TestMethod]
        public async Task TestCSharp_VirtualGetOnlyPropertyChangedToNotVirtualAsync()
        {
            await VerifyCS.VerifyCodeFixAsync("""
                internal interface IFace
                {
                    int P { get; }
                }

                public class C : IFace
                {
                    public virtual int [|P|] { [|get|] { return 0; } }
                }
                """,
                """
                internal interface IFace
                {
                    int P { get; }
                }

                public class C : IFace
                {
                    public int P { get { return 0; } }
                }
                """);
        }

        [TestMethod]
        public async Task TestCSharp_ContainingTypeChangedToSealedAsync()
        {
            await new VerifyCS.Test
            {
                TestState =
                {
                    Sources =
                    {
                        @"internal interface IFace
{
    void M();
}

public abstract class B
{
    public abstract void M();
}

public class C : B, IFace
{
    public override void [|M|]()
    {
    }
}",
                    },
                },
                FixedState =
                {
                    Sources =
                    {
                        @"internal interface IFace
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
}",
                    },
                },
                CodeActionIndex = 1,
                CodeActionEquivalenceKey = "MakeDeclaringTypeSealed",
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod]
        public async Task TestCSharp_ContainingTypeChangedToInternalAsync()
        {
            await new VerifyCS.Test
            {
                TestState =
                {
                    Sources =
                    {
                        @"internal interface IFace
{
    void M();
}

public abstract class B
{
    public abstract void M();
}

public class C : B, IFace
{
    public override void [|M|]()
    {
    }
}",
                    },
                },
                FixedState =
                {
                    Sources =
                    {
                        @"internal interface IFace
{
    void M();
}

public abstract class B
{
    public abstract void M();
}

internal class C : B, IFace
{
    public override void M()
    {
    }
}",
                    },
                },
                CodeActionIndex = 2,
                CodeActionEquivalenceKey = "MakeDeclaringTypeInternal",
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod]
        public async Task TestCSharp_AbstractContainingTypeChangedToInternalAsync()
        {
            await new VerifyCS.Test
            {
                TestState =
                {
                    Sources =
                    {
                        @"internal interface IFace
{
    void M();
}

public abstract class B
{
    public abstract void M();
}

public abstract class C : B, IFace
{
    public override void [|M|]()
    {
    }
}",
                    },
                },
                FixedState =
                {
                    Sources =
                    {
                        @"internal interface IFace
{
    void M();
}

public abstract class B
{
    public abstract void M();
}

internal abstract class C : B, IFace
{
    public override void M()
    {
    }
}",
                    },
                },
                CodeActionIndex = 1, // sealed option is not available because class is abstract
                CodeActionEquivalenceKey = "MakeDeclaringTypeInternal",
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod]
        public async Task TestCSharp_ImplicitOverride_ContainingTypeChangedToSealedAsync()
        {
            await VerifyCS.VerifyCodeFixAsync(
@"internal interface IFace
{
    void M();
}

public class B
{
    public virtual void M()
    {
    }
}

public class [|C|] : B, IFace
{
}",

@"internal interface IFace
{
    void M();
}

public class B
{
    public virtual void M()
    {
    }
}

public sealed class C : B, IFace
{
}");
        }

        [TestMethod]
        public async Task TestCSharp_ImplicitOverride_ContainingTypeChangedToInternalAsync()
        {
            await new VerifyCS.Test
            {
                TestState =
                {
                    Sources =
                    {
                        @"internal interface IFace
{
    void M();
}

public class B
{
    public virtual void M()
    {
    }
}

public class [|C|] : B, IFace
{
}",
                    },
                },
                FixedState =
                {
                    Sources =
                    {
                        @"internal interface IFace
{
    void M();
}

public class B
{
    public virtual void M()
    {
    }
}

internal class C : B, IFace
{
}",
                    },
                },
                CodeActionIndex = 1,
                CodeActionEquivalenceKey = "MakeDeclaringTypeInternal",
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod]
        public async Task TestCSharp_ImplicitOverride_AbstractContainingTypeChangedToInternalAsync()
        {
            await new VerifyCS.Test
            {
                TestState =
                {
                    Sources =
                    {
                        @"internal interface IFace
{
    void M();
}

public abstract class B
{
    public abstract void M();
}

public abstract class [|C|] : B, IFace
{
}",
                    },
                },
                FixedState =
                {
                    Sources =
                    {
                        @"internal interface IFace
{
    void M();
}

public abstract class B
{
    public abstract void M();
}

internal abstract class C : B, IFace
{
}",
                    },
                },
                CodeActionIndex = 0, // sealed option is not available because type is abstract
                CodeActionEquivalenceKey = "MakeDeclaringTypeInternal",
            }.RunAsync(CancellationToken.None);
        }

        [TestMethod]
        public async Task TestBasic_OverriddenMethodChangedToSealedAsync()
        {
            await VerifyVB.VerifyCodeFixAsync(
@"Friend Interface IFace
    Sub M()
End Interface

Public MustInherit Class B
    Public MustOverride Sub M()
End Class

Public Class C
    Inherits B
    Implements IFace

    Public Overrides Sub [|M|]() Implements IFace.M
    End Sub
End Class",

@"Friend Interface IFace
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
End Class");
        }

        [TestMethod]
        public async Task TestBasic_VirtualMethodChangedToNotVirtualAsync()
        {
            await VerifyVB.VerifyCodeFixAsync(
@"Friend Interface IFace
    Sub M()
End Interface

Public Class C
    Implements IFace

    Public Overridable Sub [|M|]() Implements IFace.M
    End Sub
End Class",

@"Friend Interface IFace
    Sub M()
End Interface

Public Class C
    Implements IFace

    Public Sub M() Implements IFace.M
    End Sub
End Class");
        }

        [TestMethod, WorkItem(2285, "https://github.com/dotnet/roslyn-analyzers/issues/2285")]
        public async Task TestBasic_AbstractMethodChangedToNotAbstractAsync()
        {
            await VerifyVB.VerifyCodeFixAsync(
@"Friend Interface IFace
    Sub M()
End Interface

Public MustInherit Class C
    Implements IFace

    Public MustOverride Sub [|M|]() Implements IFace.M ' interface method
End Class",

@"Friend Interface IFace
    Sub M()
End Interface

Public MustInherit Class C
    Implements IFace

    Public Sub M() Implements IFace.M ' interface method
    End Sub
End Class");
        }

        [TestMethod]
        public async Task TestBasic_AbstractFunctionChangedToNotAbstractAsync()
        {
            await VerifyVB.VerifyCodeFixAsync("""
                Friend Interface IFace
                    Function GetValue() As Integer
                End Interface

                Public MustInherit Class C
                    Implements IFace

                    Public MustOverride Function [|GetValue|]() As Integer Implements IFace.GetValue
                End Class
                """,
                """
                Friend Interface IFace
                    Function GetValue() As Integer
                End Interface

                Public MustInherit Class C
                    Implements IFace

                    Public Function GetValue() As Integer Implements IFace.GetValue
                        Throw New System.NotImplementedException()
                    End Function
                End Class
                """);
        }
    }
}