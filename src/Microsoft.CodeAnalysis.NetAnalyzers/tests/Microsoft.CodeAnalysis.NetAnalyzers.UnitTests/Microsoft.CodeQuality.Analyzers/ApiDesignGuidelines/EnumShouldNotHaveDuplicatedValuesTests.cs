// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using Microsoft.CodeAnalysis.Testing;
using Microsoft.CodeQuality.Analyzers.ApiDesignGuidelines;
using VerifyCS = Test.Utilities.CSharpCodeFixVerifier<
    Microsoft.CodeQuality.Analyzers.ApiDesignGuidelines.EnumShouldNotHaveDuplicatedValues,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;
using VerifyVB = Test.Utilities.VisualBasicCodeFixVerifier<
    Microsoft.CodeQuality.Analyzers.ApiDesignGuidelines.EnumShouldNotHaveDuplicatedValues,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;

namespace Microsoft.CodeQuality.Analyzers.UnitTests.ApiDesignGuidelines
{
    [TestClass]
    public class EnumShouldNotHaveDuplicatedValuesTests
    {
        public TestContext TestContext { get; set; }

        [TestMethod]
        public async Task EnumNoDuplication_NoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                public enum MyEnum
                {
                    Value1 = 1,
                    Value2 = 2,
                }
                """, TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                Public Enum MyEnum
                    Value1 = 1
                    Value2 = 2
                End Enum
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task EnumExplicitDuplication_DiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                public enum MyEnum
                {
                    Value1 = 1,
                    Value2 = 1,
                }
                """, TestContext.CancellationToken,
                GetCSharpResultAt(5, 5, "Value2", "1", "Value1"));

            await VerifyVB.VerifyAnalyzerAsync("""

                Public Enum MyEnum
                    Value1 = 1
                    Value2 = 1
                End Enum
                """, TestContext.CancellationToken,
                GetBasicResultAt(4, 5, "Value2", "1", "Value1"));
        }

        [TestMethod]
        public async Task AllEnumTypesExplicitDuplication_DiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                public enum MyByteEnum : byte
                {
                    Value1 = 1,
                    Value2 = 1,
                }

                public enum MySByteEnum : sbyte
                {
                    Value1 = 1,
                    Value2 = 1,
                }

                public enum MyShortEnum : short
                {
                    Value1 = 1,
                    Value2 = 1,
                }

                public enum MyUShortEnum : ushort
                {
                    Value1 = 1,
                    Value2 = 1,
                }

                public enum MyIntEnum : int
                {
                    Value1 = 1,
                    Value2 = 1,
                }

                public enum MyUIntEnum : uint
                {
                    Value1 = 1,
                    Value2 = 1,
                }

                public enum MyLongEnum : long
                {
                    Value1 = 1,
                    Value2 = 1,
                }

                public enum MyULongEnum : ulong
                {
                    Value1 = 1,
                    Value2 = 1,
                }
                """, TestContext.CancellationToken,
                GetCSharpResultAt(5, 5, "Value2", "1", "Value1"),
                GetCSharpResultAt(11, 5, "Value2", "1", "Value1"),
                GetCSharpResultAt(17, 5, "Value2", "1", "Value1"),
                GetCSharpResultAt(23, 5, "Value2", "1", "Value1"),
                GetCSharpResultAt(29, 5, "Value2", "1", "Value1"),
                GetCSharpResultAt(35, 5, "Value2", "1", "Value1"),
                GetCSharpResultAt(41, 5, "Value2", "1", "Value1"),
                GetCSharpResultAt(47, 5, "Value2", "1", "Value1"));

            await VerifyVB.VerifyAnalyzerAsync("""

                Public Enum MyByteEnum As Byte
                    Value1 = 1
                    Value2 = 1
                End Enum

                Public Enum MySByteEnum As SByte
                    Value1 = 1
                    Value2 = 1
                End Enum

                Public Enum MyShortEnum As Short
                    Value1 = 1
                    Value2 = 1
                End Enum

                Public Enum MyUShortEnum As UShort
                    Value1 = 1
                    Value2 = 1
                End Enum

                Public Enum MyIntEnum As Integer
                    Value1 = 1
                    Value2 = 1
                End Enum

                Public Enum MyUIntEnum As UInteger
                    Value1 = 1
                    Value2 = 1
                End Enum

                Public Enum MyLongEnum As Long
                    Value1 = 1
                    Value2 = 1
                End Enum

                Public Enum MyULongEnum As ULong
                    Value1 = 1
                    Value2 = 1
                End Enum

                """, TestContext.CancellationToken,
                GetBasicResultAt(4, 5, "Value2", "1", "Value1"),
                GetBasicResultAt(9, 5, "Value2", "1", "Value1"),
                GetBasicResultAt(14, 5, "Value2", "1", "Value1"),
                GetBasicResultAt(19, 5, "Value2", "1", "Value1"),
                GetBasicResultAt(24, 5, "Value2", "1", "Value1"),
                GetBasicResultAt(29, 5, "Value2", "1", "Value1"),
                GetBasicResultAt(34, 5, "Value2", "1", "Value1"),
                GetBasicResultAt(39, 5, "Value2", "1", "Value1"));
        }

        [TestMethod]
        public async Task EnumExplicitBitwiseShiftDuplication_DiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                public enum MyEnum
                {
                    None = 0x0,
                    Value1 = 0x1,
                    Value2 = 0x1,
                    Value3 = 0x4,
                }
                """, TestContext.CancellationToken,
                GetCSharpResultAt(6, 5, "Value2", "1", "Value1"));

            await VerifyVB.VerifyAnalyzerAsync("""

                Public Enum MyEnum
                    None = &H0
                    Value1 = &H1
                    Value2 = &H1
                    Value3 = &H4
                End Enum
                """, TestContext.CancellationToken,
                GetBasicResultAt(5, 5, "Value2", "1", "Value1"));
        }

        [TestMethod]
        public async Task EnumExplicitDuplicationNotConsecutive_DiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                public enum MyEnum
                {
                    Value1 = 1,
                    Value2 = 2,
                    Value3 = 1,
                }
                """, TestContext.CancellationToken,
                GetCSharpResultAt(6, 5, "Value3", "1", "Value1"));

            await VerifyVB.VerifyAnalyzerAsync("""

                Public Enum MyEnum
                    Value1 = 1
                    Value2 = 2
                    Value3 = 1
                End Enum
                """, TestContext.CancellationToken,
                GetBasicResultAt(5, 5, "Value3", "1", "Value1"));
        }

        [TestMethod]
        public async Task EnumExplicitDuplicationMultiple_DiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                public enum MyEnum
                {
                    Value1 = 1,
                    Value2 = 1,
                    Value3 = 1,
                }
                """, TestContext.CancellationToken,
                GetCSharpResultAt(5, 5, "Value2", "1", "Value1"),
                GetCSharpResultAt(6, 5, "Value3", "1", "Value1"));

            await VerifyVB.VerifyAnalyzerAsync("""

                Public Enum MyEnum
                    Value1 = 1
                    Value2 = 1
                    Value3 = 1
                End Enum
                """, TestContext.CancellationToken,
                GetBasicResultAt(4, 5, "Value2", "1", "Value1"),
                GetBasicResultAt(5, 5, "Value3", "1", "Value1"));
        }

        [TestMethod]
        public async Task EnumImplicitDuplication_01_DiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                public enum MyEnum
                {
                    Value1 = 1,
                    Value2,
                    Value3 = 2,
                }
                """, TestContext.CancellationToken,
                GetCSharpResultAt(6, 5, "Value3", "2", "Value2"));

            await VerifyVB.VerifyAnalyzerAsync("""

                Public Enum MyEnum
                    Value1 = 1
                    Value2
                    Value3 = 2
                End Enum
                """, TestContext.CancellationToken,
                GetBasicResultAt(5, 5, "Value3", "2", "Value2"));
        }

        [TestMethod]
        public async Task EnumImplicitDuplication_02_DiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                public enum MyEnum
                {
                    Value1 = 2,
                    Value2 = 1,
                    Value3,
                }
                """, TestContext.CancellationToken,
                GetCSharpResultAt(6, 5, "Value3", "2", "Value1"));

            await VerifyVB.VerifyAnalyzerAsync("""

                Public Enum MyEnum
                    Value1 = 2
                    Value2 = 1
                    Value3
                End Enum
                """, TestContext.CancellationToken,
                GetBasicResultAt(5, 5, "Value3", "2", "Value1"));
        }

        [TestMethod]
        public async Task EnumNestedValueReference_DiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                public enum MyEnum
                {
                    Value1 = 1,
                    Value2 = ~~Value1,
                }
                """, TestContext.CancellationToken,
                GetCSharpResultAt(5, 5, "Value2", "1", "Value1"));

            await VerifyVB.VerifyAnalyzerAsync("""

                Public Enum MyEnum
                    Value1 = 1
                    Value2 = Not Not Value1
                End Enum
                """, TestContext.CancellationToken,
                GetBasicResultAt(4, 5, "Value2", "1", "Value1"));
        }

        [TestMethod]
        public async Task EnumValueReference_NoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                public enum MyEnum
                {
                    Value1 = 1,
                    Value2 = 2,
                    Value3 = Value1,
                }
                """, TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                Public Enum MyEnum
                    Value1 = 1
                    Value2 = 2
                    Value3 = Value1
                End Enum
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task EnumValueReferenceExplicitDuplicateMember_DiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                public enum MyEnum
                {
                    Value1 = 1,
                    Value2 = Value1,
                    Value3 = Value2,
                }
                """, TestContext.CancellationToken,
                GetCSharpResultAt(6, 5, "Value3", "1", "Value1"));

            await VerifyVB.VerifyAnalyzerAsync("""

                Public Enum MyEnum
                    Value1 = 1
                    Value2 = Value1
                    Value3 = Value2
                End Enum
                """, TestContext.CancellationToken,
                GetCSharpResultAt(5, 5, "Value3", "1", "Value1"));
        }

        [TestMethod]
        public async Task EnumDuplicatedBitwiseValueReference_DiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                public enum MyEnum
                {
                    Value1 = 1,
                    Value2 = 2,
                    Value3 = Value1 | Value1,
                }
                """, TestContext.CancellationToken,
                GetCSharpResultAt(6, 5, "Value3", "1", "Value1"),
                GetCSharpBitwiseResultAt(6, 23, "Value1"));

            await VerifyVB.VerifyAnalyzerAsync("""

                Public Enum MyEnum
                    Value1 = 1
                    Value2 = 2
                    Value3 = Value1 Or Value1
                End Enum
                """, TestContext.CancellationToken,
                GetBasicResultAt(5, 5, "Value3", "1", "Value1"),
                GetBasicBitwiseResultAt(5, 24, "Value1"));
        }

        [TestMethod]
        public async Task EnumDuplicatedBitwiseValueReferenceComplex_DiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                public enum MyEnum
                {
                    Value1 = 1,
                    Value2 = 2,
                    Value3 = 3,
                    Value4 = Value1 | Value2 | Value1,
                }
                """, TestContext.CancellationToken,
                GetCSharpResultAt(7, 5, "Value4", "3", "Value3"),
                GetCSharpBitwiseResultAt(7, 32, "Value1"));

            await VerifyVB.VerifyAnalyzerAsync("""

                Public Enum MyEnum
                    Value1 = 1
                    Value2 = 2
                    Value3 = 3
                    Value4 = Value1 Or Value2 Or Value1
                End Enum
                """, TestContext.CancellationToken,
                GetBasicResultAt(6, 5, "Value4", "3", "Value3"),
                GetBasicBitwiseResultAt(6, 34, "Value1"));
        }

        [TestMethod]
        public async Task EnumBitwiseDuplicatedValue_NoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                public enum MyEnum
                {
                    None = 0,
                    Flag1 = 1 << 0,
                    Flag2 = 1 << 1,
                    AlsoNone = None,
                    Flag1AndNone = Flag1 | None,
                    Flag1AndAlsoNone = Flag1 | AlsoNone
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(8, 5, "Flag1AndNone", "1", "Flag1"),
            GetCSharpResultAt(9, 5, "Flag1AndAlsoNone", "1", "Flag1"));

            await VerifyVB.VerifyAnalyzerAsync("""

                Public Enum MyEnum
                    None = 0
                    Flag1 = 1 << 0
                    Flag2 = 1 << 1
                    AlsoNone = None
                    Flag1AndNone = Flag1 Or None
                    Flag1AndAlsoNone = Flag1 Or AlsoNone
                End Enum
                """, TestContext.CancellationToken,
            GetBasicResultAt(7, 5, "Flag1AndNone", "1", "Flag1"),
            GetBasicResultAt(8, 5, "Flag1AndAlsoNone", "1", "Flag1"));
        }

        [TestMethod]
        public async Task EnumDuplicatedBitwiseValueReferenceAndValue_DiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                public enum MyEnum
                {
                    Value1 = 1,
                    Value2 = 2,
                    Value3 = Value1 | 1,
                }
                """, TestContext.CancellationToken,
                GetCSharpResultAt(6, 5, "Value3", "1", "Value1"));

            await VerifyVB.VerifyAnalyzerAsync("""

                Public Enum MyEnum
                    Value1 = 1
                    Value2 = 2
                    Value3 = Value1 Or 1
                End Enum
                """, TestContext.CancellationToken,
                GetBasicResultAt(5, 5, "Value3", "1", "Value1"));
        }

        [TestMethod]
        public async Task EnumDuplicatedValueMaths_DiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                public enum MyEnum
                {
                    Value1 = 1,
                    Value2 = 2 - 1,
                    Value3 = Value1 * Value2,
                }
                """, TestContext.CancellationToken,
                GetCSharpResultAt(5, 5, "Value2", "1", "Value1"),
                GetCSharpResultAt(6, 5, "Value3", "1", "Value1"));

            await VerifyVB.VerifyAnalyzerAsync("""

                Public Enum MyEnum
                    Value1 = 1
                    Value2 = 2 - 1
                    Value3 = Value1 * Value2
                End Enum
                """, TestContext.CancellationToken,
                GetBasicResultAt(4, 5, "Value2", "1", "Value1"),
                GetBasicResultAt(5, 5, "Value3", "1", "Value1"));
        }

        [TestMethod]
        public async Task EnumValueMaths_NoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                public enum MyEnum
                {
                    Value1 = 1,
                    Value2 = 1 + 1,
                    Value3 = (Value1 + 1) * Value2,
                }
                """, TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                Public Enum MyEnum
                    Value1 = 1
                    Value2 = 1 + 1
                    Value3 = (Value1 + 1) * Value2
                End Enum
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task EnumComplexBitwiseParts_NoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                public enum MyEnum
                {
                    Value1 = 1,
                    Value2 = 2,
                    Value3 = (Value1 + Value2) | (Value1 + Value2),
                }
                """, TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                Public Enum MyEnum
                    Value1 = 1
                    Value2 = 2
                    Value3 = (Value1 + Value2) Or (Value1 + Value2)
                End Enum
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task EnumBitwisePartsInAddition_NoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                public enum MyEnum
                {
                    Value1 = 1,
                    Value2 = 2,
                    Value3 = (Value1 | Value2) + (Value1 | Value2),
                }
                """, TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                Public Enum MyEnum
                    Value1 = 1
                    Value2 = 2
                    Value3 = (Value1 Or Value2) + (Value1 Or Value2)
                End Enum
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task EnumMemberReferencesAnotherEnumAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                public enum MyEnum1
                {
                    Value1 = 1,
                    Value2 = 2
                }

                public enum MyEnum2
                {
                    Value1 = 1,
                    Value2 = MyEnum1.Value1
                }
                """, TestContext.CancellationToken,
                GetCSharpResultAt(11, 5, "Value2", "1", "Value1"));

            await VerifyVB.VerifyAnalyzerAsync("""

                Public Enum MyEnum1
                    Value1 = 1
                    Value2 = 2
                End Enum

                Public Enum MyEnum2
                    Value1 = 1
                    Value2 = MyEnum1.Value1
                End Enum
                """, TestContext.CancellationToken,
                GetBasicResultAt(9, 5, "Value2", "1", "Value1"));
        }

        [TestMethod]
        public async Task EnumMemberBadConstantValue_NoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                public class C
                {
                    public static int I = 1;
                }

                public enum MyEnum
                {
                    Value1 = {|CS0133:C.I|}
                }
                """, TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                Public Module M
                    Public I As Integer = 1
                End Module

                Public Enum MyEnum
                    Value1 = {|BC30059:M.I|}
                End Enum
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task EnumMemberNullConstantValue_NoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                public enum MyEnum
                {
                    Value1 = {|CS0037:null|}
                }
                """, TestContext.CancellationToken);

            await VerifyVB.VerifyAnalyzerAsync("""
                Public Enum MyEnum
                    Value1 = Nothing
                End Enum
                """, TestContext.CancellationToken);
        }

        private static DiagnosticResult GetCSharpResultAt(int line, int column, string fieldName, string constantValue, string duplicatedFieldName) =>
#pragma warning disable RS0030 // Do not use banned APIs
            VerifyCS.Diagnostic(EnumShouldNotHaveDuplicatedValues.RuleDuplicatedValue)
                .WithLocation(line, column)
#pragma warning restore RS0030 // Do not use banned APIs
                .WithArguments(fieldName, constantValue, duplicatedFieldName);

        private static DiagnosticResult GetCSharpBitwiseResultAt(int line, int column, string duplicatedFieldName) =>
#pragma warning disable RS0030 // Do not use banned APIs
            VerifyCS.Diagnostic(EnumShouldNotHaveDuplicatedValues.RuleDuplicatedBitwiseValuePart)
                .WithLocation(line, column)
#pragma warning restore RS0030 // Do not use banned APIs
                .WithArguments(duplicatedFieldName);

        private static DiagnosticResult GetBasicResultAt(int line, int column, string fieldName, string constantValue, string duplicatedFieldName) =>
#pragma warning disable RS0030 // Do not use banned APIs
            VerifyVB.Diagnostic(EnumShouldNotHaveDuplicatedValues.RuleDuplicatedValue)
                .WithLocation(line, column)
#pragma warning restore RS0030 // Do not use banned APIs
                .WithArguments(fieldName, constantValue, duplicatedFieldName);

        private static DiagnosticResult GetBasicBitwiseResultAt(int line, int column, string duplicatedFieldName) =>
#pragma warning disable RS0030 // Do not use banned APIs
            VerifyVB.Diagnostic(EnumShouldNotHaveDuplicatedValues.RuleDuplicatedBitwiseValuePart)
                .WithLocation(line, column)
#pragma warning restore RS0030 // Do not use banned APIs
                .WithArguments(duplicatedFieldName);
    }
}
