// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Test.Utilities;
using VerifyCS = Test.Utilities.CSharpSecurityCodeFixVerifier<Microsoft.NetCore.Analyzers.Security.DoNotHardCodeCertificate, Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;

namespace Microsoft.NetCore.Analyzers.Security.UnitTests
{
    [TestClass]
    public class DoNotHardCodeCertificateTests : TaintedDataAnalyzerTestBase<DoNotHardCodeCertificate, DoNotHardCodeCertificate>
    {

        protected override DiagnosticDescriptor Rule => DoNotHardCodeCertificate.Rule;

        [TestMethod]
        public async Task ConstantSeedXorshiftWithReachableSinkAsync()
        {
            var test = new VerifyCS.Test
            {
                TestCode = XorshiftGeneratorWithSink("new X509Certificate2(bytes);"),
                LanguageVersion = Microsoft.CodeAnalysis.CSharp.LanguageVersion.CSharp8,
            };
            await VerifyCS.RunTestAsync(test, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task SinkReachedThroughConstructorInitializerAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System.Security.Cryptography.X509Certificates;

                class Certificate : X509Certificate2
                {
                    public Certificate(byte[] bytes) : base(bytes) { }
                }

                class TestClass
                {
                    void Method()
                    {
                        byte[] bytes = new byte[] { 1, 2, 3 };
                        new Certificate(bytes);
                    }
                }
                """, TestContext.CancellationToken,
                GetCSharpResultAt(5, 38, 12, 24, "X509Certificate2.X509Certificate2(byte[] rawData)", "Certificate.Certificate(byte[] bytes)", "byte[]", "void TestClass.Method()"));
        }

        [TestMethod]
        public async Task RepeatedByteArraySourcesWithoutReachableSinkAsync()
        {
            Assert.AreEqual(0, await GetCSharpDataflowCountAsync(RepeatedByteArraySourcesWithoutReachableSink()));
        }

        [TestMethod]
        public async Task VisualBasicSinkReachedThroughMethodAsync()
        {
            await VerifyVisualBasicWithDependenciesAsync("""
                Imports Cert = System.Security.Cryptography.X509Certificates.X509Certificate2

                Public Class TestClass
                    Public Sub Emit()
                        Dim bytes As Byte() = New Byte() {1, 2, 3}
                        Load(bytes)
                    End Sub

                    Private Sub Load(bytes As Byte())
                        Dim cert = New Cert(bytes)
                    End Sub
                End Class
                """,
                GetBasicResultAt(10, 20, 5, 31, "Sub X509Certificate2.New(rawData As Byte())", "Sub TestClass.Load(bytes As Byte())", "Byte()", "Sub TestClass.Emit()"));
        }

        [TestMethod]
        public async Task Test_Source_ContantByteArray_DiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System.IO;
                using System.Security.Cryptography.X509Certificates;

                class TestClass
                {
                    public void TestMethod(string path)
                    {
                        byte[] bytes = new byte[] {1, 2, 3};
                        File.WriteAllBytes(path, bytes);
                        new X509Certificate(path);
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(11, 9, 9, 24, "X509Certificate.X509Certificate(string fileName)", "void TestClass.TestMethod(string path)", "byte[]", "void TestClass.TestMethod(string path)"));
        }

        [TestMethod]
        public async Task Test_Source_ConvertFromBase64String_WithConstantString_DiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System;
                using System.IO;
                using System.Security.Cryptography.X509Certificates;

                class TestClass
                {
                    public void TestMethod(string path)
                    {
                        byte[] bytes = Convert.FromBase64String("AAAAAaazaoensuth");
                        File.WriteAllBytes(path, bytes);
                        new X509Certificate(path);
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(12, 9, 10, 24, "X509Certificate.X509Certificate(string fileName)", "void TestClass.TestMethod(string path)", "byte[] Convert.FromBase64String(string s)", "void TestClass.TestMethod(string path)"));
        }

        [TestMethod]
        public async Task Test_Source_ASCIIEncodingGetBytes_WithConstantString_DiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System.IO;
                using System.Text;
                using System.Security.Cryptography.X509Certificates;

                class TestClass
                {
                    public void TestMethod(string path)
                    {
                        byte[] bytes = new ASCIIEncoding().GetBytes("AAAAAaazaoensuth");
                        File.WriteAllBytes(path, bytes);
                        new X509Certificate(path);
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(12, 9, 10, 24, "X509Certificate.X509Certificate(string fileName)", "void TestClass.TestMethod(string path)", "byte[] Encoding.GetBytes(string s)", "void TestClass.TestMethod(string path)"));
        }

        [TestMethod]
        public async Task Test_Source_EncodingUTF8GetBytes_WithConstantString_DiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System.IO;
                using System.Text;
                using System.Security.Cryptography.X509Certificates;

                class TestClass
                {
                    public void TestMethod(string path)
                    {
                        byte[] bytes = Encoding.UTF8.GetBytes("AAAAAaazaoensuth");
                        File.WriteAllBytes(path, bytes);
                        new X509Certificate(path);
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(12, 9, 10, 24, "X509Certificate.X509Certificate(string fileName)", "void TestClass.TestMethod(string path)", "byte[] Encoding.GetBytes(string s)", "void TestClass.TestMethod(string path)"));
        }

        [TestMethod]
        public async Task Test_Source_ASCIIEncodingGetBytes_WithStringAndInt32AndInt32AndByteArrayAndInt32Parameters_WithConstantString_DiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System.IO;
                using System.Text;
                using System.Security.Cryptography.X509Certificates;

                class TestClass
                {
                    public void TestMethod(byte[] bytes, string path)
                    {
                        new ASCIIEncoding().GetBytes("AAAAAaazaoensuth", 0, 3, bytes, 0);
                        File.WriteAllBytes(path, bytes);
                        new X509Certificate(path);
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(12, 9, 10, 38, "X509Certificate.X509Certificate(string fileName)", "void TestClass.TestMethod(byte[] bytes, string path)", "string chars", "int ASCIIEncoding.GetBytes(string chars, int charIndex, int charCount, byte[] bytes, int byteIndex)"));
        }

        [TestMethod]
        public async Task Test_Sink_X509Certificate_WithStringAndSecureStringAndX509KeyStorageFlagsParameters_DiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System.IO;
                using System.Security;
                using System.Security.Cryptography.X509Certificates;

                class TestClass
                {
                    public void TestMethod(string path, SecureString password, X509KeyStorageFlags keyStorageFlags)
                    {
                        byte[] bytes = new byte[] {1, 2, 3};
                        File.WriteAllBytes(path, bytes);
                        new X509Certificate(path, password, keyStorageFlags);
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(12, 9, 10, 24, "X509Certificate.X509Certificate(string fileName, SecureString password, X509KeyStorageFlags keyStorageFlags)", "void TestClass.TestMethod(string path, SecureString password, X509KeyStorageFlags keyStorageFlags)", "byte[]", "void TestClass.TestMethod(string path, SecureString password, X509KeyStorageFlags keyStorageFlags)"));
        }

        [TestMethod]
        public async Task Test_Sink_X509Certificate_WithByteArrayAndStringAndX509KeyStorageFlagsParameters_DiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System.IO;
                using System.Security.Cryptography.X509Certificates;

                class TestClass
                {
                    public void TestMethod(string path, string password, X509KeyStorageFlags keyStorageFlags)
                    {
                        byte[] bytes = new byte[] {1, 2, 3};
                        File.WriteAllBytes(path, bytes);
                        new X509Certificate(bytes, password, keyStorageFlags);
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(11, 9, 9, 24, "X509Certificate.X509Certificate(byte[] rawData, string password, X509KeyStorageFlags keyStorageFlags)", "void TestClass.TestMethod(string path, string password, X509KeyStorageFlags keyStorageFlags)", "byte[]", "void TestClass.TestMethod(string path, string password, X509KeyStorageFlags keyStorageFlags)"));
        }

        [TestMethod]
        public async Task Test_Sink_X509Certificate_WithStringAndStringParameters_DiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System.IO;
                using System.Security.Cryptography.X509Certificates;

                class TestClass
                {
                    public void TestMethod(string path, string password)
                    {
                        byte[] bytes = new byte[] {1, 2, 3};
                        File.WriteAllBytes(path, bytes);
                        new X509Certificate(bytes, password);
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(11, 9, 9, 24, "X509Certificate.X509Certificate(byte[] rawData, string password)", "void TestClass.TestMethod(string path, string password)", "byte[]", "void TestClass.TestMethod(string path, string password)"));
        }

        [TestMethod]
        public async Task Test_Sink_X509Certificate_WithStringAndSecureStringParameters_DiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System.IO;
                using System.Security;
                using System.Security.Cryptography.X509Certificates;

                class TestClass
                {
                    public void TestMethod(string path, SecureString password)
                    {
                        byte[] bytes = new byte[] {1, 2, 3};
                        File.WriteAllBytes(path, bytes);
                        new X509Certificate(bytes, password);
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(12, 9, 10, 24, "X509Certificate.X509Certificate(byte[] rawData, SecureString password)", "void TestClass.TestMethod(string path, SecureString password)", "byte[]", "void TestClass.TestMethod(string path, SecureString password)"));
        }

        [TestMethod]
        public async Task Test_Sink_X509Certificate_WithStringAndStringAndX509KeyStorageFlagsParameters_DiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System.IO;
                using System.Security.Cryptography.X509Certificates;

                class TestClass
                {
                    public void TestMethod(string path, string password, X509KeyStorageFlags keyStorageFlags)
                    {
                        byte[] bytes = new byte[] {1, 2, 3};
                        File.WriteAllBytes(path, bytes);
                        new X509Certificate(bytes, password, keyStorageFlags);
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(11, 9, 9, 24, "X509Certificate.X509Certificate(byte[] rawData, string password, X509KeyStorageFlags keyStorageFlags)", "void TestClass.TestMethod(string path, string password, X509KeyStorageFlags keyStorageFlags)", "byte[]", "void TestClass.TestMethod(string path, string password, X509KeyStorageFlags keyStorageFlags)"));
        }

        [TestMethod]
        public async Task Test_Sink_X509Certificate_WithByteArrayAndSecureStringParameters_DiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System.IO;
                using System.Security;
                using System.Security.Cryptography.X509Certificates;

                class TestClass
                {
                    public void TestMethod(string path, SecureString password)
                    {
                        byte[] bytes = new byte[] {1, 2, 3};
                        File.WriteAllBytes(path, bytes);
                        new X509Certificate(bytes, password);
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(12, 9, 10, 24, "X509Certificate.X509Certificate(byte[] rawData, SecureString password)", "void TestClass.TestMethod(string path, SecureString password)", "byte[]", "void TestClass.TestMethod(string path, SecureString password)"));
        }

        [TestMethod]
        public async Task Test_Sink_X509Certificate_WithByteArrayParameter_DiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System.IO;
                using System.Security.Cryptography.X509Certificates;

                class TestClass
                {
                    public void TestMethod(string path, string password)
                    {
                        byte[] bytes = new byte[] {1, 2, 3};
                        File.WriteAllBytes(path, bytes);
                        new X509Certificate(bytes);
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(11, 9, 9, 24, "X509Certificate.X509Certificate(byte[] data)", "void TestClass.TestMethod(string path, string password)", "byte[]", "void TestClass.TestMethod(string path, string password)"));
        }

        [TestMethod]
        public async Task Test_Sink_X509Certificate_WithByteArrayAndStringParameters_DiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System.IO;
                using System.Security.Cryptography.X509Certificates;

                class TestClass
                {
                    public void TestMethod(string path, string password)
                    {
                        byte[] bytes = new byte[] {1, 2, 3};
                        File.WriteAllBytes(path, bytes);
                        new X509Certificate(bytes, password);
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(11, 9, 9, 24, "X509Certificate.X509Certificate(byte[] rawData, string password)", "void TestClass.TestMethod(string path, string password)", "byte[]", "void TestClass.TestMethod(string path, string password)"));
        }

        [TestMethod]
        public async Task Test_X509Certificates2_DiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""

                using System.IO;
                using System.Security.Cryptography.X509Certificates;

                class TestClass
                {
                    public void TestMethod(string path)
                    {
                        byte[] bytes = new byte[] {1, 2, 3};
                        File.WriteAllBytes(path, bytes);
                        new X509Certificate2(path);
                    }
                }
                """, TestContext.CancellationToken,
            GetCSharpResultAt(11, 9, 9, 24, "X509Certificate2.X509Certificate2(string fileName)", "void TestClass.TestMethod(string path)", "byte[]", "void TestClass.TestMethod(string path)"));
        }

        // For now, we didn't take serialization into consideration.
        [TestMethod]
        public async Task Test_Sink_X509Certificate_WithSerializationInfoAndStreamingContextParameters_NoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System.IO;
                using System.Runtime.Serialization;
                using System.Security;
                using System.Security.Cryptography.X509Certificates;

                class TestClass
                {
                    public void TestMethod(SerializationInfo info, StreamingContext context)
                    {
                        new X509Certificate(info, context);
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task Test_Source_NotContantByteArray_NoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System.IO;
                using System.Security.Cryptography.X509Certificates;

                class TestClass
                {
                    public void TestMethod(byte[] bytes, string path)
                    {
                        File.WriteAllBytes(path, bytes);
                        new X509Certificate(path);
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task Test_Source_ConvertFromBase64String_WithNotConstantString_NoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                using System.IO;
                using System.Security.Cryptography.X509Certificates;

                class TestClass
                {
                    public void TestMethod(string s, string path)
                    {
                        byte[] bytes = Convert.FromBase64String(s);
                        File.WriteAllBytes(path, bytes);
                        new X509Certificate(path);
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task Test_X509Certificate2_NoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System.IO;
                using System.Security.Cryptography.X509Certificates;

                class TestClass
                {
                    public void TestMethod(byte[] bytes, string path)
                    {
                        File.WriteAllBytes(path, bytes);
                        new X509Certificate2(path);
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task Test_Source_ASCIIEncodingGetBytes_WithCharArrayAndInt32AndInt32AndByteArrayAndInt32Parameters_WithConstantCharArray_NoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System.IO;
                using System.Text;

                using System.Security.Cryptography.X509Certificates;

                class TestClass
                {
                    public void TestMethod(byte[] bytes, string path)
                    {
                        char[] chars = new char[] {'1', '2', '3'};
                        new ASCIIEncoding().GetBytes(chars, 0, 3, bytes, 0);
                        File.WriteAllBytes(path, bytes);
                        new X509Certificate(path);
                    }
                }
                """, TestContext.CancellationToken);
        }

        // Didn't find out what causes NRE.
        [TestMethod, WorkItem(3012, "https://github.com/dotnet/roslyn-analyzers/issues/3012")]
        public async Task Test_ExampleCodeFromTheIssue_NoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;
                using System.Globalization;
                using System.IO;
                using System.Security;
                using System.Security.Cryptography;
                using System.Security.Cryptography.X509Certificates;
                using System.Text;
                using System.Text.RegularExpressions;

                class Constants
                {
                    public static Regex UnhashedNameIdRegex = new Regex(@"^[a-zA-Z0-9]\d{2}[a-zA-Z0-9](-\d{3}){2}[A-Za-z0-9]$");
                }

                class TestClass
                {
                    public static string Calculate(string unhashedNameId)
                    {
                        if (string.IsNullOrWhiteSpace(unhashedNameId))
                        {
                            throw new ArgumentNullException(nameof(unhashedNameId), $"{ nameof(unhashedNameId)} must not be null, empty or whitespace.");
                        }

                        if (!Constants.UnhashedNameIdRegex.IsMatch(unhashedNameId))
                        {
                            throw new ArgumentException($"{ nameof(unhashedNameId)} does not match '{Constants.UnhashedNameIdRegex}'.", nameof(unhashedNameId));
                        }

                        using (var sha = new SHA256Managed())
                        {
                            byte[] textData = Encoding.UTF8.GetBytes(unhashedNameId);
                            byte[] crypto = sha.ComputeHash(textData);

                            var nameId = new StringBuilder();
                            foreach (byte hash in crypto)
                            {
                                nameId.Append(hash.ToString("x2", CultureInfo.InvariantCulture));
                            }

                            return nameId.ToString();
                        }
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task Test_NullCfg_NoDiagnosticAsync()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                using System;

                public class TestClass
                {
                    public static string ContentName => "Satya";

                    public static readonly byte[] ByteArray = Convert.FromBase64String("Some strings.");
                }
                """, TestContext.CancellationToken);
        }
    }
}
