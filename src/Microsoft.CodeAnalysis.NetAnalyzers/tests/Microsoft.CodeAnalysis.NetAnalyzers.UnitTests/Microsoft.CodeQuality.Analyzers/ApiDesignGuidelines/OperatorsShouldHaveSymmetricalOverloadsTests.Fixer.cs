// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using VerifyCS = Test.Utilities.CSharpCodeFixVerifier<
    Microsoft.CodeQuality.Analyzers.ApiDesignGuidelines.OperatorsShouldHaveSymmetricalOverloadsAnalyzer,
    Microsoft.CodeQuality.Analyzers.ApiDesignGuidelines.OperatorsShouldHaveSymmetricalOverloadsFixer>;
using VerifyVB = Test.Utilities.VisualBasicCodeFixVerifier<
    Microsoft.CodeQuality.Analyzers.ApiDesignGuidelines.OperatorsShouldHaveSymmetricalOverloadsAnalyzer,
    Microsoft.CodeQuality.Analyzers.ApiDesignGuidelines.OperatorsShouldHaveSymmetricalOverloadsFixer>;

namespace Microsoft.CodeQuality.Analyzers.ApiDesignGuidelines.UnitTests
{
    [TestClass]
    public class OperatorsShouldHaveSymmetricalOverloadsFixerTests
    {
        public TestContext TestContext { get; set; }

        [TestMethod]
        public async Task CSharpTestEqualityAsync()
        {
            await VerifyCS.VerifyCodeFixAsync(
                """
                    public class A
                    {
                        public static bool operator{|CS0216:[|==|]|}(A a1, A a2) { return false; }   // error CS0216: The operator requires a matching operator '!=' to also be defined
                    }
                    """, """
    public class A
    {
        public static bool operator==(A a1, A a2) { return false; }   // error CS0216: The operator requires a matching operator '!=' to also be defined

        public static bool operator !=(A a1, A a2)
        {
            return !(a1 == a2);
        }
    }
    """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CSharpTestOverloads1Async()
        {
            await VerifyCS.VerifyCodeFixAsync(
                """
                    public class A
                    {
                        public static bool operator{|CS0216:[|==|]|}(A a1, A a2) { return false; }      // error CS0216: The operator requires a matching operator '!=' to also be defined
                        public static bool operator{|CS0216:[|==|]|}(A a1, bool a2) { return false; }   // error CS0216: The operator requires a matching operator '!=' to also be defined
                    }
                    """, """
    public class A
    {
        public static bool operator==(A a1, A a2) { return false; }      // error CS0216: The operator requires a matching operator '!=' to also be defined

        public static bool operator !=(A a1, A a2)
        {
            return !(a1 == a2);
        }

        public static bool operator==(A a1, bool a2) { return false; }   // error CS0216: The operator requires a matching operator '!=' to also be defined

        public static bool operator !=(A a1, bool a2)
        {
            return !(a1 == a2);
        }
    }
    """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CSharpTestInequalityAsync()
        {
            await VerifyCS.VerifyCodeFixAsync(
                """
                    public class A
                    {
                        public static bool operator{|CS0216:[|!=|]|}(A a1, A a2) { return false; }   // error CS0216: The operator requires a matching operator '==' to also be defined
                    }
                    """, """
    public class A
    {
        public static bool operator!=(A a1, A a2) { return false; }   // error CS0216: The operator requires a matching operator '==' to also be defined

        public static bool operator ==(A a1, A a2)
        {
            return !(a1 != a2);
        }
    }
    """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CSharpTestLessThanAsync()
        {
            await VerifyCS.VerifyCodeFixAsync(
                """
                    public class A
                    {
                        public static bool operator{|CS0216:[|<|]|}(A a1, A a2) { return false; }   // error CS0216: The operator requires a matching operator '>' to also be defined
                    }
                    """, """
    public class A
    {
        public static bool operator<(A a1, A a2) { return false; }   // error CS0216: The operator requires a matching operator '>' to also be defined

        public static bool operator >(A a1, A a2)
        {
            throw new System.NotImplementedException();
        }
    }
    """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CSharpTestLessThanOrEqualAsync()
        {
            await VerifyCS.VerifyCodeFixAsync(
                """
                    public class A
                    {
                        public static bool operator{|CS0216:[|<=|]|}(A a1, A a2) { return false; }   // error CS0216: The operator requires a matching operator '>=' to also be defined
                    }
                    """, """
    public class A
    {
        public static bool operator<=(A a1, A a2) { return false; }   // error CS0216: The operator requires a matching operator '>=' to also be defined

        public static bool operator >=(A a1, A a2)
        {
            throw new System.NotImplementedException();
        }
    }
    """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CSharpTestGreaterThanAsync()
        {
            await VerifyCS.VerifyCodeFixAsync(
                """
                    public class A
                    {
                        public static bool operator{|CS0216:[|>|]|}(A a1, A a2) { return false; }   // error CS0216: The operator requires a matching operator '<' to also be defined
                    }
                    """, """
    public class A
    {
        public static bool operator>(A a1, A a2) { return false; }   // error CS0216: The operator requires a matching operator '<' to also be defined

        public static bool operator <(A a1, A a2)
        {
            throw new System.NotImplementedException();
        }
    }
    """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task CSharpTestGreaterThanOrEqualAsync()
        {
            await VerifyCS.VerifyCodeFixAsync(
                """
                    public class A
                    {
                        public static bool operator{|CS0216:[|>=|]|}(A a1, A a2) { return false; }   // error CS0216: The operator requires a matching operator '<=' to also be defined
                    }
                    """, """
    public class A
    {
        public static bool operator>=(A a1, A a2) { return false; }   // error CS0216: The operator requires a matching operator '<=' to also be defined

        public static bool operator <=(A a1, A a2)
        {
            throw new System.NotImplementedException();
        }
    }
    """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task VisualBasicTestEqualityAsync()
        {
            await VerifyVB.VerifyCodeFixAsync(
                """
                    Public class A
                        public shared operator {|BC33033:[|=|]|}(a1 as A, a2 as A) as boolean   ' error BC33033: Matching '<>' operator is required
                            return false
                        end operator
                    end class
                    """, """
    Public class A
        public shared operator =(a1 as A, a2 as A) as boolean   ' error BC33033: Matching '<>' operator is required
            return false
        end operator

        Public Shared Operator <>(a1 As A, a2 As A) As Boolean
            Return Not a1 = a2
        End Operator
    end class
    """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task VisualBasicTestInequalityAsync()
        {
            await VerifyVB.VerifyCodeFixAsync(
                """
                    Public class A
                        public shared operator {|BC33033:[|<>|]|}(a1 as A, a2 as A) as boolean   ' error BC33033: Matching '=' operator is required
                            return false
                        end operator
                    end class
                    """, """
    Public class A
        public shared operator <>(a1 as A, a2 as A) as boolean   ' error BC33033: Matching '=' operator is required
            return false
        end operator

        Public Shared Operator =(a1 As A, a2 As A) As Boolean
            Return Not a1 <> a2
        End Operator
    end class
    """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task VisualBasicTestLessThanAsync()
        {
            await VerifyVB.VerifyCodeFixAsync(
                """
                    Public class A
                        public shared operator {|BC33033:[|<|]|}(a1 as A, a2 as A) as boolean   ' error BC33033: Matching '>' operator is required
                            return false
                        end operator
                    end class
                    """, """
    Public class A
        public shared operator <(a1 as A, a2 as A) as boolean   ' error BC33033: Matching '>' operator is required
            return false
        end operator

        Public Shared Operator >(a1 As A, a2 As A) As Boolean
            Throw New System.NotImplementedException()
        End Operator
    end class
    """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task VisualBasicTestOverloads1Async()
        {
            await VerifyVB.VerifyCodeFixAsync(
                """
                    Public class A
                        public shared operator {|BC33033:[|=|]|}(a1 as A, a2 as A) as boolean   ' error BC33033: Matching '<>' operator is required
                            return false
                        end operator

                        public shared operator {|BC33033:[|=|]|}(a1 as A, a2 as boolean) as boolean   ' error BC33033: Matching '<>' operator is required
                            return false
                        end operator
                    end class
                    """, """
    Public class A
        public shared operator =(a1 as A, a2 as A) as boolean   ' error BC33033: Matching '<>' operator is required
            return false
        end operator

        Public Shared Operator <>(a1 As A, a2 As A) As Boolean
            Return Not a1 = a2
        End Operator

        public shared operator =(a1 as A, a2 as boolean) as boolean   ' error BC33033: Matching '<>' operator is required
            return false
        end operator

        Public Shared Operator <>(a1 As A, a2 As Boolean) As Boolean
            Return Not a1 = a2
        End Operator
    end class
    """, TestContext.CancellationToken);
        }
    }
}