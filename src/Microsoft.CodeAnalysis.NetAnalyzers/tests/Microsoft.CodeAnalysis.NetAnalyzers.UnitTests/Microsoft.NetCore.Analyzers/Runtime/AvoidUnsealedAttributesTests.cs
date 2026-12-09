// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using Microsoft.CodeAnalysis.Testing;
using VerifyCS = Test.Utilities.CSharpCodeFixVerifier<
    Microsoft.NetCore.Analyzers.Runtime.AvoidUnsealedAttributesAnalyzer,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;
using VerifyVB = Test.Utilities.VisualBasicCodeFixVerifier<
    Microsoft.NetCore.Analyzers.Runtime.AvoidUnsealedAttributesAnalyzer,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;

namespace Microsoft.NetCore.Analyzers.Runtime.UnitTests
{
    [TestClass]
    public class AvoidUnsealedAttributeTests
    {
        public TestContext TestContext { get; set; }

        #region Diagnostic Tests

        [TestMethod]
        public async Task CA1813CSharpDiagnosticProviderTestFiredAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;

                public class C
                {
                    public class AttributeClass: Attribute
                    {
                    }

                    private class AttributeClass2: Attribute
                    {
                    }
                }

                """, TestContext.CancellationToken,
            GetCSharpResultAt(6, 18),
            GetCSharpResultAt(10, 19));
        }

        [TestMethod]
        public async Task CA1813CSharpDiagnosticProviderTestFiredWithScopeAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;

                public class [|AttributeClass|]: Attribute
                {
                }

                public class Outer
                {
                    private class [|AttributeClass2|]: Attribute
                    {
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA1813CSharpDiagnosticProviderTestNotFiredAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;

                public sealed class AttributeClass: Attribute
                {
                    private abstract class AttributeClass2: Attribute
                    {
                        public abstract void F();
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA1813VisualBasicDiagnosticProviderTestFiredAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""

                Imports System

                Public Class AttributeClass
                    Inherits Attribute
                End Class

                Public Class Outer
                    Private Class AttributeClass2
                        Inherits Attribute
                    End Class
                End Class

                """, TestContext.CancellationToken,
            GetBasicResultAt(4, 14),
            GetBasicResultAt(9, 19));
        }

        [TestMethod]
        public async Task CA1813VisualBasicDiagnosticProviderTestFiredwithScopeAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System

                Public Class [|AttributeClass|]
                    Inherits Attribute
                End Class

                Public Class Outer
                    Private Class [|AttributeClass2|]
                        Inherits Attribute
                    End Class
                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA1813VisualBasicDiagnosticProviderTestNotFiredAsync()
        {
            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System

                Public NotInheritable Class AttributeClass
                    Inherits Attribute

                    Private MustInherit Class AttributeClass2
                        Inherits Attribute
                        MustOverride Sub F()
                    End Class
                End Class
                """, TestContext.CancellationToken);
        }

        #endregion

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
