// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using Microsoft.CodeAnalysis.Testing;
using VerifyCS = Test.Utilities.CSharpCodeFixVerifier<
    Microsoft.NetCore.Analyzers.Runtime.TestForNaNCorrectlyAnalyzer,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;
using VerifyVB = Test.Utilities.VisualBasicCodeFixVerifier<
    Microsoft.NetCore.Analyzers.Runtime.TestForNaNCorrectlyAnalyzer,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;

namespace Microsoft.NetCore.Analyzers.Runtime.UnitTests
{
    [TestClass]
    public class TestForNaNCorrectlyTests
    {
        public TestContext TestContext { get; set; }

        [TestMethod]
        public async Task CSharpDiagnosticForEqualityWithFloatNaNAsync()
        {
            var code = """

                public class A
                {
                    public bool Compare(float f)
                    {
                        return f == float.NaN;
                    }
                }

                """;
            await VerifyCS.VerifyAnalyzerAsync(code, TestContext.CancellationToken, GetCSharpResultAt(6, 16));
        }

        [TestMethod]
        public async Task BasicDiagnosticForEqualityWithFloatNaNAsync()
        {
            var code = """

                Public Class A
                    Public Function Compare(f As Single) As Boolean
                        Return f = Single.NaN
                    End Function
                End Class

                """;
            await VerifyVB.VerifyAnalyzerAsync(code, TestContext.CancellationToken, GetBasicResultAt(4, 16));
        }

        [TestMethod]
        public async Task CSharpDiagnosticForInequalityWithFloatNaNAsync()
        {
            var code = """

                public class A
                {
                    public bool Compare(float f)
                    {
                        return f != float.NaN;
                    }
                }

                """;
            await VerifyCS.VerifyAnalyzerAsync(code, TestContext.CancellationToken, GetCSharpResultAt(6, 16));
        }

        [TestMethod]
        public async Task BasicDiagnosticForInEqualityWithFloatNaNAsync()
        {
            var code = """

                Public Class A
                    Public Function Compare(f As Single) As Boolean
                        Return f <> Single.NaN
                    End Function
                End Class

                """;
            await VerifyVB.VerifyAnalyzerAsync(code, TestContext.CancellationToken, GetBasicResultAt(4, 16));
        }

        [TestMethod]
        public async Task CSharpDiagnosticForGreaterThanFloatNaNAsync()
        {
            var code = """

                public class A
                {
                    public bool Compare(float f)
                    {
                        return f > float.NaN;
                    }
                }

                """;
            await VerifyCS.VerifyAnalyzerAsync(code, TestContext.CancellationToken, GetCSharpResultAt(6, 16));
        }

        [TestMethod]
        public async Task BasicDiagnosticForGreaterThanFloatNaNAsync()
        {
            var code = """

                Public Class A
                    Public Function Compare(f As Single) As Boolean
                        Return f > Single.NaN
                    End Function
                End Class

                """;
            await VerifyVB.VerifyAnalyzerAsync(code, TestContext.CancellationToken, GetBasicResultAt(4, 16));
        }

        [TestMethod]
        public async Task CSharpDiagnosticForGreaterThanOrEqualToFloatNaNAsync()
        {
            var code = """

                public class A
                {
                    public bool Compare(float f)
                    {
                        return f >= float.NaN;
                    }
                }

                """;
            await VerifyCS.VerifyAnalyzerAsync(code, TestContext.CancellationToken, GetCSharpResultAt(6, 16));
        }

        [TestMethod]
        public async Task BasicDiagnosticForGreaterThanOrEqualToFloatNaNAsync()
        {
            var code = """

                Public Class A
                    Public Function Compare(f As Single) As Boolean
                        Return f >= Single.NaN
                    End Function
                End Class

                """;
            await VerifyVB.VerifyAnalyzerAsync(code, TestContext.CancellationToken, GetBasicResultAt(4, 16));
        }

        [TestMethod]
        public async Task CSharpDiagnosticForLessThanFloatNaNAsync()
        {
            var code = """

                public class A
                {
                    public bool Compare(float f)
                    {
                        return f < float.NaN;
                    }
                }

                """;
            await VerifyCS.VerifyAnalyzerAsync(code, TestContext.CancellationToken, GetCSharpResultAt(6, 16));
        }

        [TestMethod]
        public async Task BasicDiagnosticForLessThanFloatNaNAsync()
        {
            var code = """

                Public Class A
                    Public Function Compare(f As Single) As Boolean
                        Return f < Single.NaN
                    End Function
                End Class

                """;
            await VerifyVB.VerifyAnalyzerAsync(code, TestContext.CancellationToken, GetBasicResultAt(4, 16));
        }

        [TestMethod]
        public async Task CSharpDiagnosticForLessThanOrEqualToFloatNaNAsync()
        {
            var code = """

                public class A
                {
                    public bool Compare(float f)
                    {
                        return f <= float.NaN;
                    }
                }

                """;
            await VerifyCS.VerifyAnalyzerAsync(code, TestContext.CancellationToken, GetCSharpResultAt(6, 16));
        }

        [TestMethod]
        public async Task BasicDiagnosticForLessThanOrEqualToFloatNaNAsync()
        {
            var code = """

                Public Class A
                    Public Function Compare(f As Single) As Boolean
                        Return f <= Single.NaN
                    End Function
                End Class

                """;
            await VerifyVB.VerifyAnalyzerAsync(code, TestContext.CancellationToken, GetBasicResultAt(4, 16));
        }

        [TestMethod]
        public async Task CSharpDiagnosticForComparisonWithDoubleNaNAsync()
        {
            var code = """

                public class A
                {
                    public bool Compare(double d)
                    {
                        return d == double.NaN;
                    }
                }

                """;
            await VerifyCS.VerifyAnalyzerAsync(code, TestContext.CancellationToken, GetCSharpResultAt(6, 16));
        }

        [TestMethod]
        public async Task BasicDiagnosticForComparisonWithDoubleNaNAsync()
        {
            var code = """

                Public Class A
                    Public Function Compare(d As Double) As Boolean
                        Return d < Double.NaN
                    End Function
                End Class

                """;
            await VerifyVB.VerifyAnalyzerAsync(code, TestContext.CancellationToken, GetBasicResultAt(4, 16));
        }

        [TestMethod]
        public async Task CSharpDiagnosticForComparisonWithNaNOnLeftAsync()
        {
            var code = """

                public class A
                {
                    public bool Compare(double d)
                    {
                        return double.NaN == d;
                    }
                }

                """;
            await VerifyCS.VerifyAnalyzerAsync(code, TestContext.CancellationToken, GetCSharpResultAt(6, 16));
        }

        [TestMethod]
        public async Task BasicDiagnosticForComparisonWithNaNOnLeftAsync()
        {
            var code = """

                Public Class A
                    Public Function Compare(d As Double) As Boolean
                        Return Double.NaN = d
                    End Function
                End Class

                """;
            await VerifyVB.VerifyAnalyzerAsync(code, TestContext.CancellationToken, GetBasicResultAt(4, 16));
        }

        [TestMethod]
        public async Task CSharpNoDiagnosticForComparisonWithBadExpressionAsync()
        {
            var code = """
                public class A
                {
                    public bool Compare(float f)
                    {
                        return f == float.{|CS0117:NbN|}; // Misspelled.
                    }
                }
                """;
            await VerifyCS.VerifyAnalyzerAsync(code, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task BasicNoDiagnosticForComparisonWithBadExpressionAsync()
        {
            var code = """
                Public Class A
                    Public Function Compare(f As Single) As Boolean
                        Return f = {|BC30456:Single.NbN|}   ' Misspelled
                    End Function
                End Class
                """;
            await VerifyVB.VerifyAnalyzerAsync(code, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CSharpNoDiagnosticForComparisonWithFunctionReturningNaNAsync()
        {
            var code = """
                public class A
                {
                    public bool Compare(float f)
                    {
                        return f == NaNFunc();
                    }

                    private float NaNFunc()
                    {
                        return float.NaN;
                    }
                }
                """;
            await VerifyCS.VerifyAnalyzerAsync(code, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task BasicNoDiagnosticForComparisonWithFunctionReturningNaNAsync()
        {
            var code = """
                Public Class A
                    Public Function Compare(f As Single) As Boolean
                        Return f = NaNFunc()
                    End Function

                    Private Function NaNFunc() As Single
                        Return Single.NaN
                    End Function
                End Class
                """;
            await VerifyVB.VerifyAnalyzerAsync(code, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CSharpNoDiagnosticForEqualityWithNonNaNAsync()
        {
            var code = """
                public class A
                {
                    public bool Compare(float f)
                    {
                        return f == 1.0;
                    }
                }
                """;
            await VerifyCS.VerifyAnalyzerAsync(code, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task BasicNoDiagnosticForEqualityWithNonNaNAsync()
        {
            var code = """
                Public Class A
                    Public Function Compare(f As Single) As Boolean
                        Return f = 1.0
                    End Function
                End Class
                """;
            await VerifyVB.VerifyAnalyzerAsync(code, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CSharpNoDiagnosticForNonComparisonOperationWithNaNAsync()
        {
            var code = """
                public class A
                {
                    public float OperateOn(float f)
                    {
                        return f + float.NaN;
                    }
                }
                """;
            await VerifyCS.VerifyAnalyzerAsync(code, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task BasicNoDiagnosticForNonComparisonOperationWithNonNaNAsync()
        {
            var code = """
                Public Class A
                    Public Function OperateOn(f As Single) As Single
                        Return f + Single.NaN
                    End Function
                End Class
                """;
            await VerifyVB.VerifyAnalyzerAsync(code, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CSharpOnlyOneDiagnosticForComparisonWithNaNOnBothSidesAsync()
        {
            var code = """

                public class A
                {
                    public bool Compare()
                    {
                        return float.NaN == float.NaN;
                    }
                }

                """;
            await VerifyCS.VerifyAnalyzerAsync(code, TestContext.CancellationToken, GetCSharpResultAt(6, 16));
        }

        [TestMethod]
        public async Task BasicOnlyOneDiagnosticForComparisonWithNonNaNOnBothSidesAsync()
        {
            var code = """

                Public Class A
                    Public Function Compare() As Boolean
                        Return Single.NaN = Single.NaN
                    End Function
                End Class

                """;
            await VerifyVB.VerifyAnalyzerAsync(code, TestContext.CancellationToken, GetBasicResultAt(4, 16));
        }

        // At @srivatsn's suggestion, here are a few tests that verify that the operation
        // tree is correct when the comparison occurs in syntactic constructs other than
        // a function return value. Of course we can't be exhaustive about this, and these
        // tests are really more about the correctness of the operation tree -- ensuring
        // that "binary operator expressions" are present in places we expect them to be --
        // than they are about the correctness of our treatment of these expressions once
        // we find them.
        [TestMethod]
        public async Task CSharpDiagnosticForComparisonWithNaNInFunctionArgumentAsync()
        {
            var code = """

                public class A
                {
                    float _n = 42.0F;

                    public void F()
                    {
                        G(_n == float.NaN);
                    }

                    public void G(bool comparison) {}
                }

                """;
            await VerifyCS.VerifyAnalyzerAsync(code, TestContext.CancellationToken, GetCSharpResultAt(8, 11));
        }

        [TestMethod]
        public async Task BasicDiagnosticForComparisonWithNaNInFunctionArgumentAsync()
        {
            var code = """

                Public Class A
                    Private _n As Single = 42.0F

                    Public Sub F()
                        G(_n = Single.NaN)
                    End Sub

                    Public Sub G(comparison As Boolean)
                    End Sub
                End Class

                """;
            await VerifyVB.VerifyAnalyzerAsync(code, TestContext.CancellationToken, GetBasicResultAt(6, 11));
        }

        [TestMethod]
        public async Task CSharpDiagnosticForComparisonWithNaNInTernaryOperatorAsync()
        {
            var code = """

                public class A
                {
                    float _n = 42.0F;

                    public int F()
                    {
                        return _n == float.NaN ? 1 : 0;
                    }
                }

                """;
            await VerifyCS.VerifyAnalyzerAsync(code, TestContext.CancellationToken, GetCSharpResultAt(8, 16));
        }

        [TestMethod]
        public async Task BasicDiagnosticForComparisonWithNaNInIfOperatorAsync()
        {
            // VB doesn't have the ternary operator, but we add this test for symmetry.
            var code = """

                Public Class A
                    Private _n As Single = 42.0F

                    Public Function F() As Integer
                        Return If(_n = Single.NaN, 1, 0)
                    End Function
                End Class

                """;
            await VerifyVB.VerifyAnalyzerAsync(code, TestContext.CancellationToken, GetBasicResultAt(6, 19));
        }

        [TestMethod]
        public async Task CSharpDiagnosticForComparisonWithNaNInThrowStatementAsync()
        {
            var code = """

                public class A
                {
                    float _n = 42.0F;

                    public void F()
                    {
                        throw _n != float.NaN ? new System.Exception() : new System.ArgumentException();
                    }
                }

                """;
            await VerifyCS.VerifyAnalyzerAsync(code, TestContext.CancellationToken, GetCSharpResultAt(8, 15));
        }

        [TestMethod]
        public async Task CSharpDiagnosticForComparisonWithNaNInCatchFilterClauseAsync()
        {
            var code = """

                using System;

                public class A
                {
                    float _n = 42.0F;

                    public void F()
                    {
                        try
                        {
                        }
                        catch (Exception ex) when (_n != float.NaN)
                        {
                        }
                    }
                }

                """;
            await VerifyCS.VerifyAnalyzerAsync(code, TestContext.CancellationToken, GetCSharpResultAt(13, 36));
        }

        [TestMethod]
        public async Task CSharpDiagnosticForComparisonWithNaNInYieldReturnStatementAsync()
        {
            var code = """

                using System.Collections.Generic;

                public class A
                {
                    float _n = 42.0F;

                    public IEnumerable<bool> F()
                    {
                        yield return _n != float.NaN;
                    }
                }

                """;
            await VerifyCS.VerifyAnalyzerAsync(code, TestContext.CancellationToken, GetCSharpResultAt(10, 22));
        }

        [TestMethod]
        public async Task CSharpDiagnosticForComparisonWithNaNInSwitchStatementAsync()
        {
            var code = """

                public class A
                {
                    float _n = 42.0F;

                    public void F()
                    {
                        switch (_n != float.NaN)
                        {
                            default:
                                throw new System.NotImplementedException();
                        }
                    }
                }

                """;
            await VerifyCS.VerifyAnalyzerAsync(code, TestContext.CancellationToken, GetCSharpResultAt(8, 17));
        }

        [TestMethod]
        public async Task CSharpDiagnosticForComparisonWithNaNInForLoopAsync()
        {
            var code = """

                public class A
                {
                    float _n = 42.0F;

                    public void F()
                    {
                        for (; _n != float.NaN; )
                        {
                            throw new System.Exception();
                        }
                    }
                }

                """;
            await VerifyCS.VerifyAnalyzerAsync(code, TestContext.CancellationToken, GetCSharpResultAt(8, 16));
        }

        [TestMethod]
        public async Task CSharpDiagnosticForComparisonWithNaNInWhileLoopAsync()
        {
            var code = """

                public class A
                {
                    float _n = 42.0F;

                    public void F()
                    {
                        while (_n != float.NaN)
                        {
                        }
                    }
                }

                """;
            await VerifyCS.VerifyAnalyzerAsync(code, TestContext.CancellationToken, GetCSharpResultAt(8, 16));
        }

        [TestMethod]
        public async Task CSharpDiagnosticForComparisonWithNaNInDoWhileLoopAsync()
        {
            var code = """

                public class A
                {
                    float _n = 42.0F;

                    public void F()
                    {
                        do
                        {
                        }
                        while (_n != float.NaN);
                    }
                }

                """;
            await VerifyCS.VerifyAnalyzerAsync(code, TestContext.CancellationToken, GetCSharpResultAt(11, 16));
        }

        private static DiagnosticResult GetCSharpResultAt(int line, int column)
#pragma warning disable RS0030 // Do not use banned APIs
            => VerifyCS.Diagnostic()
                .WithLocation(line, column);
#pragma warning restore RS0030 // Do not use banned APIs

        private static DiagnosticResult GetBasicResultAt(int line, int column)
#pragma warning disable RS0030 // Do not use banned APIs
            => VerifyVB.Diagnostic()
                .WithLocation(line, column);
#pragma warning restore RS0030 // Do not use banned APIs
    }
}