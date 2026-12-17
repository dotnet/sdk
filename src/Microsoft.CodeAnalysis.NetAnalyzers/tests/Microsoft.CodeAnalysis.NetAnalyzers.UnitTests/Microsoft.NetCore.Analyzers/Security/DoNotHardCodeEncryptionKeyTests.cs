// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Testing;
using Test.Utilities;
using VerifyCS = Test.Utilities.CSharpSecurityCodeFixVerifier<Microsoft.NetCore.Analyzers.Security.DoNotHardCodeEncryptionKey, Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;

namespace Microsoft.NetCore.Analyzers.Security.UnitTests
{
    [TestClass]
    public class DoNotHardCodeEncryptionKeyTests : TaintedDataAnalyzerTestBase<DoNotHardCodeEncryptionKey, DoNotHardCodeEncryptionKey>
    {

        protected override DiagnosticDescriptor Rule => DoNotHardCodeEncryptionKey.Rule;

        [TestMethod]
        public async Task ConstantSeedXorshiftWithReachableSinkAsync()
        {
            var test = new VerifyCS.Test
            {
                TestCode = XorshiftGeneratorWithSink("algorithm.Key = bytes;"),
                LanguageVersion = Microsoft.CodeAnalysis.CSharp.LanguageVersion.CSharp8,
            };
            await VerifyCS.RunTestAsync(test, TestContext.CancellationToken);
        }

        [TestMethod]
        [DataRow(0)]
        [DataRow(8)]
        public Task IndexedWritesPastLiteralBoundCSharp_NoDiagnosticAsync(int keyIndex)
            => VerifyCS.VerifyAnalyzerAsync(CreateIndexedSourceCSharp(keyIndex, markDiagnostic: false), TestContext.CancellationToken);

        [TestMethod]
        public Task LatestIndexedWritePastLiteralBoundCSharp_DiagnosticAsync()
            => VerifyCS.VerifyAnalyzerAsync(CreateIndexedSourceCSharp(15, markDiagnostic: true), TestContext.CancellationToken,
                new DiagnosticResult(Rule).WithLocation(0).WithLocation(1).WithArguments(
                    "byte[] SymmetricAlgorithm.Key", "void TestClass.Method(int index)",
                    "byte[] Convert.FromBase64String(string s)", "void TestClass.Method(int index)"));

        [TestMethod]
        [DataRow(0)]
        [DataRow(8)]
        public Task IndexedWritesPastLiteralBoundVisualBasic_NoDiagnosticAsync(int keyIndex)
            => VerifyVisualBasicWithDependenciesAsync(CreateIndexedSourceVisualBasic(keyIndex, markDiagnostic: false));

        [TestMethod]
        public Task LatestIndexedWritePastLiteralBoundVisualBasic_DiagnosticAsync()
            => VerifyVisualBasicWithDependenciesAsync(CreateIndexedSourceVisualBasic(15, markDiagnostic: true),
                new DiagnosticResult(Rule).WithLocation(0).WithLocation(1).WithArguments(
                    "Property SymmetricAlgorithm.Key As Byte()", "Sub TestClass.Method(index As Integer)",
                    "Function Convert.FromBase64String(s As String) As Byte()", "Sub TestClass.Method(index As Integer)"));

        private static string CreateIndexedSourceCSharp(int keyIndex, bool markDiagnostic)
        {
            var statements = string.Join("\n", Enumerable.Range(0, 16).Select(index =>
                $"values[index] = \"{GetIndexedLiteral(index, keyIndex)}\";"));
            var target = markDiagnostic ? "{|#0:algorithm.Key|}" : "algorithm.Key";
            var source = markDiagnostic ? "{|#1:Convert.FromBase64String(values[0])|}" : "Convert.FromBase64String(values[0])";
            return $$"""
                using System;
                using System.Security.Cryptography;

                class TestClass
                {
                    public void Method(int index)
                    {
                        var values = new string[4];
                        values[0] = "AQID";
                        values[1] = "AQID";
                        values[2] = "AQID";
                        values[3] = "AQID";
                        {{statements}}
                        var algorithm = Aes.Create();
                        {{target}} = {{source}};
                    }
                }
                """;
        }

        private static string CreateIndexedSourceVisualBasic(int keyIndex, bool markDiagnostic)
        {
            var statements = string.Join("\n", Enumerable.Range(0, 16).Select(index =>
                $"values(index) = \"{GetIndexedLiteral(index, keyIndex)}\""));
            var target = markDiagnostic ? "{|#0:algorithm.Key|}" : "algorithm.Key";
            var source = markDiagnostic ? "{|#1:Convert.FromBase64String(values(0))|}" : "Convert.FromBase64String(values(0))";
            return $$"""
                Imports System
                Imports System.Security.Cryptography

                Public Class TestClass
                    Public Sub Method(index As Integer)
                        Dim values(3) As String
                        values(0) = "AQID"
                        values(1) = "AQID"
                        values(2) = "AQID"
                        values(3) = "AQID"
                        {{statements}}
                        Dim algorithm = Aes.Create()
                        {{target}} = {{source}}
                    End Sub
                End Class
                """;
        }

        private static string GetIndexedLiteral(int index, int keyIndex)
            => index == keyIndex ? new string('A', 32) : Convert.ToBase64String(new byte[] { (byte)index, 2, 3 });

        [TestMethod]
        public async Task LiteralSourceOnInfeasibleBranch_CSharp_NoDiagnosticAsync()
        {
            var counts = await GetCSharpFlowCountsAsync("""
                using System.Security.Cryptography;

                class TestClass
                {
                    void Method(byte[] key, SymmetricAlgorithm algorithm)
                    {
                        int mode = 0;
                        if (mode == 1)
                        {
                            key = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 };
                        }

                        algorithm.Key = key;
                    }
                }
                """);
            Assert.IsGreaterThan(0, counts.DataflowCount);
            Assert.IsGreaterThan(0, counts.ValueContentCount);
        }

        [TestMethod]
        public async Task LiteralSourceInNonconstantCatchFilter_RunsValueContentAnalysis_CSharpAsync()
        {
            var counts = await GetCSharpFlowCountsAsync("""
                using System;
                using System.Security.Cryptography;

                class TestClass
                {
                    void Method(byte[] key, SymmetricAlgorithm algorithm, int mode)
                    {
                        try
                        {
                            algorithm.GetHashCode();
                        }
                        catch (Exception) when (mode == 1)
                        {
                            key = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 };
                        }
                        catch (Exception)
                        {
                        }

                        algorithm.Key = key;
                    }
                }
                """,
                false,
                GetCSharpResultAt(20, 9, 14, 19, "byte[] SymmetricAlgorithm.Key", "void TestClass.Method(byte[] key, SymmetricAlgorithm algorithm, int mode)", "byte[]", "void TestClass.Method(byte[] key, SymmetricAlgorithm algorithm, int mode)"));
            Assert.IsGreaterThan(0, counts.DataflowCount);
            Assert.IsGreaterThan(0, counts.ValueContentCount);
        }

        [TestMethod]
        public async Task LiteralSourceInInfeasibleCatchFilter_CSharp_NoDiagnosticAsync()
        {
            var counts = await GetCSharpFlowCountsAsync("""
                using System;
                using System.Security.Cryptography;

                class TestClass
                {
                    void Method(byte[] key, SymmetricAlgorithm algorithm)
                    {
                        int mode = 0;
                        try
                        {
                            algorithm.GetHashCode();
                        }
                        catch (Exception) when (mode == 1)
                        {
                            key = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 };
                        }

                        algorithm.Key = key;
                    }
                }
                """);
            Assert.IsGreaterThan(0, counts.DataflowCount);
            Assert.IsGreaterThan(0, counts.ValueContentCount);
        }

        [TestMethod]
        public async Task LiteralSourceInInfeasibleCatchFilter_VB_NoDiagnosticAsync()
        {
            await VerifyVisualBasicWithDependenciesAsync("""
                Imports System
                Imports System.Security.Cryptography

                Public Class TestClass
                    Public Sub Method(key As Byte(), algorithm As SymmetricAlgorithm)
                        Dim mode = 0
                        Try
                            algorithm.GetHashCode()
                        Catch ex As Exception When mode = 1
                            key = New Byte() {1, 2, 3, 4, 5, 6, 7, 8}
                        End Try

                        algorithm.Key = key
                    End Sub
                End Class
                """);
        }

        [TestMethod]
        public async Task LiteralSourceOnInfeasibleBranch_VB_NoDiagnosticAsync()
        {
            await VerifyVisualBasicWithDependenciesAsync("""
                Imports System.Security.Cryptography

                Public Class TestClass
                    Public Sub Method(key As Byte(), algorithm As SymmetricAlgorithm)
                        Dim mode = 0
                        If mode = 1 Then
                            key = New Byte() {1, 2, 3, 4, 5, 6, 7, 8}
                        End If

                        algorithm.Key = key
                    End Sub
                End Class
                """);
        }

        protected override IEnumerable<string> AdditionalCSharpSources => new string[] { readOnlySpanAndAesGcmAndAesCcmCSharpSourceCode };

        [TestMethod]
        public async Task RepeatedByteArraySourcesWithoutReachableSinkAsync()
        {
            Assert.AreEqual(0, await GetCSharpDataflowCountAsync(RepeatedByteArraySourcesWithoutReachableSink()));
        }

        [TestMethod]
        public async Task AttributeAndMethodBodySourcesWithReachableSinkAnalyzeOnceAsync()
        {
            int count = await GetCSharpDataflowCountAsync("""
                using System;
                using System.Security.Cryptography;

                sealed class BytesAttribute : Attribute
                {
                    public BytesAttribute(byte[] values) { }
                }

                class TestClass
                {
                    [Bytes(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 })]
                    public void Emit(SymmetricAlgorithm algorithm, byte[] supplied)
                    {
                        byte[] other = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 };
                        algorithm.Key = supplied;
                    }
                }
                """);
            // The attribute and method body are distinct source roots in the same analysis block.
            Assert.AreEqual(1, count);
        }

        [TestMethod]
        public async Task SinkReachedThroughTwoMethodsAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System.Security.Cryptography;

                class TestClass
                {
                    public void Emit()
                    {
                        byte[] key = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 };
                        UseKey(key);
                    }

                    private void UseKey(byte[] key) => SetKey(key);

                    private void SetKey(byte[] key)
                    {
                        using (var aes = Aes.Create())
                        {
                            aes.Key = key;
                        }
                    }
                }
                """, TestContext.CancellationToken,
                GetCSharpResultAt(17, 13, 7, 22, "byte[] SymmetricAlgorithm.Key", "void TestClass.SetKey(byte[] key)", "byte[]", "void TestClass.Emit()"));
        }

        [TestMethod]
        public async Task VisualBasicSinkReachedThroughMethodAsync()
        {
            await VerifyVisualBasicWithDependenciesAsync("""
                Imports System.Security.Cryptography

                Public Class TestClass
                    Public Sub Emit()
                        Dim key As Byte() = New Byte() {1, 2, 3, 4, 5, 6, 7, 8}
                        SetKey(key)
                    End Sub

                    Private Sub SetKey(key As Byte())
                        Dim algorithm = Aes.Create()
                        algorithm.Key = key
                    End Sub
                End Class
                """,
                GetBasicResultAt(11, 9, 5, 29, "Property SymmetricAlgorithm.Key As Byte()", "Sub TestClass.SetKey(key As Byte())", "Byte()", "Sub TestClass.Emit()"));
        }

        public const string readOnlySpanAndAesGcmAndAesCcmCSharpSourceCode = """

            namespace System
            {
                public struct ReadOnlySpan<T>
                {
                    public ReadOnlySpan (T[] array)
                    {
                    }
                }
            }

            namespace System.Security.Cryptography
            {
                public sealed class AesGcm
                {
                    public AesGcm (byte[] key)
                    {
                    }

                    public AesGcm (ReadOnlySpan<byte> key)
                    {
                    }
                }

                public sealed class AesCcm
                {
                    public AesCcm (byte[] key)
                    {
                    }

                    public AesCcm (ReadOnlySpan<byte> key)
                    {
                    }
                }
            }
            """;

        [TestMethod]
        public async Task Test_HardcodedStaticReadonlyField__DiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                using System.Security.Cryptography;

                internal static class Program
                {
                    private static readonly Byte[] _key = { 1, 2, 3 };

                    private static void Main()
                    {
                        using (var aes = Aes.Create())
                        {
                            aes.Key = Program._key;
                        }
                    }
                }
                """, TestContext.CancellationToken);
            // Ideally, we'd treat _key as hardcoded.
        }

        [TestMethod]
        public async Task Test_HardcodedInString_CreateEncryptor_NeedValueContentAnalysis_DiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.Security.Cryptography;

                class TestClass
                {
                    public void TestMethod(byte[] someOtherBytesForIV)
                    {
                        byte[] key = Convert.FromBase64String("AAAAAaazaoensuth");
                        SymmetricAlgorithm rijn = SymmetricAlgorithm.Create();
                        rijn.CreateEncryptor(key, someOtherBytesForIV);
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(11, 9, 9, 22, "ICryptoTransform SymmetricAlgorithm.CreateEncryptor(byte[] rgbKey, byte[] rgbIV)", "void TestClass.TestMethod(byte[] someOtherBytesForIV)", "byte[] Convert.FromBase64String(string s)", "void TestClass.TestMethod(byte[] someOtherBytesForIV)"));
        }

        [TestMethod]
        public async Task Test_ASCIIEncodingGetBytesWithStringParameter_CreateEncryptor_DiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System.Text;
                using System.Security.Cryptography;

                class TestClass
                {
                    public void TestMethod(byte[] someOtherBytesForIV)
                    {
                        byte[] key = new ASCIIEncoding().GetBytes("AAAAAaazaoensuth");
                        SymmetricAlgorithm rijn = SymmetricAlgorithm.Create();
                        rijn.CreateEncryptor(key, someOtherBytesForIV);
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(11, 9, 9, 22, "ICryptoTransform SymmetricAlgorithm.CreateEncryptor(byte[] rgbKey, byte[] rgbIV)", "void TestClass.TestMethod(byte[] someOtherBytesForIV)", "byte[] Encoding.GetBytes(string s)", "void TestClass.TestMethod(byte[] someOtherBytesForIV)"));
        }

        [TestMethod]
        public async Task Test_EncodingUTF8GetBytesWithStringParameter_CreateEncryptor_DiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System.Text;
                using System.Security.Cryptography;

                class TestClass
                {
                    public void TestMethod(byte[] someOtherBytesForIV)
                    {
                        byte[] key = Encoding.UTF8.GetBytes("AAAAAaazaoensuth");
                        SymmetricAlgorithm rijn = SymmetricAlgorithm.Create();
                        rijn.CreateEncryptor(key, someOtherBytesForIV);
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(11, 9, 9, 22, "ICryptoTransform SymmetricAlgorithm.CreateEncryptor(byte[] rgbKey, byte[] rgbIV)", "void TestClass.TestMethod(byte[] someOtherBytesForIV)", "byte[] Encoding.GetBytes(string s)", "void TestClass.TestMethod(byte[] someOtherBytesForIV)"));
        }

        [TestMethod]
        public async Task Test_ASCIIEncodingGetBytesWithStringAndInt32AndInt32AndByteArrayAndInt32Parameters_CreateEncryptor_DiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System.Text;
                using System.Security.Cryptography;

                class TestClass
                {
                    public void TestMethod(byte[] key, byte[] someOtherBytesForIV)
                    {
                        new ASCIIEncoding().GetBytes("AAAAAaazaoensuth", 0, 3, key, 0);
                        SymmetricAlgorithm rijn = SymmetricAlgorithm.Create();
                        rijn.CreateEncryptor(key, someOtherBytesForIV);
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(11, 9, 9, 38, "ICryptoTransform SymmetricAlgorithm.CreateEncryptor(byte[] rgbKey, byte[] rgbIV)", "void TestClass.TestMethod(byte[] key, byte[] someOtherBytesForIV)", "string chars", "int ASCIIEncoding.GetBytes(string chars, int charIndex, int charCount, byte[] bytes, int byteIndex)"));
        }

        [TestMethod]
        public async Task Test_HardcodedInStringWithVariable_CreateEncryptor_DiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.Security.Cryptography;

                class TestClass
                {
                    public void TestMethod(byte[] someOtherBytesForIV)
                    {
                        string someHardCodedBase64String = "AAAAAaazaoensuth";
                        byte[] key = Convert.FromBase64String(someHardCodedBase64String);
                        SymmetricAlgorithm rijn = SymmetricAlgorithm.Create();
                        rijn.CreateEncryptor(key, someOtherBytesForIV);
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(12, 9, 10, 22, "ICryptoTransform SymmetricAlgorithm.CreateEncryptor(byte[] rgbKey, byte[] rgbIV)", "void TestClass.TestMethod(byte[] someOtherBytesForIV)", "byte[] Convert.FromBase64String(string s)", "void TestClass.TestMethod(byte[] someOtherBytesForIV)"));
        }

        [TestMethod]
        public async Task Test_HardcodedInMultilinesString_CreateEncryptor_DiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.Security.Cryptography;

                class TestClass
                {
                    public void TestMethod(byte[] someOtherBytesForIV)
                    {
                        string someHardCodedBase64String = "1234" +
                                                          "1234"  +
                                                          "1234" ;
                        byte[] key = Convert.FromBase64String(someHardCodedBase64String);
                        SymmetricAlgorithm rijn = SymmetricAlgorithm.Create();
                        rijn.CreateEncryptor(key, someOtherBytesForIV);

                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(14, 9, 12, 22, "ICryptoTransform SymmetricAlgorithm.CreateEncryptor(byte[] rgbKey, byte[] rgbIV)", "void TestClass.TestMethod(byte[] someOtherBytesForIV)", "byte[] Convert.FromBase64String(string s)", "void TestClass.TestMethod(byte[] someOtherBytesForIV)"));
        }

        [TestMethod]
        public async Task Test_HardcodedInByteArray_CreateEncryptor_DiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.Security.Cryptography;

                class TestClass
                {
                    public void TestMethod(byte[] someOtherBytesForIV)
                    {
                        byte[] rgbKey = new byte[] {1, 2, 3, 4, 5};
                        SymmetricAlgorithm rijn = SymmetricAlgorithm.Create();
                        rijn.CreateEncryptor(rgbKey, someOtherBytesForIV);
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(11, 9, 9, 25, "ICryptoTransform SymmetricAlgorithm.CreateEncryptor(byte[] rgbKey, byte[] rgbIV)", "void TestClass.TestMethod(byte[] someOtherBytesForIV)", "byte[]", "void TestClass.TestMethod(byte[] someOtherBytesForIV)"));
        }

        [TestMethod]
        public async Task Test_AesGcmWithByteArrayParameter_DiagnosticAsync()
        {
            var counts = await GetCSharpFlowCountsAsync("""

                using System;
                using System.Security.Cryptography;

                class TestClass
                {
                    public void TestMethod()
                    {
                        byte[] key = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 };
                        AesGcm aesGcm = new AesGcm(key);
                    }
                }
                """,
            true,
            GetCSharpResultAt(10, 25, 9, 22, "AesGcm.AesGcm(byte[] key)", "void TestClass.TestMethod()", "byte[]", "void TestClass.TestMethod()"));
            Assert.IsGreaterThan(0, counts.DataflowCount);
            Assert.AreEqual(0, counts.ValueContentCount);
        }

        [TestMethod]
        public async Task Test_AesGcmWithReadOnlySpanParameter_DiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""

                using System;
                using System.Security.Cryptography;

                class TestClass
                {
                    public void TestMethod()
                    {
                        ReadOnlySpan<byte> key = new ReadOnlySpan<byte>(new byte[] {1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24});
                        AesGcm aesGcm = new AesGcm(key);
                    }
                }
                """,
            GetCSharpResultAt(10, 25, 9, 57, "AesGcm.AesGcm(ReadOnlySpan<byte> key)", "void TestClass.TestMethod()", "byte[]", "void TestClass.TestMethod()"));
        }

        [TestMethod]
        public async Task Test_TooShortHardcodedInStringWithVariable_AesGcm_DiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""
                using System;
                using System.Security.Cryptography;

                class TestClass
                {
                    public void TestMethod()
                    {
                        string someHardCodedBase64String = "AAAA";
                        byte[] key = Convert.FromBase64String(someHardCodedBase64String);
                        AesGcm aesGcm = new AesGcm(key);
                    }
                }
                """);
        }

        [TestMethod]
        public async Task Test_InvalidBase64HardcodedInStringWithVariable_AesGcm_DiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""
                using System;
                using System.Security.Cryptography;

                class TestClass
                {
                    public void TestMethod()
                    {
                        string someHardCodedBase64String = "AAAAbbbbCCCCddddE";
                        byte[] key = Convert.FromBase64String(someHardCodedBase64String);
                        AesGcm aesGcm = new AesGcm(key);
                    }
                }
                """);
        }

        [TestMethod]
        public async Task Test_HardcodedInStringWithVariable_AesGcm_DiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""

                using System;
                using System.Security.Cryptography;

                class TestClass
                {
                    public void TestMethod()
                    {
                        string someHardCodedBase64String = "AAAAAaazaoensuth";
                        byte[] key = Convert.FromBase64String(someHardCodedBase64String);
                        AesGcm aesGcm = new AesGcm(key);
                    }
                }
                """,
            GetCSharpResultAt(11, 25, 10, 22, "AesGcm.AesGcm(byte[] key)", "void TestClass.TestMethod()", "byte[] Convert.FromBase64String(string s)", "void TestClass.TestMethod()"));
        }

        [TestMethod]
        public async Task Test_AesCcmWithTooShortByteArrayParameter_NoDiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""
                using System;
                using System.Security.Cryptography;

                class TestClass
                {
                    public void TestMethod()
                    {
                        byte[] key = new byte[] {1, 2, 3};
                        AesCcm aesCcm = new AesCcm(key);
                    }
                }
                """);
        }

        [TestMethod]
        public async Task Test_AesCcmWithByteArrayParameter_DiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""

                using System;
                using System.Security.Cryptography;

                class TestClass
                {
                    public void TestMethod()
                    {
                        byte[] key = new byte[] {1, 2, 3, 4, 5};
                        AesCcm aesCcm = new AesCcm(key);
                    }
                }
                """,
            GetCSharpResultAt(10, 25, 9, 22, "AesCcm.AesCcm(byte[] key)", "void TestClass.TestMethod()", "byte[]", "void TestClass.TestMethod()"));
        }

        [TestMethod]
        public async Task Test_AesCcmWithReadOnlySpanParameter_DiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""

                using System;
                using System.Security.Cryptography;

                class TestClass
                {
                    public void TestMethod()
                    {
                        ReadOnlySpan<byte> key = new ReadOnlySpan<byte>(new byte[] {1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16});
                        AesCcm aesCcm = new AesCcm(key);
                    }
                }
                """,
            GetCSharpResultAt(10, 25, 9, 57, "AesCcm.AesCcm(ReadOnlySpan<byte> key)", "void TestClass.TestMethod()", "byte[]", "void TestClass.TestMethod()"));
        }

        [TestMethod]
        public async Task Test_HardcodedInStringWithVariable_AesCcm_DiagnosticAsync()
        {
            await VerifyCSharpWithDependenciesAsync("""

                using System;
                using System.Security.Cryptography;

                class TestClass
                {
                    public void TestMethod()
                    {
                        string someHardCodedBase64String = "AAAAAaazaoensuth";
                        byte[] key = Convert.FromBase64String(someHardCodedBase64String);
                        AesCcm aesCcm = new AesCcm(key);
                    }
                }
                """,
            GetCSharpResultAt(11, 25, 10, 22, "AesCcm.AesCcm(byte[] key)", "void TestClass.TestMethod()", "byte[] Convert.FromBase64String(string s)", "void TestClass.TestMethod()"));
        }

        [TestMethod]
        public async Task Test_HardcodedInByteArray_CreateDecryptor_DiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.Security.Cryptography;

                class TestClass
                {
                    public void TestMethod(byte[] someOtherBytesForIV)
                    {
                        byte[] rgbKey = new byte[] {1, 2, 3, 4, 5};
                        SymmetricAlgorithm rijn = SymmetricAlgorithm.Create();
                        rijn.CreateDecryptor(rgbKey, someOtherBytesForIV);
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(11, 9, 9, 25, "ICryptoTransform SymmetricAlgorithm.CreateDecryptor(byte[] rgbKey, byte[] rgbIV)", "void TestClass.TestMethod(byte[] someOtherBytesForIV)", "byte[]", "void TestClass.TestMethod(byte[] someOtherBytesForIV)"));
        }

        [TestMethod]
        public async Task Test_HardcodedInByteArrayWithVariable_CreateEncryptor_DiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.Security.Cryptography;

                class TestClass
                {
                    public void TestMethod(byte[] someOtherBytesForIV)
                    {
                        byte b = 1;
                        byte[] rgbKey = new byte[] {b, 2, 3, 4, 5};
                        SymmetricAlgorithm rijn = SymmetricAlgorithm.Create();
                        rijn.CreateEncryptor(rgbKey, someOtherBytesForIV);
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(12, 9, 10, 25, "ICryptoTransform SymmetricAlgorithm.CreateEncryptor(byte[] rgbKey, byte[] rgbIV)", "void TestClass.TestMethod(byte[] someOtherBytesForIV)", "byte[]", "void TestClass.TestMethod(byte[] someOtherBytesForIV)"));
        }

        [TestMethod]
        public async Task Test_HardcodedInByteArray_KeyProperty_DiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.Security.Cryptography;

                class TestClass
                {
                    public void TestMethod(byte[] someOtherBytesForIV)
                    {
                        byte[] rgbKey = new byte[] {1, 2, 3, 4, 5};
                        SymmetricAlgorithm rijn = SymmetricAlgorithm.Create();
                        rijn.Key = rgbKey;
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(11, 9, 9, 25, "byte[] SymmetricAlgorithm.Key", "void TestClass.TestMethod(byte[] someOtherBytesForIV)", "byte[]", "void TestClass.TestMethod(byte[] someOtherBytesForIV)"));
        }

        [TestMethod]
        public async Task Test_HardcodedInByteArray_CreateEncryptorFromDerivedClassOfSymmetricAlgorithm_DiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.Security.Cryptography;

                class TestClass
                {
                    public void TestMethod(byte[] someOtherBytesForIV)
                    {
                        byte[] rgbKey = new byte[] {1, 2, 3, 4, 5};
                        Aes aes = Aes.Create();
                        aes.CreateEncryptor(rgbKey, someOtherBytesForIV);
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(11, 9, 9, 25, "ICryptoTransform SymmetricAlgorithm.CreateEncryptor(byte[] rgbKey, byte[] rgbIV)", "void TestClass.TestMethod(byte[] someOtherBytesForIV)", "byte[]", "void TestClass.TestMethod(byte[] someOtherBytesForIV)"));
        }

        [TestMethod]
        public async Task Test_HardcodedInByteArray_AesKey_DiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.Security.Cryptography;

                class TestClass
                {
                    public void TestMethod()
                    {
                        using (var aes = Aes.Create())
                        {
                            aes.Key = new Byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16 };
                        }
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(11, 13, 11, 23, "byte[] SymmetricAlgorithm.Key", "void TestClass.TestMethod()", "byte[]", "void TestClass.TestMethod()"));
        }

        [TestMethod]
        public async Task Test_HardcodedInByteArray_CreateEncryptor_Multivalues_DiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.Security.Cryptography;

                class TestClass
                {
                    public void TestMethod(byte[] someOtherBytesForIV)
                    {
                        byte[] rgbKey = new byte[] {1, 2, 3, 4, 5, 6, 7, 8};
                        Random r = new Random();

                        if (r.Next(6) == 4)
                        {
                            rgbKey = new byte[] {9, 10, 11, 12, 13, 14, 15, 16};
                        }

                        SymmetricAlgorithm rijn = SymmetricAlgorithm.Create();
                        rijn.CreateEncryptor(rgbKey, someOtherBytesForIV);
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(18, 9, 14, 22, "ICryptoTransform SymmetricAlgorithm.CreateEncryptor(byte[] rgbKey, byte[] rgbIV)", "void TestClass.TestMethod(byte[] someOtherBytesForIV)", "byte[]", "void TestClass.TestMethod(byte[] someOtherBytesForIV)"),
            GetCSharpResultAt(18, 9, 9, 25, "ICryptoTransform SymmetricAlgorithm.CreateEncryptor(byte[] rgbKey, byte[] rgbIV)", "void TestClass.TestMethod(byte[] someOtherBytesForIV)", "byte[]", "void TestClass.TestMethod(byte[] someOtherBytesForIV)"));
        }

        [TestMethod]
        public async Task Test_HardcodedInByteArray_CreateEncryptor_WithoutAssignment_DiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.Security.Cryptography;

                class TestClass
                {
                    public void TestMethod(byte[] someOtherBytesForIV)
                    {
                        SymmetricAlgorithm rijn = SymmetricAlgorithm.Create();
                        rijn.CreateEncryptor(new byte[] {1, 2, 3, 4, 5}, someOtherBytesForIV);
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(10, 9, 10, 30, "ICryptoTransform SymmetricAlgorithm.CreateEncryptor(byte[] rgbKey, byte[] rgbIV)", "void TestClass.TestMethod(byte[] someOtherBytesForIV)", "byte[]", "void TestClass.TestMethod(byte[] someOtherBytesForIV)"));
        }

        [TestMethod]
        public async Task Test_MaybeHardcoded_CreateEncryptor_DiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.Security.Cryptography;

                class TestClass
                {
                    public void TestMethod(byte[] someOtherBytesForIV, byte[] rgbKey)
                    {
                        Random r = new Random();

                        if (r.Next(6) == 4)
                        {
                            rgbKey = new byte[] {4, 5, 6, 7, 8, 9};
                        }

                        SymmetricAlgorithm rijn = SymmetricAlgorithm.Create();
                        rijn.CreateEncryptor(rgbKey, someOtherBytesForIV);
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(17, 9, 13, 22, "ICryptoTransform SymmetricAlgorithm.CreateEncryptor(byte[] rgbKey, byte[] rgbIV)", "void TestClass.TestMethod(byte[] someOtherBytesForIV, byte[] rgbKey)", "byte[]", "void TestClass.TestMethod(byte[] someOtherBytesForIV, byte[] rgbKey)"));
        }

        [TestMethod]
        public async Task Test_PassTaintedSourceInfoAsParameter_SinkMethodParameters_Interprocedual_DiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.Security.Cryptography;

                class TestClass
                {
                    public void TestMethod(byte[] someOtherBytesForIV)
                    {
                        byte[] key = Convert.FromBase64String("AAAAAaazaoensuth");
                        CreateEncryptor(key, someOtherBytesForIV);
                    }

                    public void CreateEncryptor(byte[] rgbKey, byte[] rgbIV)
                    {
                        SymmetricAlgorithm rijn = SymmetricAlgorithm.Create();
                        rijn.CreateEncryptor(rgbKey, rgbIV);
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(16, 9, 9, 22, "ICryptoTransform SymmetricAlgorithm.CreateEncryptor(byte[] rgbKey, byte[] rgbIV)", "void TestClass.CreateEncryptor(byte[] rgbKey, byte[] rgbIV)", "byte[] Convert.FromBase64String(string s)", "void TestClass.TestMethod(byte[] someOtherBytesForIV)"));
        }

        [TestMethod]
        public async Task Test_PassTaintedSourceInfoAsParameter_SinkProperties_Interprocedual_DiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.Security.Cryptography;

                class TestClass
                {
                    public void TestMethod()
                    {
                        byte[] key = Convert.FromBase64String("AAAAAaazaoensuth");
                        CreateEncryptor(key);
                    }

                    public void CreateEncryptor(byte[] rgbKey)
                    {
                        SymmetricAlgorithm rijn = SymmetricAlgorithm.Create();
                        rijn.Key = rgbKey;
                    }
                }
                """, TestContext.CancellationToken,
                GetCSharpResultAt(16, 9, 9, 22, "byte[] SymmetricAlgorithm.Key", "void TestClass.CreateEncryptor(byte[] rgbKey)", "byte[] Convert.FromBase64String(string s)", "void TestClass.TestMethod()"));
        }

        [TestMethod]
        public async Task Test_HardcodedIn2DByteArray_CreateEncryptor_NoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                using System.Linq;
                using System.Security.Cryptography;

                class TestClass
                {
                    public void TestMethod(byte[] someOtherBytesForIV)
                    {
                        byte[,] rgbKey = new byte[,] { { 1, 2, 3 }, { 4, 5, 6 } };
                        SymmetricAlgorithm rijn = SymmetricAlgorithm.Create();
                        rijn.CreateEncryptor(rgbKey.Cast<byte>().ToArray(), someOtherBytesForIV);
                    }
                }
                """, TestContext.CancellationToken);
            // This case is a weird way of hardcoding a key.
            ////GetCSharpResultAt(12, 9, 10, 26, "ICryptoTransform SymmetricAlgorithm.CreateEncryptor(byte[] rgbKey, byte[] rgbIV)", "void TestClass.TestMethod(byte[] someOtherBytesForIV)", "byte[,]", "void TestClass.TestMethod(byte[] someOtherBytesForIV)"));
        }

        [TestMethod]
        public async Task Test_HardcodedInJaggedArrayInitializer_CreateEncryptor_NoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                using System.Linq;
                using System.Security.Cryptography;

                class TestClass
                {
                    public void TestMethod(byte[] someOtherBytesForIV, byte unknownByte)
                    {
                        byte[][] rgbKey = new byte[3][]
                        {
                            new byte[] { 1, 2 },
                            new byte[] { 3, 4, 5 },
                            new byte[] { unknownByte }
                        };
                        SymmetricAlgorithm rijn = SymmetricAlgorithm.Create();
                        rijn.CreateEncryptor(rgbKey.Cast<byte>().ToArray(), someOtherBytesForIV);
                    }
                }
                """, TestContext.CancellationToken);
            // This case is a weird way of hardcoding a key.
            ////GetCSharpResultAt(17, 9, 13, 13, "ICryptoTransform SymmetricAlgorithm.CreateEncryptor(byte[] rgbKey, byte[] rgbIV)", "void TestClass.TestMethod(byte[] someOtherBytesForIV, byte unknownByte)", "byte[]", "void TestClass.TestMethod(byte[] someOtherBytesForIV, byte unknownByte)"),
            ////GetCSharpResultAt(17, 9, 12, 13, "ICryptoTransform SymmetricAlgorithm.CreateEncryptor(byte[] rgbKey, byte[] rgbIV)", "void TestClass.TestMethod(byte[] someOtherBytesForIV, byte unknownByte)", "byte[]", "void TestClass.TestMethod(byte[] someOtherBytesForIV, byte unknownByte)"));
        }

        [TestMethod]
        public async Task Test_HardcodeByParamsBytesArray_CreateEncryptor_DiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.Security.Cryptography;

                class TestClass
                {
                    public void TestMethod(byte[] someOtherBytesForIV)
                    {
                        byte[] rgbKey = GetArray(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30, 31, 32);
                        SymmetricAlgorithm rijn = SymmetricAlgorithm.Create();
                        rijn.CreateEncryptor(rgbKey, someOtherBytesForIV);
                    }

                    public byte[] GetArray(params byte[] array)
                    {
                        return array;
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(11, 9, 9, 25, "ICryptoTransform SymmetricAlgorithm.CreateEncryptor(byte[] rgbKey, byte[] rgbIV)", "void TestClass.TestMethod(byte[] someOtherBytesForIV)", "byte[]", "void TestClass.TestMethod(byte[] someOtherBytesForIV)"));
        }

        [TestMethod]
        public async Task Test_TooLongHardcodeByParamsBytesArray_CreateEncryptor_NoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                using System.Security.Cryptography;

                class TestClass
                {
                    public void TestMethod(byte[] someOtherBytesForIV)
                    {
                        byte[] rgbKey = GetArray(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30, 31, 32, 33);
                        SymmetricAlgorithm rijn = SymmetricAlgorithm.Create();
                        rijn.CreateEncryptor(rgbKey, someOtherBytesForIV);
                    }

                    public byte[] GetArray(params byte[] array)
                    {
                        return array;
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task Test_ASCIIEncodingGetBytesWithCharArrayParameter_CreateEncryptor_NoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System.Text;
                using System.Security.Cryptography;

                class TestClass
                {
                    public void TestMethod(char[] chars, byte[] someOtherBytesForIV)
                    {
                        byte[] key = new ASCIIEncoding().GetBytes(chars);
                        SymmetricAlgorithm rijn = SymmetricAlgorithm.Create();
                        rijn.CreateEncryptor(key, someOtherBytesForIV);
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task Test_ASCIIEncodingGetBytesWithCharArrayAndInt32AndInt32AndByteArrayAndInt32Parameters_CreateEncryptor_NoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System.Text;
                using System.Security.Cryptography;

                class TestClass
                {
                    public void TestMethod(char[] chars, byte[] key, byte[] someOtherBytesForIV)
                    {
                        new ASCIIEncoding().GetBytes(chars, 0, 3, key, 0);
                        SymmetricAlgorithm rijn = SymmetricAlgorithm.Create();
                        rijn.CreateEncryptor(key, someOtherBytesForIV);
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task Test_ASCIIEncodingGetBytesWithConstantCharArrayAndInt32AndInt32AndByteArrayAndInt32Parameters_CreateEncryptor_NoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System.Text;
                using System.Security.Cryptography;

                class TestClass
                {
                    public void TestMethod(byte[] key, byte[] someOtherBytesForIV)
                    {
                        char[] chars = new char[] {'1', '2', '3'};
                        new ASCIIEncoding().GetBytes(chars, 0, 3, key, 0);
                        SymmetricAlgorithm rijn = SymmetricAlgorithm.Create();
                        rijn.CreateEncryptor(key, someOtherBytesForIV);
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task Test_ElementTypeIsTypeParameter_NoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;

                class TestClass<T1> where T1 : struct
                {
                    public void MethodWithArrayParameter<T2>(params T2[] arr) where T2 : struct
                    {
                    }

                    public void TestMethod(T1 t)
                    {
                        MethodWithArrayParameter(t);
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task Test_HardcodedInJaggedArray_CreateEncryptor_NoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                using System.Linq;
                using System.Security.Cryptography;

                class TestClass
                {
                    public void TestMethod(byte[] someOtherBytesForIV)
                    {
                        byte[][] rgbKey = new byte[2][];
                        rgbKey[0] = new byte[2] { 1, 2 };
                        rgbKey[1] = new byte[3] { 3, 4, 5 };
                        SymmetricAlgorithm rijn = SymmetricAlgorithm.Create();
                        rijn.CreateEncryptor(rgbKey.Cast<byte>().ToArray(), someOtherBytesForIV);
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task Test_NotHardcoded_CreateEncryptor_NoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                using System.Security.Cryptography;

                class TestClass
                {
                    public void TestMethod(byte[] someOtherBytesForIV, byte[] rgbKey)
                    {
                        SymmetricAlgorithm rijn = SymmetricAlgorithm.Create();
                        rijn.CreateEncryptor(rgbKey, someOtherBytesForIV);
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task Test_HardcodedInArrayThenOverwrite_NoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                using System.Security.Cryptography;

                class TestClass
                {
                    public void TestMethod(byte[] someOtherBytesForIV, byte[] key)
                    {
                        byte[] rgbKey = new byte[] {1, 2, 3};
                        rgbKey = key;
                        SymmetricAlgorithm rijn = SymmetricAlgorithm.Create();
                        rijn.CreateEncryptor(rgbKey, someOtherBytesForIV);
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task Test_NotHardcodedInString_CreateEncryptor_NoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                using System.Security.Cryptography;

                class TestClass
                {
                    public void TestMethod(byte[] someOtherBytesForIV)
                    {
                        byte[] key = Convert.FromBase64String(Console.ReadLine());
                        SymmetricAlgorithm rijn = SymmetricAlgorithm.Create();
                        rijn.CreateEncryptor(key, someOtherBytesForIV);
                    }
                }
                """, TestContext.CancellationToken);
        }

        // For now, it doesn't support checking return tainted source info.
        [TestMethod]
        public async Task Test_ReturnTaintedSourceInfo_Interprocedual_NoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                using System.Security.Cryptography;

                class TestClass
                {
                    public byte[] GetKey()
                    {
                        return Convert.FromBase64String("AAAAAaazaoensuth");
                    }

                    public void TestMethod(byte[] someOtherBytesForIV)
                    {
                        byte[] key = GetKey();
                        SymmetricAlgorithm rijn = SymmetricAlgorithm.Create();
                        rijn.CreateEncryptor(key, someOtherBytesForIV);
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod, WorkItem(2723, "https://github.com/dotnet/roslyn-analyzers/issues/2723")]
        public async Task Test_ArrayInitializerInAttributeAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;

                class MyAttr : Attribute
                {
                    public MyAttr (byte[] array) { }
                }

                [MyAttr(new byte[]{ 1 })]
                class C
                {
                }
                """, TestContext.CancellationToken);
        }
    }
}
