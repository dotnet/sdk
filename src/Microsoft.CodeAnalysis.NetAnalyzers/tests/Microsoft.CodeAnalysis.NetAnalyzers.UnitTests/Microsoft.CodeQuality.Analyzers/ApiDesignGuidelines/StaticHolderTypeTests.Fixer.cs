// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using VerifyCS = Test.Utilities.CSharpCodeFixVerifier<
    Microsoft.CodeQuality.Analyzers.ApiDesignGuidelines.StaticHolderTypesAnalyzer,
    Microsoft.CodeQuality.CSharp.Analyzers.ApiDesignGuidelines.CSharpStaticHolderTypesFixer>;

namespace Microsoft.CodeQuality.Analyzers.ApiDesignGuidelines.UnitTests
{
    [TestClass]
    public class StaticHolderTypeFixerTests
    {
        public TestContext TestContext { get; set; }

        [TestMethod]
        public async Task CA1052FixesNonStaticClassWithOnlyStaticDeclaredMembersCSharpAsync()
        {
            const string Code = """
                public class [|C|]
                {
                    public static void SomeMethod() { }
                }
                """;

            const string FixedCode = """
                public static class C
                {
                    public static void SomeMethod() { }
                }
                """;

            await VerifyCS.VerifyCodeFixAsync(Code, FixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA1052FixesNonStaticClassWithPublicDefaultConstructorAndStaticMethodCSharpAsync()
        {
            const string Code = """
                public class [|C|]
                {
                    public C() { }
                    public static void SomeMethod() { }
                }
                """;

            const string FixedCode = """
                public static class C
                {
                    public static void SomeMethod() { }
                }
                """;

            await VerifyCS.VerifyCodeFixAsync(Code, FixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA1052FixesNonStaticClassWithProtectedDefaultConstructorAndStaticMethodCSharpAsync()
        {
            const string Code = """
                public class [|C|]
                {
                    protected C() { }
                    public static void SomeMethod() { }
                }
                """;

            const string FixedCode = """
                public static class C
                {
                    public static void SomeMethod() { }
                }
                """;

            await VerifyCS.VerifyCodeFixAsync(Code, FixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA1052FixesNonStaticClassWithPrivateDefaultConstructorAndStaticMethodCSharpAsync()
        {
            const string Code = """
                public class [|C|]
                {
                    private C() { }
                    public static void SomeMethod() { }
                }
                """;

            const string FixedCode = """
                public static class C
                {
                    public static void SomeMethod() { }
                }
                """;

            await VerifyCS.VerifyCodeFixAsync(Code, FixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA1052FixesNestedPublicNonStaticClassWithPublicDefaultConstructorAndStaticMethodCSharpAsync()
        {
            const string Code = """
                public class C
                {
                    public void Moo() { }

                    public class [|CInner|]
                    {
                        public CInner() { }
                        public static void SomeMethod() { }
                    }
                }
                """;

            const string FixedCode = """
                public class C
                {
                    public void Moo() { }

                    public static class CInner
                    {
                        public static void SomeMethod() { }
                    }
                }
                """;

            await VerifyCS.VerifyCodeFixAsync(Code, FixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA1052FixesNestedPublicClassInOtherwiseEmptyNonStaticClassCSharpAsync()
        {
            const string Code = """
                public class [|C|]
                {
                    public class CInner
                    {
                    }
                }
                """;

            const string FixedCode = """
                public static class C
                {
                    public class CInner
                    {
                    }
                }
                """;

            await VerifyCS.VerifyCodeFixAsync(Code, FixedCode, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA1052FixesNestedStaticHolderTypesInOnePassCSharpAsync()
        {
            const string Code = """
                public class [|C|]
                {
                    public static void SomeMethod() { }

                    public class [|D|]
                    {
                        public static void SomeOtherMethod() { }
                    }
                }
                """;

            const string FixedCode = """
                public static class C
                {
                    public static void SomeMethod() { }

                    public static class D
                    {
                        public static void SomeOtherMethod() { }
                    }
                }
                """;

            await VerifyCS.VerifyCodeFixAsync(Code, FixedCode, TestContext.CancellationToken);
        }
    }
}
