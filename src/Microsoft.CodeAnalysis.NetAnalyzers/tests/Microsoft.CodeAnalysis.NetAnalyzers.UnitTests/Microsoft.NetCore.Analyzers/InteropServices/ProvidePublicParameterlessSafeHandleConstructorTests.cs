// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using Test.Utilities;
using VerifyCS = Test.Utilities.CSharpCodeFixVerifier<
    Microsoft.NetCore.Analyzers.InteropServices.ProvidePublicParameterlessSafeHandleConstructorAnalyzer,
    Microsoft.NetCore.Analyzers.InteropServices.ProvidePublicParameterlessSafeHandleConstructorFixer>;
using VerifyVB = Test.Utilities.VisualBasicCodeFixVerifier<
    Microsoft.NetCore.Analyzers.InteropServices.ProvidePublicParameterlessSafeHandleConstructorAnalyzer,
    Microsoft.NetCore.Analyzers.InteropServices.ProvidePublicParameterlessSafeHandleConstructorFixer>;

namespace Microsoft.NetCore.Analyzers.InteropServices.UnitTests
{
    [TestClass]
    public class ProvidePublicParameterlessSafeHandleConstructorTests
    {
        public TestContext TestContext { get; set; }

        [TestMethod]
        public async Task NonSafeHandleDerivedType_NoDiagnostics_CSAsync()
        {
            string source = """
                class Foo
                {
                    private Foo()
                    {
                    }
                }
                """;
            await VerifyCS.VerifyAnalyzerAsync(source, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task NonSafeHandleDerivedType_NoDiagnostics_VBAsync()
        {
            string source = """
                Class Foo
                    Private Sub New()
                    End Sub
                End Class
                """;
            await VerifyVB.VerifyAnalyzerAsync(source, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task SafeHandleDerivedType_WithParameterlessConstructor_NoDiagnostics_CSAsync()
        {
            string source = """
                using Microsoft.Win32.SafeHandles;

                class FooHandle : SafeHandleZeroOrMinusOneIsInvalid
                {
                    public FooHandle() : base(true)
                    {
                    }

                    protected override bool ReleaseHandle() => true;
                }
                """;
            await VerifyCS.VerifyAnalyzerAsync(source, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task SafeHandleDerivedType_WithParameterlessConstructor_NoDiagnostics_VBAsync()
        {
            string source = """
                Imports Microsoft.Win32.SafeHandles
                Public Class FooHandle : Inherits SafeHandleZeroOrMinusOneIsInvalid
                    Public Sub New()
                        MyBase.New(True)
                    End Sub

                    Protected Overrides Function ReleaseHandle() As Boolean
                        Return True
                    End Function
                End Class
                """;

            await VerifyVB.VerifyAnalyzerAsync(source, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task SafeHandleDerived_WithNonPublicParameterlessConstructor_CodeFix_CSAsync()
        {
            string source = """
                using Microsoft.Win32.SafeHandles;

                class FooHandle : SafeHandleZeroOrMinusOneIsInvalid
                {
                    private [|FooHandle|]() : base(true)
                    {
                    }

                    protected override bool ReleaseHandle() => true;
                }
                """;
            string fixedSource = """
                using Microsoft.Win32.SafeHandles;

                class FooHandle : SafeHandleZeroOrMinusOneIsInvalid
                {
                    public FooHandle() : base(true)
                    {
                    }

                    protected override bool ReleaseHandle() => true;
                }
                """;

            await VerifyCS.VerifyCodeFixAsync(source, fixedSource, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task SafeHandleDerived_WithNonPublicParameterlessConstructor_CodeFix_VBAsync()
        {
            string source = """
                Imports Microsoft.Win32.SafeHandles
                Public Class FooHandle : Inherits SafeHandleZeroOrMinusOneIsInvalid

                    Private Sub [|New|]()
                        MyBase.New(True)
                    End Sub

                    Protected Overrides Function ReleaseHandle() As Boolean
                        Return True
                    End Function

                End Class
                """;
            string fixedSource = """
                Imports Microsoft.Win32.SafeHandles
                Public Class FooHandle : Inherits SafeHandleZeroOrMinusOneIsInvalid

                    Public Sub New()
                        MyBase.New(True)
                    End Sub

                    Protected Overrides Function ReleaseHandle() As Boolean
                        Return True
                    End Function

                End Class
                """;

            await VerifyVB.VerifyCodeFixAsync(source, fixedSource, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task SafeHandleDerived_Abstract_NoPublicConstructor_NoDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Win32.SafeHandles;

                abstract class FooHandle : SafeHandleZeroOrMinusOneIsInvalid
                {
                    protected FooHandle() : base(true)
                    {
                    }

                    protected override bool ReleaseHandle() => true;
                }
                """;

            await VerifyCS.VerifyAnalyzerAsync(source, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task SafeHandleDerived_Abstract_NoPublicConstructor_NoDiagnostic_VBAsync()
        {
            string source = """
                Imports System
                Imports Microsoft.Win32.SafeHandles
                Public MustInherit Class FooHandle : Inherits SafeHandleZeroOrMinusOneIsInvalid

                    Protected Sub New()
                        MyBase.New(True)
                    End Sub

                    Protected Overrides Function ReleaseHandle() As Boolean
                        Return True
                    End Function

                End Class
                """;

            await VerifyVB.VerifyAnalyzerAsync(source, TestContext.CancellationToken);
        }

        [TestMethod]
        [WorkItem(5231, "https://github.com/dotnet/roslyn-analyzers/issues/5231")]
        public async Task SafeHandleDerived_WithInternalParameterlessConstructor_InternalType_NoDiagnostic_CSAsync()
        {
            string source = """
                using System;
                using Microsoft.Win32.SafeHandles;

                internal class BarHandle : SafeHandleZeroOrMinusOneIsInvalid
                {
                    internal BarHandle()
                        : base(true)
                    {
                    }

                    protected override bool ReleaseHandle() => true;
                }
                """;

            await VerifyCS.VerifyCodeFixAsync(source, source, TestContext.CancellationToken);
        }

        [TestMethod]
        [WorkItem(5231, "https://github.com/dotnet/roslyn-analyzers/issues/5231")]
        public async Task SafeHandleDerived_WithInternalParameterlessConstructor_DefaultAccessibilityType_NoDiagnostic_CSAsync()
        {
            string source = """
                using System;
                using Microsoft.Win32.SafeHandles;

                class BarHandle : SafeHandleZeroOrMinusOneIsInvalid
                {
                    internal BarHandle()
                        : base(true)
                    {
                    }

                    protected override bool ReleaseHandle() => true;
                }
                """;

            await VerifyCS.VerifyCodeFixAsync(source, source, TestContext.CancellationToken);
        }

        [TestMethod]
        [WorkItem(5231, "https://github.com/dotnet/roslyn-analyzers/issues/5231")]
        public async Task SafeHandleDerived_WithPrivateProtectedParameterlessConstructor_PrivateProtectedType_NoDiagnostic_CSAsync()
        {
            string source = """
                using System;
                using Microsoft.Win32.SafeHandles;

                class Containing
                {
                    private protected class BarHandle : SafeHandleZeroOrMinusOneIsInvalid
                    {
                        private protected BarHandle()
                            : base(true)
                        {
                        }

                        protected override bool ReleaseHandle() => true;
                    }
                }
                """;

            await VerifyCS.VerifyCodeFixAsync(source, source, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task SafeHandleDerived_WithNonPublicParameterlessConstructor_FixAll_CSAsync()
        {
            string source = """
                using Microsoft.Win32.SafeHandles;

                class FooHandle : SafeHandleZeroOrMinusOneIsInvalid
                {
                    private [|FooHandle|]() : base(true)
                    {
                    }

                    protected override bool ReleaseHandle() => true;
                }

                class BarHandle : SafeHandleZeroOrMinusOneIsInvalid
                {
                    private [|BarHandle|]() : base(true)
                    {
                    }

                    protected override bool ReleaseHandle() => true;
                }
                """;
            string fixedSource = """
                using Microsoft.Win32.SafeHandles;

                class FooHandle : SafeHandleZeroOrMinusOneIsInvalid
                {
                    public FooHandle() : base(true)
                    {
                    }

                    protected override bool ReleaseHandle() => true;
                }

                class BarHandle : SafeHandleZeroOrMinusOneIsInvalid
                {
                    public BarHandle() : base(true)
                    {
                    }

                    protected override bool ReleaseHandle() => true;
                }
                """;

            await VerifyCS.VerifyCodeFixAsync(source, fixedSource, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task SafeHandleDerived_WithNonPublicParameterlessConstructor_FixAll_VBAsync()
        {
            string source = """
                Imports Microsoft.Win32.SafeHandles
                Public Class FooHandle : Inherits SafeHandleZeroOrMinusOneIsInvalid

                    Private Sub [|New|]()
                        MyBase.New(True)
                    End Sub

                    Protected Overrides Function ReleaseHandle() As Boolean
                        Return True
                    End Function
                End Class

                Public Class BarHandle : Inherits SafeHandleZeroOrMinusOneIsInvalid

                    Private Sub [|New|]()
                        MyBase.New(True)
                    End Sub

                    Protected Overrides Function ReleaseHandle() As Boolean
                        Return True
                    End Function
                End Class
                """;
            string fixedSource = """
                Imports Microsoft.Win32.SafeHandles
                Public Class FooHandle : Inherits SafeHandleZeroOrMinusOneIsInvalid

                    Public Sub New()
                        MyBase.New(True)
                    End Sub

                    Protected Overrides Function ReleaseHandle() As Boolean
                        Return True
                    End Function
                End Class

                Public Class BarHandle : Inherits SafeHandleZeroOrMinusOneIsInvalid

                    Public Sub New()
                        MyBase.New(True)
                    End Sub

                    Protected Overrides Function ReleaseHandle() As Boolean
                        Return True
                    End Function
                End Class
                """;

            await VerifyVB.VerifyCodeFixAsync(source, fixedSource, TestContext.CancellationToken);
        }
    }
}
