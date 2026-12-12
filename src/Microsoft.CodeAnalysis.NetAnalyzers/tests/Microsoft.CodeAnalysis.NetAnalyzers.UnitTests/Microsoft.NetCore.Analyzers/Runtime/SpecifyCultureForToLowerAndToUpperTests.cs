// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using VerifyCS = Test.Utilities.CSharpCodeFixVerifier<
    Microsoft.NetCore.CSharp.Analyzers.Runtime.CSharpSpecifyCultureForToLowerAndToUpperAnalyzer,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;
using VerifyVB = Test.Utilities.VisualBasicCodeFixVerifier<
    Microsoft.NetCore.VisualBasic.Analyzers.Runtime.BasicSpecifyCultureForToLowerAndToUpperAnalyzer,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;

namespace Microsoft.NetCore.Analyzers.Runtime.UnitTests
{
    [TestClass]
    public class SpecifyCultureForToLowerAndToUpperTests
    {
        public TestContext TestContext { get; set; }

        #region Diagnostic tests

        [TestMethod]
        public async Task CA1311_ToLowerTest_CSharp()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                class C
                {
                    void Method()
                    {
                        string a = "test";
                        a.[|ToLower|]();
                        a?.[|ToLower|]();
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA1311_ToLowerTest_Basic()
        {
            await VerifyVB.VerifyAnalyzerAsync("""
                Class C
                    Sub Method()
                        Dim a As String = "test"
                        a.[|ToLower|]()
                        a?.[|ToLower|]()
                    End Sub
                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA1311_ToUpperTest_CSharp()
        {
            await VerifyCS.VerifyAnalyzerAsync("""
                class C
                {
                    void Method()
                    {
                        string a = "test";
                        a.[|ToUpper|]();
                        a?.[|ToUpper|]();
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA1311_ToUpperTest_Basic()
        {
            await VerifyVB.VerifyAnalyzerAsync("""
                Class C
                    Sub Method()
                        Dim a As String = "test"
                        a.[|ToUpper|]()
                        a?.[|ToUpper|]()
                    End Sub
                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA1311_ToLower_WithExplicitCultureTest_CSharp()
        {

            await VerifyCS.VerifyAnalyzerAsync("""
                using System.Globalization;

                class C
                {
                    void Method()
                    {
                        string a = "test";
                        CultureInfo culture = CultureInfo.CreateSpecificCulture("ka-GE");
                        a.ToLower(culture);
                        a?.ToLower(culture);
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA1311_ToLower_WithExplicitCultureTest_Basic()
        {
            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System.Globalization

                Class C
                    Sub Method()
                        Dim a As String = "test"
                        Dim culture As CultureInfo = CultureInfo.CreateSpecificCulture("ka-GE")
                        a.ToLower(culture)
                        a?.ToLower(culture)
                    End Sub
                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA1311_ToUpper_WithExplicitCultureTest_CSharp()
        {

            await VerifyCS.VerifyAnalyzerAsync("""
                using System.Globalization;

                class C
                {
                    void Method()
                    {
                        string a = "test";
                        CultureInfo culture = CultureInfo.CreateSpecificCulture("ka-GE");
                        a.ToUpper(culture);
                        a?.ToUpper(culture);
                    }
                }
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CA1311_ToUpper_WithExplicitCultureTest_Basic()
        {
            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System.Globalization

                Class C
                    Sub Method()
                        Dim a As String = "test"
                        Dim culture As CultureInfo = CultureInfo.CreateSpecificCulture("ka-GE")
                        a.ToUpper(culture)
                        a?.ToUpper(culture)
                    End Sub
                End Class
                """, TestContext.CancellationToken);
        }

        #endregion
    }
}