// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using VerifyCS = Test.Utilities.CSharpCodeFixVerifier<
    Microsoft.CodeQuality.Analyzers.QualityGuidelines.RethrowToPreserveStackDetailsAnalyzer,
    Microsoft.CodeQuality.Analyzers.QualityGuidelines.RethrowToPreserveStackDetailsFixer>;
using VerifyVB = Test.Utilities.VisualBasicCodeFixVerifier<
    Microsoft.CodeQuality.Analyzers.QualityGuidelines.RethrowToPreserveStackDetailsAnalyzer,
    Microsoft.CodeQuality.Analyzers.QualityGuidelines.RethrowToPreserveStackDetailsFixer>;

namespace Microsoft.CodeQuality.Analyzers.UnitTests.QualityGuidelines
{
    [TestClass]
    public class RethrowToPreserveStackDetailsTests
    {
        public TestContext TestContext { get; set; }

        [TestMethod]
        public async Task TestCSharp_RethrowExplicitlyToThrowImplicitlyAsync()
        {
            await VerifyCS.VerifyCodeFixAsync(
#pragma warning disable RS0030 // Do not use banned APIs
"""

    using System;

    class Program
    {
        void CatchAndRethrowExplicitly()
        {
            try
            {
                ThrowException();
            }
            catch (ArithmeticException e)
            {
                throw e; //Some comments
            }
        }

        void ThrowException()
        {
            throw new ArithmeticException();
        }
    }
    """, VerifyCS.Diagnostic().WithLocation(14, 13),
#pragma warning restore RS0030 // Do not use banned APIs
"""

    using System;

    class Program
    {
        void CatchAndRethrowExplicitly()
        {
            try
            {
                ThrowException();
            }
            catch (ArithmeticException e)
            {
                throw; //Some comments
            }
        }

        void ThrowException()
        {
            throw new ArithmeticException();
        }
    }
    """, TestContext.CancellationToken);
        }
        [TestMethod]
        public async Task TestBasic_RethrowExplicitlyToThrowImplicitlyAsync()
        {
            await VerifyVB.VerifyCodeFixAsync(
#pragma warning disable RS0030 // Do not use banned APIs
"""

    Imports System
    Class Program
        Sub CatchAndRethrowExplicitly()
            Try
                Throw New ArithmeticException()
            Catch e As ArithmeticException
                Throw e 'Some comment
            End Try
        End Sub
    End Class

    """, VerifyVB.Diagnostic().WithLocation(8, 13),
#pragma warning restore RS0030 // Do not use banned APIs
    """

        Imports System
        Class Program
            Sub CatchAndRethrowExplicitly()
                Try
                    Throw New ArithmeticException()
                Catch e As ArithmeticException
                    Throw 'Some comment
                End Try
            End Sub
        End Class

        """, TestContext.CancellationToken
    );
        }

        [TestMethod]
        public async Task TestCSharp_MultipleCatchClauses_FixAllRewritesEveryRethrowAsync()
        {
            await VerifyCS.VerifyCodeFixAsync(
"""
    using System;
    class Program
    {
        void CatchAndRethrowExplicitly()
        {
            try
            {
                throw new ArithmeticException();
            }
            catch (ArithmeticException e)
            {
                [|throw e;|]
            }
            catch (Exception e)
            {
                [|throw e;|]
            }
        }
    }
    """,
"""
    using System;
    class Program
    {
        void CatchAndRethrowExplicitly()
        {
            try
            {
                throw new ArithmeticException();
            }
            catch (ArithmeticException e)
            {
                throw;
            }
            catch (Exception e)
            {
                throw;
            }
        }
    }
    """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task TestBasic_MultipleCatchClauses_FixAllRewritesEveryRethrowAsync()
        {
            await VerifyVB.VerifyCodeFixAsync(
"""
    Imports System
    Class Program
        Sub CatchAndRethrowExplicitly()
            Try
                Throw New ArithmeticException()
            Catch e As ArithmeticException
                [|Throw e|]
            Catch ex As Exception
                [|Throw ex|]
            End Try
        End Sub
    End Class
    """,
"""
    Imports System
    Class Program
        Sub CatchAndRethrowExplicitly()
            Try
                Throw New ArithmeticException()
            Catch e As ArithmeticException
                Throw
            Catch ex As Exception
                Throw
            End Try
        End Sub
    End Class
    """, TestContext.CancellationToken);
        }
    }
}

