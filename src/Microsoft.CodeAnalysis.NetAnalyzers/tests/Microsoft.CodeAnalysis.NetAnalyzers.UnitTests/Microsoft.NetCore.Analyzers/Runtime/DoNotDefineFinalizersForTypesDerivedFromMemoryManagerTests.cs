// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using VerifyCS = Test.Utilities.CSharpSecurityCodeFixVerifier<
    Microsoft.NetCore.Analyzers.Runtime.DoNotDefineFinalizersForTypesDerivedFromMemoryManager,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;
using VerifyVB = Test.Utilities.VisualBasicSecurityCodeFixVerifier<
    Microsoft.NetCore.Analyzers.Runtime.DoNotDefineFinalizersForTypesDerivedFromMemoryManager,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;

namespace Microsoft.NetCore.Analyzers.Runtime.UnitTests
{
    [TestClass]
    public class DoNotDefineFinalizersForTypesDerivedFromMemoryManagerTests
    {
        public TestContext TestContext { get; set; }

        [TestMethod]
        public async Task ClassNotDerivedFromMemoryManagerOKAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                                using System;

                                namespace TestNamespace
                                {
                                    class TestClass
                                    {
                                        private void TestMethod() { }
                                    }
                                }
                """, TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                                Imports System

                                Namespace TestNamespace
                                    Class TestClass
                                        Private Sub TestMethod()
                                        End Sub
                                    End Class
                                End Namespace
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task ClassHavingFinalizerButNotDerivedFromMemoryManagerOKAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                                using System;

                                namespace TestNamespace
                                {
                                    class TestClass
                                    {
                                        private void TestMethod()
                                        {
                                        }

                                        ~TestClass()
                                        {
                                            TestMethod();
                                        }
                                    }
                                }
                """, TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                                Imports System

                                Namespace TestNamespace
                                    Class TestClass
                                        Private Sub TestMethod()
                                        End Sub

                                        Protected Overrides Sub Finalize()
                                            TestMethod()
                                        End Sub
                                    End Class
                                End Namespace
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task ClassDerivedFromMemoryManagerNoFinilizerOKAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                                using System;
                                using System.Buffers;

                                namespace TestNamespace
                                {
                                    abstract class TestClass<T> : MemoryManager<T>
                                    {
                                    }
                                }
                """, TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                                Imports System
                                Imports System.Buffers

                                Namespace TestNamespace
                                    MustInherit Class TestClass(Of T)
                                        Inherits MemoryManager(Of T)
                                    End Class
                                End Namespace

                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task ClassDerivedFromMemoryManagerWithFinilizerWarnsAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                                using System;
                                using System.Buffers;

                                 namespace TestNamespace
                                 {
                                    class TestClass<T> : MemoryManager<T>
                                    {
                                        public override Span<T> GetSpan()
                                        {
                                            throw new NotImplementedException();
                                        }

                                        public override MemoryHandle Pin(int elementIndex = 0)
                                        {
                                            throw new NotImplementedException();
                                        }

                                        public override void Unpin() { }

                                        ~[|TestClass|](){ }

                                        protected override void Dispose(bool disposing) { }
                                    }
                                }
                """, TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                                Imports System
                                Imports System.Buffers

                                Namespace TestNamespace
                                    MustInherit Class TestClass(Of T)
                                        Inherits MemoryManager(Of T)

                                        Public Overrides Function Pin(ByVal Optional elementIndex As Integer = 0) As MemoryHandle
                                            Throw New NotImplementedException()
                                        End Function

                                        Public Overrides Sub Unpin()
                                        End Sub

                                        Protected Overrides Sub [|Finalize|]()
                                        End Sub

                                        Protected Overrides Sub Dispose(ByVal disposing As Boolean)
                                        End Sub
                                    End Class
                                End Namespace
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task ClassIndirectlyDerivedFromMemoryManagerWithFinilizerWarnsAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                                using System;
                                using System.Buffers;

                                 namespace TestNamespace
                                 {
                                    class Deeper<T> : Middle<T>
                                    {
                                        ~[|Deeper|]() { }
                                    }

                                    class Middle<T> : MemoryManager<T>
                                    {
                                        public override Span<T> GetSpan()
                                        {
                                            throw new NotImplementedException();
                                        }

                                        public override MemoryHandle Pin(int elementIndex = 0)
                                        {
                                            throw new NotImplementedException();
                                        }

                                        public override void Unpin() { }

                                        protected override void Dispose(bool disposing) { }
                                    }
                                }
                """, TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                                Imports System
                                Imports System.Buffers

                                Namespace TestNamespace
                                        MustInherit Class Deeper(Of T)
                                        Inherits Middle(Of T)

                                        Protected Overrides Sub [|Finalize|]()
                                        End Sub
                                    End Class

                                    MustInherit Class Middle(Of T)
                                        Inherits MemoryManager(Of T)

                                        Public Overrides Function Pin(ByVal Optional elementIndex As Integer = 0) As MemoryHandle
                                            Throw New NotImplementedException()
                                        End Function

                                        Public Overrides Sub Unpin()
                                        End Sub

                                        Protected Overrides Sub Dispose(ByVal disposing As Boolean)
                                        End Sub
                                    End Class
                                End Namespace
                """, TestContext.CancellationToken);
        }
    }
}
