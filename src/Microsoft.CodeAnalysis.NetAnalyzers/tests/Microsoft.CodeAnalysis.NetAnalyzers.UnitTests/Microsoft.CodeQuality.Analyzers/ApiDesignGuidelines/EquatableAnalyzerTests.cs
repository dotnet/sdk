// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Testing;
using Test.Utilities;
using VerifyCS = Test.Utilities.CSharpCodeFixVerifier<
    Microsoft.CodeQuality.Analyzers.ApiDesignGuidelines.EquatableAnalyzer,
    Microsoft.CodeQuality.Analyzers.ApiDesignGuidelines.EquatableFixer>;

namespace Microsoft.CodeQuality.Analyzers.ApiDesignGuidelines.UnitTests
{
    [TestClass]
    public class EquatableAnalyzerTests
    {
        public TestContext TestContext { get; set; }

        [TestMethod]
        public async Task NoDiagnosticForStructWithNoEqualsOverrideAndNoIEquatableImplementationAsync()
        {
            var code = """
                struct S
                {
                }
                """;
            await VerifyCS.VerifyAnalyzerAsync(code, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task NoDiagnosticForClassWithNoEqualsOverrideAndNoIEquatableImplementationAsync()
        {
            var code = """
                class C
                {
                }
                """;
            await VerifyCS.VerifyAnalyzerAsync(code, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task DiagnosticForStructWithEqualsOverrideButNoIEquatableImplementationAsync()
        {
            var code = """

                struct S
                {
                    public override bool Equals(object other)
                    {
                        return true;
                    }
                }

                """;
            await VerifyCS.VerifyAnalyzerAsync(code, TestContext.CancellationToken,
                GetCSharpResultAt(2, 8, EquatableAnalyzer.ImplementIEquatableDescriptor, "S"));
        }

        [TestMethod]
        public async Task NoDiagnosticForClassWithEqualsOverrideAndNoIEquatableImplementationAsync()
        {
            var code = """
                class C
                {
                    public override bool Equals(object other)
                    {
                        return true;
                    }
                }
                """;
            await VerifyCS.VerifyAnalyzerAsync(code, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task DiagnosticForStructWithIEquatableImplementationButNoEqualsOverrideAsync()
        {
            var code = """

                using System;

                struct S : IEquatable<S>
                {
                    public bool Equals(S other)
                    {
                        return true;
                    }
                }

                """;
            await VerifyCS.VerifyAnalyzerAsync(code, TestContext.CancellationToken,
                GetCSharpResultAt(4, 8, EquatableAnalyzer.OverridesObjectEqualsDescriptor, "S"));
        }

        [TestMethod]
        public async Task DiagnosticForClassWithIEquatableImplementationButNoEqualsOverrideAsync()
        {
            var code = """

                using System;

                class C : IEquatable<C>
                {
                    public bool Equals(C other)
                    {
                        return true;
                    }
                }

                """;
            await VerifyCS.VerifyAnalyzerAsync(code, TestContext.CancellationToken,
                GetCSharpResultAt(4, 7, EquatableAnalyzer.OverridesObjectEqualsDescriptor, "C"));
        }

        [TestMethod]
        public async Task NoDiagnosticForClassWithIEquatableImplementationWithNoParameterListAndNoEqualsOverrideAsync()
        {
            var code = """
                using System;

                class C : {|CS0535:IEquatable<C>|}
                {
                    public bool {|CS0548:Equals|}
                    {
                        {|CS1014:return|} true{|CS1014:;|}
                    }
                }
                """;
            await VerifyCS.VerifyAnalyzerAsync(code, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task NoDiagnosticForClassWithIEquatableImplementationWithMalformedParameterListAndNoEqualsOverrideAsync()
        {
            var code = """
                using System;

                class C : {|CS0535:IEquatable<C>|}
                {
                    public bool Equals({|CS1026:|}
                    {
                        return true;
                    }
                }
                """;
            await VerifyCS.VerifyAnalyzerAsync(code, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task NoDiagnosticForClassWithIEquatableImplementationWithMalformedParameterListAndNoEqualsOverride2Async()
        {
            var code = """
                using System;

                class C : {|CS0535:IEquatable<C>|}
                {
                    public bool Equals{|CS1003:)|}
                    {
                        return true;
                    }
                {|CS1022:}|}
                """;
            await VerifyCS.VerifyAnalyzerAsync(code, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task NoDiagnosticForClassWithIEquatableImplementationWithNoParametersAndNoEqualsOverrideAsync()
        {
            var code = """
                using System;

                class C : {|CS0535:IEquatable<C>|}
                {
                    public bool Equals()
                    {
                        return true;
                    }
                }
                """;
            await VerifyCS.VerifyAnalyzerAsync(code, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task NoDiagnosticForClassWithIEquatableImplementationWithMalformedParameterDeclarationAndNoEqualsOverrideAsync()
        {
            var code = """
                using System;

                class C : {|CS0535:IEquatable<C>|}
                {
                    public bool Equals({|CS0246:x|}{|CS1001:)|}
                    {
                        return true;
                    }
                }
                """;
            await VerifyCS.VerifyAnalyzerAsync(code, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task NoDiagnosticForClassWithIEquatableImplementationWithWrongReturnTypeAndNoEqualsOverrideAsync()
        {
            var code = """
                using System;

                class C : {|CS0738:IEquatable<C>|}
                {
                    public int Equals(C x)
                    {
                        return 1;
                    }
                }
                """;
            await VerifyCS.VerifyAnalyzerAsync(code, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task DiagnosticForClassWithIEquatableImplementationWithNoBodyAndNoEqualsOverrideAsync()
        {
            var code = """

                using System;

                class C : IEquatable<C>
                {
                    public bool {|CS0501:Equals|}(C other){|CS1002:|}
                }

                """;
            await VerifyCS.VerifyAnalyzerAsync(code, TestContext.CancellationToken,
                GetCSharpResultAt(4, 7, EquatableAnalyzer.OverridesObjectEqualsDescriptor, "C"));
        }

        [TestMethod]
        public async Task NoDiagnosticForClassWithIEquatableImplementationWithNoReturnTypeAndNoEqualsOverrideAsync()
        {
            var code = """
                using System;

                class C : {|CS0535:IEquatable<C>|}
                {
                    public {|CS1520:Equals|}(C other)
                    {
                        {|CS0127:return|} true;
                    }
                }
                """;
            await VerifyCS.VerifyAnalyzerAsync(code, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task NoDiagnosticForClassWithEqualsOverrideWithWrongSignatureAndNoIEquatableImplementationAsync()
        {
            var code = """
                using System;

                class C
                {
                    public override bool {|CS0115:Equals|}(object other, int n)
                    {
                        return true;
                    }
                }
                """;
            await VerifyCS.VerifyAnalyzerAsync(code, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task DiagnosticForClassWithExplicitIEquatableImplementationAndNoEqualsOverrideAsync()
        {
            var code = """

                using System;

                class C : IEquatable<C>
                {
                    bool IEquatable<C>.Equals(C other)
                    {
                        return true;
                    }
                }

                """;
            await VerifyCS.VerifyAnalyzerAsync(code, TestContext.CancellationToken,
                GetCSharpResultAt(4, 7, EquatableAnalyzer.OverridesObjectEqualsDescriptor, "C"));
        }

        [TestMethod]
        public async Task DiagnosticForDerivedStructWithEqualsOverrideAndNoIEquatableImplementationAsync()
        {
            var code = """

                using System;

                struct B
                {
                    public override bool Equals(object other)
                    {
                        return false;
                    }
                }

                struct C : {|CS0527:B|}
                {
                    public override bool Equals(object other)
                    {
                        return true;
                    }
                }

                """;
            await VerifyCS.VerifyAnalyzerAsync(code, TestContext.CancellationToken,
                GetCSharpResultAt(4, 8, EquatableAnalyzer.ImplementIEquatableDescriptor, "B"),
                // Test0.cs(12,8): warning CA1066: Implement IEquatable when overriding Object.Equals
                GetCSharpResultAt(12, 8, EquatableAnalyzer.ImplementIEquatableDescriptor, "C"));
        }

        [TestMethod, WorkItem(1914, "https://github.com/dotnet/roslyn-analyzers/issues/1914")]
        public async Task NoDiagnosticForParentClassWithIEquatableImplementationAsync()
        {
            var code = """
                using System;

                public interface IValueObject<T> : IEquatable<T> { }

                public struct S : IValueObject<S>
                {
                    private readonly int value;

                    public override bool Equals(object obj) => obj is S other && Equals(other);

                    public bool Equals(S other) => value == other.value;

                    public override int GetHashCode() => value;
                }
                """;
            await VerifyCS.VerifyAnalyzerAsync(code, TestContext.CancellationToken);
        }

        [TestMethod, WorkItem(2027, "https://github.com/dotnet/roslyn-analyzers/issues/2027")]
        public async Task NoDiagnosticForDerivedTypesWithBaseTypeWithIEquatableImplementation_01Async()
        {
            var code = """
                using System;

                public class A<T> : IEquatable<T>
                    where T : A<T>
                {
                    public virtual bool Equals(T other) => false;

                    public override bool Equals(object obj) => Equals(obj as T);
                }

                public class B : A<B>
                {
                }
                """;
            await VerifyCS.VerifyAnalyzerAsync(code, TestContext.CancellationToken);
        }

        [TestMethod, WorkItem(2027, "https://github.com/dotnet/roslyn-analyzers/issues/2027")]
        public async Task NoDiagnosticForDerivedTypesWithBaseTypeWithIEquatableImplementation_02Async()
        {
            var code = """
                using System;

                public class A<T> : IEquatable<T>
                    where T: class
                {
                    public virtual bool Equals(T other) => false;

                    public override bool Equals(object obj) => Equals(obj as T);
                }

                public class B : A<B>
                {
                }

                public class C<T> : A<T>
                    where T : class
                {
                }

                public class D : C<D>
                {
                }
                """;
            await VerifyCS.VerifyAnalyzerAsync(code, TestContext.CancellationToken);
        }

        [TestMethod, WorkItem(2324, "https://github.com/dotnet/roslyn-analyzers/issues/2324")]
        public async Task CA1066_CSharp_RefStruct_NoDiagnosticAsync()
        {
            await new VerifyCS.Test
            {
                TestCode = """
                    public ref struct S
                    {
                        public override bool Equals(object other)
                        {
                            return false;
                        }
                    }
                    """,
                LanguageVersion = LanguageVersion.CSharp8
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        [WorkItem(5497, "https://github.com/dotnet/roslyn-analyzers/issues/5497")]
        [WorkItem(6513, "https://github.com/dotnet/roslyn-analyzers/issues/6513")]
        public async Task NoDiagnosticForClassWithBaseTypeOverridingAndSealingEqualsAsync()
        {
            var code = """
                using System;

                abstract class Base : IEquatable<Base>
                {
                    public abstract bool Equals(Base other);
                    public sealed override bool Equals(object obj) => Equals(obj as Base);
                }

                class Derived : Base, IEquatable<Derived>
                {
                    public bool Equals(Derived other) => true;
                    public override bool Equals(Base other) => Equals(other as Derived);
                }
                """;
            await VerifyCS.VerifyAnalyzerAsync(code, TestContext.CancellationToken);
        }

        [TestMethod]
        [WorkItem(5497, "https://github.com/dotnet/roslyn-analyzers/issues/5497")]
        [WorkItem(6513, "https://github.com/dotnet/roslyn-analyzers/issues/6513")]
        public async Task NoDiagnosticForClassWithBaseTypeOfTheBaseTypeOverridingAndSealingEqualsAsync()
        {
            var code = """
                using System;

                abstract class SuperBase : IEquatable<SuperBase>
                {
                    public abstract bool Equals(SuperBase other);
                    public sealed override bool Equals(object obj) => Equals(obj as SuperBase);
                }

                abstract class Base : SuperBase, IEquatable<Base>
                {
                    public abstract bool Equals(Base other);
                    public sealed override bool Equals(SuperBase other) => Equals(other as Base);
                }

                class Derived : Base, IEquatable<Derived>
                {
                    public bool Equals(Derived other) => true;
                    public override bool Equals(Base other) => Equals(other as Derived);
                }
                """;
            await VerifyCS.VerifyAnalyzerAsync(code, TestContext.CancellationToken);
        }

        private static DiagnosticResult GetCSharpResultAt(int line, int column, DiagnosticDescriptor rule, string typeName)
#pragma warning disable RS0030 // Do not use banned APIs
            => VerifyCS.Diagnostic(rule)
                .WithLocation(line, column)
#pragma warning restore RS0030 // Do not use banned APIs
                .WithArguments(typeName);
    }
}
