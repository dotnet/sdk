// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Threading.Tasks;
using Test.Utilities;
using VerifyCS = Test.Utilities.CSharpCodeFixVerifier<
    Microsoft.CodeAnalysis.Testing.EmptyDiagnosticAnalyzer,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;
using VerifyCSSecurity = Test.Utilities.CSharpSecurityCodeFixVerifier<
    Microsoft.CodeAnalysis.Testing.EmptyDiagnosticAnalyzer,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;
using VerifyVB = Test.Utilities.VisualBasicCodeFixVerifier<
    Microsoft.CodeAnalysis.Testing.EmptyDiagnosticAnalyzer,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;
using VerifyVBSecurity = Test.Utilities.VisualBasicSecurityCodeFixVerifier<
    Microsoft.CodeAnalysis.Testing.EmptyDiagnosticAnalyzer,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;

namespace Microsoft.CodeAnalysis.NetAnalyzers.UnitTests
{
    [TestClass]
    public class VerifierCancellationTests
    {
        public TestContext TestContext { get; set; }

        [TestInitialize]
        public async Task ResolveReferencesAsync()
        {
            // NuGet can wrap cancellation during package resolution in a protocol exception.
            await AdditionalMetadataReferences.Default.ResolveAsync(LanguageNames.CSharp, TestContext.CancellationToken);
            await AdditionalMetadataReferences.Default.ResolveAsync(LanguageNames.VisualBasic, TestContext.CancellationToken);
        }

        [TestMethod]
        [DataRow(false, false)]
        [DataRow(false, true)]
        [DataRow(true, false)]
        [DataRow(true, true)]
        public async Task CSharpVerifiersHonorCancellation(bool security, bool codeFix)
        {
            using var cancellationSource = CancellationTokenSource.CreateLinkedTokenSource(TestContext.CancellationToken);
            await cancellationSource.CancelAsync();
            var token = cancellationSource.Token;
            const string source = "class C {}";

            Func<Task> verify = (security, codeFix) switch
            {
                (false, false) => () => VerifyCS.VerifyAnalyzerAsync(source, token),
                (false, true) => () => VerifyCS.VerifyCodeFixAsync(source, source, token),
                (true, false) => () => VerifyCSSecurity.VerifyAnalyzerAsync(source, token),
                (true, true) => () => VerifyCSSecurity.VerifyCodeFixAsync(source, source, token),
            };

            await Assert.ThrowsAsync<OperationCanceledException>(verify);
        }

        [TestMethod]
        [DataRow(false, false)]
        [DataRow(false, true)]
        [DataRow(true, false)]
        [DataRow(true, true)]
        public async Task VisualBasicVerifiersHonorCancellation(bool security, bool codeFix)
        {
            using var cancellationSource = CancellationTokenSource.CreateLinkedTokenSource(TestContext.CancellationToken);
            await cancellationSource.CancelAsync();
            var token = cancellationSource.Token;
            const string source = """
                Class C
                End Class
                """;

            Func<Task> verify = (security, codeFix) switch
            {
                (false, false) => () => VerifyVB.VerifyAnalyzerAsync(source, token),
                (false, true) => () => VerifyVB.VerifyCodeFixAsync(source, source, token),
                (true, false) => () => VerifyVBSecurity.VerifyAnalyzerAsync(source, token),
                (true, true) => () => VerifyVBSecurity.VerifyCodeFixAsync(source, source, token),
            };

            await Assert.ThrowsAsync<OperationCanceledException>(verify);
        }

        [TestMethod]
        public async Task SecurityRunTestHonorsCancellation()
        {
            using var cancellationSource = CancellationTokenSource.CreateLinkedTokenSource(TestContext.CancellationToken);
            await cancellationSource.CancelAsync();
            var test = new VerifyCSSecurity.Test { TestCode = "class C {}" };

            await Assert.ThrowsAsync<OperationCanceledException>(
                () => VerifyCSSecurity.RunTestAsync(test, cancellationSource.Token));
        }
    }
}
