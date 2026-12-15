// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using Microsoft.CodeAnalysis.Testing;
using VerifyCS = Test.Utilities.CSharpCodeFixVerifier<
    Microsoft.CodeQuality.CSharp.Analyzers.Maintainability.CSharpUseCrossPlatformIntrinsicsAnalyzer,
    Microsoft.CodeQuality.CSharp.Analyzers.Maintainability.CSharpUseCrossPlatformIntrinsicsFixer>;

namespace Microsoft.CodeQuality.Analyzers.Maintainability.UnitTests
{
    using static UseCrossPlatformIntrinsicsAnalyzer;

    public partial class CSharpUseCrossPlatformIntrinsicsTests
    {
        [TestMethod]
        [DataRow("byte", "AdvSimd.Multiply")]
        [DataRow("sbyte", "AdvSimd.Multiply")]
        [DataRow("short", "AdvSimd.Multiply")]
        [DataRow("ushort", "AdvSimd.Multiply")]
        [DataRow("int", "AdvSimd.Multiply")]
        [DataRow("uint", "AdvSimd.Multiply")]
        [DataRow("float", "AdvSimd.Multiply")]
        [DataRow("double", "AdvSimd.MultiplyScalar")]
        public async Task Fixer_opMultiplyArmV64Async(string type, string method)
        {
            // lang=C#-test
            string testCode = $$"""
                using System;
                using System.Runtime.Intrinsics;
                using System.Runtime.Intrinsics.Arm;

                class C
                {
                    Vector64<{{type}}> M(Vector64<{{type}}> x, Vector64<{{type}}> y) => {|#1:{{method}}(x, y)|};
                }
                """;

            // lang=C#-test
            string fixedCode = $$"""
                using System;
                using System.Runtime.Intrinsics;
                using System.Runtime.Intrinsics.Arm;

                class C
                {
                    Vector64<{{type}}> M(Vector64<{{type}}> x, Vector64<{{type}}> y) => x * y;
                }
                """;

            await new VerifyCS.Test
            {
                TestCode = testCode,
                ExpectedDiagnostics = {
                    VerifyCS.Diagnostic(Rules[(int)RuleKind.op_Multiply]).WithLocation(1),
                },
                FixedCode = fixedCode,
                ReferenceAssemblies = ReferenceAssemblies.Net.Net80
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        [DataRow("float", "AdvSimd.MultiplyScalar")]
        public async Task Fixer_opMultiplyArmV64Async_NoReplacement(string type, string method)
        {
            // lang=C#-test
            string testCode = $$"""
                using System;
                using System.Runtime.Intrinsics;
                using System.Runtime.Intrinsics.Arm;

                class C
                {
                    Vector64<{{type}}> M(Vector64<{{type}}> x, Vector64<{{type}}> y) => {{method}}(x, y);
                }
                """;

            // lang=C#-test
            string fixedCode = testCode;

            await new VerifyCS.Test
            {
                TestCode = testCode,
                ExpectedDiagnostics = { },
                FixedCode = fixedCode,
                ReferenceAssemblies = ReferenceAssemblies.Net.Net80
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        [DataRow("byte", "AdvSimd.Multiply")]
        [DataRow("sbyte", "AdvSimd.Multiply")]
        [DataRow("short", "AdvSimd.Multiply")]
        [DataRow("ushort", "AdvSimd.Multiply")]
        [DataRow("int", "AdvSimd.Multiply")]
        [DataRow("uint", "AdvSimd.Multiply")]
        [DataRow("float", "AdvSimd.Multiply")]
        [DataRow("double", "AdvSimd.Arm64.Multiply")]
        public async Task Fixer_opMultiplyArmV128Async(string type, string method)
        {
            // lang=C#-test
            string testCode = $$"""
                using System;
                using System.Runtime.Intrinsics;
                using System.Runtime.Intrinsics.Arm;

                class C
                {
                    Vector128<{{type}}> M(Vector128<{{type}}> x, Vector128<{{type}}> y) => {|#1:{{method}}(x, y)|};
                }
                """;

            // lang=C#-test
            string fixedCode = $$"""
                using System;
                using System.Runtime.Intrinsics;
                using System.Runtime.Intrinsics.Arm;

                class C
                {
                    Vector128<{{type}}> M(Vector128<{{type}}> x, Vector128<{{type}}> y) => x * y;
                }
                """;

            await new VerifyCS.Test
            {
                TestCode = testCode,
                ExpectedDiagnostics = {
                    VerifyCS.Diagnostic(Rules[(int)RuleKind.op_Multiply]).WithLocation(1),
                },
                FixedCode = fixedCode,
                ReferenceAssemblies = ReferenceAssemblies.Net.Net80
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        [DataRow("short", "PackedSimd.Multiply")]
        [DataRow("ushort", "PackedSimd.Multiply")]
        [DataRow("int", "PackedSimd.Multiply")]
        [DataRow("uint", "PackedSimd.Multiply")]
        [DataRow("long", "PackedSimd.Multiply")]
        [DataRow("ulong", "PackedSimd.Multiply")]
        [DataRow("float", "PackedSimd.Multiply")]
        [DataRow("double", "PackedSimd.Multiply")]
        public async Task Fixer_opMultiplyWasmV128Async(string type, string method)
        {
            // lang=C#-test
            string testCode = $$"""
                using System;
                using System.Runtime.Intrinsics;
                using System.Runtime.Intrinsics.Wasm;

                class C
                {
                    Vector128<{{type}}> M(Vector128<{{type}}> x, Vector128<{{type}}> y) => {|#1:{{method}}(x, y)|};
                }
                """;

            // lang=C#-test
            string fixedCode = $$"""
                using System;
                using System.Runtime.Intrinsics;
                using System.Runtime.Intrinsics.Wasm;

                class C
                {
                    Vector128<{{type}}> M(Vector128<{{type}}> x, Vector128<{{type}}> y) => x * y;
                }
                """;

            await new VerifyCS.Test
            {
                TestCode = testCode,
                ExpectedDiagnostics = {
                    VerifyCS.Diagnostic(Rules[(int)RuleKind.op_Multiply]).WithLocation(1),
                },
                FixedCode = fixedCode,
                ReferenceAssemblies = ReferenceAssemblies.Net.Net80
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        [DataRow("short", "Sse2.MultiplyLow")]
        [DataRow("ushort", "Sse2.MultiplyLow")]
        [DataRow("int", "Sse41.MultiplyLow")]
        [DataRow("uint", "Sse41.MultiplyLow")]
        [DataRow("long", "Avx512DQ.VL.MultiplyLow")]
        [DataRow("ulong", "Avx512DQ.VL.MultiplyLow")]
        [DataRow("float", "Sse.Multiply")]
        [DataRow("double", "Sse2.Multiply")]
        public async Task Fixer_opMultiplyx86V128Async(string type, string method)
        {
            // lang=C#-test
            string testCode = $$"""
                using System;
                using System.Runtime.Intrinsics;
                using System.Runtime.Intrinsics.X86;

                class C
                {
                    Vector128<{{type}}> M(Vector128<{{type}}> x, Vector128<{{type}}> y) => {|#1:{{method}}(x, y)|};
                }
                """;

            // lang=C#-test
            string fixedCode = $$"""
                using System;
                using System.Runtime.Intrinsics;
                using System.Runtime.Intrinsics.X86;

                class C
                {
                    Vector128<{{type}}> M(Vector128<{{type}}> x, Vector128<{{type}}> y) => x * y;
                }
                """;

            await new VerifyCS.Test
            {
                TestCode = testCode,
                ExpectedDiagnostics = {
                    VerifyCS.Diagnostic(Rules[(int)RuleKind.op_Multiply]).WithLocation(1),
                },
                FixedCode = fixedCode,
                ReferenceAssemblies = ReferenceAssemblies.Net.Net80
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        [DataRow("int", "long", "Sse41.Multiply")]
        [DataRow("uint", "ulong", "Sse2.Multiply")]
        public async Task Fixer_opMultiplyx86V128Async_NoReplacement(string type, string retType, string method)
        {
            // lang=C#-test
            string testCode = $$"""
                using System;
                using System.Runtime.Intrinsics;
                using System.Runtime.Intrinsics.X86;

                class C
                {
                    Vector128<{{retType}}> M(Vector128<{{type}}> x, Vector128<{{type}}> y) => {{method}}(x, y);
                }
                """;

            // lang=C#-test
            string fixedCode = testCode;

            await new VerifyCS.Test
            {
                TestCode = testCode,
                ExpectedDiagnostics = { },
                FixedCode = fixedCode,
                ReferenceAssemblies = ReferenceAssemblies.Net.Net80
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        [DataRow("short", "Avx2.MultiplyLow")]
        [DataRow("ushort", "Avx2.MultiplyLow")]
        [DataRow("int", "Avx2.MultiplyLow")]
        [DataRow("uint", "Avx2.MultiplyLow")]
        [DataRow("long", "Avx512DQ.VL.MultiplyLow")]
        [DataRow("ulong", "Avx512DQ.VL.MultiplyLow")]
        [DataRow("float", "Avx.Multiply")]
        [DataRow("double", "Avx.Multiply")]
        public async Task Fixer_opMultiplyx86V256Async(string type, string method)
        {
            // lang=C#-test
            string testCode = $$"""
                using System;
                using System.Runtime.Intrinsics;
                using System.Runtime.Intrinsics.X86;

                class C
                {
                    Vector256<{{type}}> M(Vector256<{{type}}> x, Vector256<{{type}}> y) => {|#1:{{method}}(x, y)|};
                }
                """;

            // lang=C#-test
            string fixedCode = $$"""
                using System;
                using System.Runtime.Intrinsics;
                using System.Runtime.Intrinsics.X86;

                class C
                {
                    Vector256<{{type}}> M(Vector256<{{type}}> x, Vector256<{{type}}> y) => x * y;
                }
                """;

            await new VerifyCS.Test
            {
                TestCode = testCode,
                ExpectedDiagnostics = {
                    VerifyCS.Diagnostic(Rules[(int)RuleKind.op_Multiply]).WithLocation(1),
                },
                FixedCode = fixedCode,
                ReferenceAssemblies = ReferenceAssemblies.Net.Net80
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        [DataRow("int", "long", "Avx2.Multiply")]
        [DataRow("uint", "ulong", "Avx2.Multiply")]
        public async Task Fixer_opMultiplyx86V256Async_NoReplacement(string type, string retType, string method)
        {
            // lang=C#-test
            string testCode = $$"""
                using System;
                using System.Runtime.Intrinsics;
                using System.Runtime.Intrinsics.X86;

                class C
                {
                    Vector256<{{retType}}> M(Vector256<{{type}}> x, Vector256<{{type}}> y) => {{method}}(x, y);
                }
                """;

            // lang=C#-test
            string fixedCode = testCode;

            await new VerifyCS.Test
            {
                TestCode = testCode,
                ExpectedDiagnostics = { },
                FixedCode = fixedCode,
                ReferenceAssemblies = ReferenceAssemblies.Net.Net80
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        [DataRow("short", "Avx512BW.MultiplyLow")]
        [DataRow("ushort", "Avx512BW.MultiplyLow")]
        [DataRow("int", "Avx512F.MultiplyLow")]
        [DataRow("uint", "Avx512F.MultiplyLow")]
        [DataRow("long", "Avx512DQ.MultiplyLow")]
        [DataRow("ulong", "Avx512DQ.MultiplyLow")]
        [DataRow("float", "Avx512F.Multiply")]
        [DataRow("double", "Avx512F.Multiply")]
        public async Task Fixer_opMultiplyx86V512Async(string type, string method)
        {
            // lang=C#-test
            string testCode = $$"""
                using System;
                using System.Runtime.Intrinsics;
                using System.Runtime.Intrinsics.X86;

                class C
                {
                    Vector512<{{type}}> M(Vector512<{{type}}> x, Vector512<{{type}}> y) => {|#1:{{method}}(x, y)|};
                }
                """;

            // lang=C#-test
            string fixedCode = $$"""
                using System;
                using System.Runtime.Intrinsics;
                using System.Runtime.Intrinsics.X86;

                class C
                {
                    Vector512<{{type}}> M(Vector512<{{type}}> x, Vector512<{{type}}> y) => x * y;
                }
                """;

            await new VerifyCS.Test
            {
                TestCode = testCode,
                ExpectedDiagnostics = {
                    VerifyCS.Diagnostic(Rules[(int)RuleKind.op_Multiply]).WithLocation(1),
                },
                FixedCode = fixedCode,
                ReferenceAssemblies = ReferenceAssemblies.Net.Net80
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        [DataRow("int", "long", "Avx512F.Multiply")]
        [DataRow("uint", "ulong", "Avx512F.Multiply")]
        public async Task Fixer_opMultiplyx86V512Async_NoReplacement(string type, string retType, string method)
        {
            // lang=C#-test
            string testCode = $$"""
                using System;
                using System.Runtime.Intrinsics;
                using System.Runtime.Intrinsics.X86;

                class C
                {
                    Vector512<{{retType}}> M(Vector512<{{type}}> x, Vector512<{{type}}> y) => {{method}}(x, y);
                }
                """;

            // lang=C#-test
            string fixedCode = testCode;

            await new VerifyCS.Test
            {
                TestCode = testCode,
                ExpectedDiagnostics = { },
                FixedCode = fixedCode,
                ReferenceAssemblies = ReferenceAssemblies.Net.Net80
            }.RunAsync(TestContext.CancellationToken);
        }
    }
}
