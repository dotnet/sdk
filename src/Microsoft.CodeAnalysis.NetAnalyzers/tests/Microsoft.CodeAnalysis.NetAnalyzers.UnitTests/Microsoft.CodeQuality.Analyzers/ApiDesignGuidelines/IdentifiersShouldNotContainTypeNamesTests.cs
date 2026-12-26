// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Testing;
using Test.Utilities;
using VerifyCS = Test.Utilities.CSharpCodeFixVerifier<
    Microsoft.CodeQuality.Analyzers.ApiDesignGuidelines.IdentifiersShouldNotContainTypeNames,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;

namespace Microsoft.CodeQuality.Analyzers.ApiDesignGuidelines.UnitTests
{
    [TestClass]
    public class IdentifiersShouldNotContainTypeNamesTests
    {
        public TestContext TestContext { get; set; }

        [TestMethod]
        public async Task CSharp_CA1720_NoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                public class IntA
                {
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CSharp_CA1720_SomeDiagnostic1Async()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                public class Int
                {
                }

                """, TestContext.CancellationToken,
    GetCA1720CSharpResultAt(line: 2, column: 14, identifierName: "Int"));
        }

        [TestMethod, WorkItem(1432, "https://github.com/dotnet/roslyn-analyzers/issues/1432")]
        public async Task CSharp_CA1720_Internal_NoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                class Int
                {
                }

                public class C
                {
                    private class Int
                    {
                    }
                }

                internal class C2
                {
                    public class Int
                    {
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CSharp_CA1720_SomeDiagnostic2Async()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                public struct Int32
                {
                }

                """, TestContext.CancellationToken,
    GetCA1720CSharpResultAt(line: 2, column: 15, identifierName: "Int32"));
        }

        [TestMethod]
        public async Task CSharp_CA1720_SomeDiagnostic3Async()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                public enum Int64
                {
                }

                """, TestContext.CancellationToken,
    GetCA1720CSharpResultAt(line: 2, column: 13, identifierName: "Int64"));
        }

        [TestMethod]
        public async Task CSharp_CA1720_SomeDiagnostic4Async()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                public class Derived
                {
                   public void Int()
                   {
                   }
                }

                """, TestContext.CancellationToken,
    GetCA1720CSharpResultAt(line: 4, column: 16, identifierName: "Int"));
        }

        [TestMethod]
        public async Task CSharp_CA1720_SomeDiagnostic5Async()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                public class SomeClass
                {
                   public void SomeMethod(int Int)
                   {
                   }
                }

                """, TestContext.CancellationToken,
    GetCA1720CSharpResultAt(line: 4, column: 31, identifierName: "Int"));
        }

        [TestMethod]
        public async Task CSharp_CA1720_SomeDiagnostic6Async()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                public class DerivedClass
                {
                   public int Int;
                }

                """, TestContext.CancellationToken,
    GetCA1720CSharpResultAt(line: 4, column: 15, identifierName: "Int"));
        }

        [TestMethod]
        public async Task CSharp_CA1720_NoDiagnosticOnEqualsOverrideAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                public class SomeClass
                {
                   public override bool Equals(object obj)
                   {
                        throw new System.NotImplementedException();
                   }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CSharp_CA1720_DiagnosticOnAbstractBaseNotImplementationAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;

                public abstract class Base
                {
                    public abstract void BaseMethod(object okay, object @object);
                    public abstract int this[Guid guid] { get; }
                }

                public class Derived : Base
                {
                    public override void BaseMethod(object okay, object @object)
                    {
                    }

                    public override int this[Guid guid]
                    {
                        get { return 0; }
                    }
                }
                """, TestContext.CancellationToken,
    GetCA1720CSharpResultAt(line: 6, column: 57, identifierName: "object"),
    GetCA1720CSharpResultAt(line: 7, column: 35, identifierName: "guid"));
        }

        [TestMethod]
        public async Task CSharp_CA1720_DiagnosticOnBaseNotImplementationAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;

                public class Base
                {
                    public virtual void BaseMethod(object okay, object @object)
                    {
                    }

                    public virtual int this[Guid guid]
                    {
                        get { return 0; }
                    }
                }

                public class Derived : Base
                {
                    public override void BaseMethod(object okay, object @object)
                    {
                    }

                    public override int this[Guid guid]
                    {
                        get { return 1; }
                    }
                }
                """, TestContext.CancellationToken,
    GetCA1720CSharpResultAt(line: 6, column: 56, identifierName: "object"),
    GetCA1720CSharpResultAt(line: 10, column: 34, identifierName: "guid"));
        }

        [TestMethod]
        public async Task CSharp_CA1720_DiagnosticOnBaseNotNestedImplementationAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                public class Base
                {
                    public virtual void BaseMethod(object okay, object @object)
                    {
                    }
                }

                public class Derived : Base
                {
                }

                public class SomeClass : Derived
                {
                    public override void BaseMethod(object okay, object @object)
                    {
                    }
                }
                """, TestContext.CancellationToken,
    GetCA1720CSharpResultAt(line: 4, column: 56, identifierName: "object"));
        }

        [TestMethod]
        public async Task CSharp_CA1720_DiagnosticOnInterfaceNotImplicitImplementationAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;

                public interface IDerived
                {
                    void DerivedMethod(object okay, object @object);
                }

                public class Derived : IDerived
                {
                    public void DerivedMethod(object okay, object @object)
                    {
                    }
                }
                """, TestContext.CancellationToken,
    GetCA1720CSharpResultAt(line: 6, column: 44, identifierName: "object"));
        }

        [TestMethod]
        public async Task CSharp_CA1720_DiagnosticOnInterfaceNotExplicitImplementationAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;

                public interface IDerived
                {
                    void DerivedMethod(object okay, object @object);
                }

                public class Derived : IDerived
                {
                    void IDerived.DerivedMethod(object okay, object @object)
                    {
                    }
                }
                """, TestContext.CancellationToken,
    GetCA1720CSharpResultAt(line: 6, column: 44, identifierName: "object"));
        }

        [TestMethod]
        public async Task CSharp_CA1720_DiagnosticOnGenericInterfaceNotImplicitImplementationAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;

                public interface IDerived<in T1, in T2>
                {
                    void DerivedMethod(int okay, T1 @object, T2 @int);
                }

                public class Derived : IDerived<int, string>
                {
                    public void DerivedMethod(int okay, int @object, string @int)
                    {
                    }
                }
                """, TestContext.CancellationToken,
    GetCA1720CSharpResultAt(line: 6, column: 37, identifierName: "object"),
    GetCA1720CSharpResultAt(line: 6, column: 49, identifierName: "int"));
        }

        [TestMethod]
        public async Task CSharp_CA1720_DiagnosticOnGenericInterfaceNotExplicitImplementationAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;

                public interface IDerived<in T1, in T2>
                {
                    void DerivedMethod(int okay, T1 @object, T2 @int);
                }

                public class Derived : IDerived<int, string>
                {
                    void IDerived<int, string>.DerivedMethod(int okay, int @object, string @int)
                    {
                    }
                }
                """, TestContext.CancellationToken,
    GetCA1720CSharpResultAt(line: 6, column: 37, identifierName: "object"),
    GetCA1720CSharpResultAt(line: 6, column: 49, identifierName: "int"));
        }

        [TestMethod]
        public async Task CSharp_CA1720_DiagnosticOnInterfaceNotNestedImplicitImplementationAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;

                public interface IDerived
                {
                    void DerivedMethod(object okay, object @object);
                }

                public interface IMyInterface : IDerived
                {
                }

                public class Derived : IMyInterface
                {
                    public void DerivedMethod(object okay, object @object)
                    {
                    }
                }
                """, TestContext.CancellationToken,
    GetCA1720CSharpResultAt(line: 6, column: 44, identifierName: "object"));
        }

        [TestMethod]
        public async Task CSharp_CA1720_DiagnosticOnInterfaceNotNestedExplicitImplementationAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;

                public interface IDerived
                {
                    void DerivedMethod(object okay, object @object);
                }

                public interface IMyInterface : IDerived
                {
                }

                public class Derived : IMyInterface
                {
                    void IDerived.DerivedMethod(object okay, object @object)
                    {
                    }
                }
                """, TestContext.CancellationToken,
    GetCA1720CSharpResultAt(line: 6, column: 44, identifierName: "object"));
        }

        [TestMethod]
        public async Task CSharp_CA1720_DiagnosticOnGenericInterfaceNotNestedImplicitImplementationAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;

                public interface IDerived<in T1, in T2>
                {
                    void DerivedMethod(int okay, T1 @object, T2 @int);
                }

                public interface IMyInterface<in T1, in T2> : IDerived<T1, T2>
                {
                }

                public class Derived : IMyInterface<int, string>
                {
                    public void DerivedMethod(int okay, int @object, string @int)
                    {
                    }
                }
                """, TestContext.CancellationToken,
    GetCA1720CSharpResultAt(line: 6, column: 37, identifierName: "object"),
    GetCA1720CSharpResultAt(line: 6, column: 49, identifierName: "int"));
        }

        [TestMethod]
        public async Task CSharp_CA1720_DiagnosticOnGenericInterfaceNotNestedExplicitImplementationAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;

                public interface IDerived<in T1, in T2>
                {
                    void DerivedMethod(int okay, T1 @object, T2 @int);
                }

                public interface IMyInterface<in T1, in T2> : IDerived<T1, T2>
                {
                }

                public class Derived : IMyInterface<int, string>
                {
                    void IDerived<int, string>.DerivedMethod(int okay, int @object, string @int)
                    {
                    }
                }
                """, TestContext.CancellationToken,
    GetCA1720CSharpResultAt(line: 6, column: 37, identifierName: "object"),
    GetCA1720CSharpResultAt(line: 6, column: 49, identifierName: "int"));
        }

        [TestMethod]
        public async Task CSharp_CA1720_NoDiagnosticOnIEqualityComparerGetHashCodeImplicitImplementationAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                using System.Collections.Generic;

                public sealed class SomeEqualityComparer : IEqualityComparer<string>, IEqualityComparer<int>
                {
                    public bool Equals(string x, string y) { throw new NotImplementedException(); }

                    public bool Equals(int x, int y) { throw new NotImplementedException(); }

                    public int GetHashCode(string obj)
                    {
                        throw new NotImplementedException();
                    }

                    public int GetHashCode(int obj)
                    {
                        throw new NotImplementedException();
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CSharp_CA1720_NoDiagnosticOnIEqualityComparerGetHashCodeExplicitImplementationAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                using System.Collections.Generic;

                public sealed class SomeEqualityComparer : IEqualityComparer<string>, IEqualityComparer<int>
                {
                    public bool Equals(string x, string y) { throw new NotImplementedException(); }

                    public bool Equals(int x, int y) { throw new NotImplementedException(); }

                    int IEqualityComparer<string>.GetHashCode(string obj)
                    {
                        throw new NotImplementedException();
                    }

                    int IEqualityComparer<int>.GetHashCode(int obj)
                    {
                        throw new NotImplementedException();
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod, WorkItem(1823, "https://github.com/dotnet/roslyn-analyzers/issues/1823")]
        public async Task CA1720_ObjIdentifier_NoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                public class C
                {
                    public void MyMethod(object obj) {}
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod, WorkItem(4052, "https://github.com/dotnet/roslyn-analyzers/issues/4052")]
        public async Task CA1720_TopLevelStatements_NoDiagnosticAsync()
        {
            await new VerifyCS.Test()
            {
                TestState =
                {
                    Sources = { "int x = 0;" },
                    OutputKind = OutputKind.ConsoleApplication,
                },
                LanguageVersion = CodeAnalysis.CSharp.LanguageVersion.CSharp9,
            }.RunAsync(TestContext.CancellationToken);
        }

        #region Helpers

        private static DiagnosticResult GetCA1720CSharpResultAt(int line, int column, string identifierName)
#pragma warning disable RS0030 // Do not use banned APIs
            => VerifyCS.Diagnostic()
                .WithLocation(line, column)
#pragma warning restore RS0030 // Do not use banned APIs
                .WithArguments(identifierName);

        #endregion
    }
}