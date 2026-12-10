// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis.Operations;
using Microsoft.NetCore.CSharp.Analyzers.Performance;
using Microsoft.NetCore.VisualBasic.Analyzers.Performance;
using VerifyCS = Test.Utilities.CSharpCodeFixVerifier<
    Microsoft.NetCore.Analyzers.Performance.UseCountProperlyAnalyzer,
    Microsoft.NetCore.CSharp.Analyzers.Performance.CSharpPreferIsEmptyOverCountFixer>;

using VerifyVB = Test.Utilities.VisualBasicCodeFixVerifier<
    Microsoft.NetCore.Analyzers.Performance.UseCountProperlyAnalyzer,
    Microsoft.NetCore.VisualBasic.Analyzers.Performance.BasicPreferIsEmptyOverCountFixer>;

namespace Microsoft.NetCore.Analyzers.Performance.UnitTests
{
    [TestClass]
    public class PreferIsEmptyOverCountTests
    {
        public TestContext TestContext { get; set; }

        private const string Count = nameof(Count);
        private const string IsEmpty = nameof(IsEmpty);

        private static string CreateCsSnippet(string condition) => $$"""

            public class Test
            {
                private System.Collections.Concurrent.ConcurrentDictionary<string, string> _concurrent;
                public bool DummyProperty => {{condition}};
            }

            """;

        private static string CreateVbSnippet(string condition) => $$"""

            Public Class Test
                Private _concurrent As System.Collections.Concurrent.ConcurrentDictionary(Of string, string)
                Public ReadOnly Property DummyProperty As Boolean
                    Get
                        Return {{condition}}
                    End Get
                End Property
            End Class

            """;

        [TestMethod]
        public async Task CSharpSimpleCaseAsync()
        {
            string csInput = """

                using System;
                using System.Collections.Concurrent;

                public class Test
                {
                    private ConcurrentDictionary<string, string> _myDictionary;
                    public ConcurrentDictionary<string, string> MyDictionary
                    {
                        get => _myDictionary;
                        set
                        {
                            if (value == null || value.Count == 0)
                            {
                                throw new ArgumentException(nameof(value));
                            }
                            _myDictionary = value;
                        }
                    }
                }

                """;

            string csFix = """

                using System;
                using System.Collections.Concurrent;

                public class Test
                {
                    private ConcurrentDictionary<string, string> _myDictionary;
                    public ConcurrentDictionary<string, string> MyDictionary
                    {
                        get => _myDictionary;
                        set
                        {
                            if (value == null || value.IsEmpty)
                            {
                                throw new ArgumentException(nameof(value));
                            }
                            _myDictionary = value;
                        }
                    }
                }

                """;
            await VerifyCS.VerifyCodeFixAsync(
                csInput,
                VerifyCS.Diagnostic(UseCountProperlyAnalyzer.s_rule_CA1836).WithSpan(13, 34, 13, 50),
                csFix, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task BasicSimpleCaseAsync()
        {
            string vbInput = """

                Imports System
                Imports System.Collections.Concurrent

                Public Class Test
                    Private _myDictionary As ConcurrentDictionary(Of String, String)

                    Public Property MyDictionary As ConcurrentDictionary(Of String, String)
                        Get
                            Return _myDictionary
                        End Get
                        Set(ByVal value As ConcurrentDictionary(Of String, String))

                            If value Is Nothing OrElse value.Count = 0 Then
                                Throw New ArgumentException(NameOf(value))
                            End If

                            _myDictionary = value
                        End Set
                    End Property
                End Class

                """;

            string vbFix = """

                Imports System
                Imports System.Collections.Concurrent

                Public Class Test
                    Private _myDictionary As ConcurrentDictionary(Of String, String)

                    Public Property MyDictionary As ConcurrentDictionary(Of String, String)
                        Get
                            Return _myDictionary
                        End Get
                        Set(ByVal value As ConcurrentDictionary(Of String, String))

                            If value Is Nothing OrElse value.IsEmpty Then
                                Throw New ArgumentException(NameOf(value))
                            End If

                            _myDictionary = value
                        End Set
                    End Property
                End Class

                """;
            await VerifyVB.VerifyCodeFixAsync(
                vbInput,
                VerifyVB.Diagnostic(UseCountProperlyAnalyzer.s_rule_CA1836).WithSpan(14, 40, 14, 55),
                vbFix, TestContext.CancellationToken);
        }

        [TestMethod]
        [DataRow("(_concurrent.Count) > 0", "!_concurrent.IsEmpty")]
        [DataRow("_concurrent.Count > (0)", "!_concurrent.IsEmpty")]
        [DataRow("(_concurrent.Count) > (0)", "!_concurrent.IsEmpty")]
        [DataRow("((_concurrent).Count) > (0)", "!(_concurrent).IsEmpty")]
        public async Task CSharpTestFixOnParenthesesAsync(string condition, string expectedFix)
        {
            string input = CreateCsSnippet(condition);
            string fix = CreateCsSnippet(expectedFix);

            await VerifyCS.VerifyCodeFixAsync(
                 input,
                 VerifyCS.Diagnostic(UseCountProperlyAnalyzer.s_rule_CA1836).WithSpan(5, 34, 5, 34 + condition.Length),
                 fix, TestContext.CancellationToken);
        }

        [TestMethod]
        [DataRow("(_concurrent.Count) > 0", "Not _concurrent.IsEmpty")]
        [DataRow("_concurrent.Count > (0)", "Not _concurrent.IsEmpty")]
        [DataRow("(_concurrent.Count) > (0)", "Not _concurrent.IsEmpty")]
        // TODO: Reduce suggested fix to avoid special casing here.
        [DataRow("((_concurrent).Count) > (0)", "Not (_concurrent).IsEmpty")]
        public async Task BasicTestFixOnParenthesesAsync(string condition, string expectedFix)
        {
            string input = CreateVbSnippet(condition);
            string fix = CreateVbSnippet(expectedFix);

            await VerifyVB.VerifyCodeFixAsync(
                 input,
                 VerifyVB.Diagnostic(UseCountProperlyAnalyzer.s_rule_CA1836).WithSpan(6, 20, 6, 20 + condition.Length),
                 fix, TestContext.CancellationToken);
        }

        [TestMethod]
        [DataRow("queue.Count > 0", true)]
        [DataRow("(queue.Count) > 0", true)]
        [DataRow("queue.Count > (0)", true)]
        [DataRow("queue.Count() == 0", false)]
        [DataRow("(queue.Count()) == 0", false)]
        [DataRow("queue.Count() == (0)", false)]
        [DataRow("queue.Count.Equals(0)", false)]
        [DataRow("0.Equals(queue.Count)", false)]
        [DataRow("queue.Count().Equals(0)", false)]
        [DataRow("0.Equals(queue.Count())", false)]
        public async Task CSharpTestExpressionAsArgumentAsync(string expression, bool negate)
            => await VerifyCS.VerifyCodeFixAsync(
    $$"""
        using System;
        using System.Linq;

        public class Test
        {
            public static void TakeBool(bool isEmpty) { }
            public static void M(System.Collections.Concurrent.ConcurrentQueue<int> queue) => TakeBool({{expression}});
        }
        """,
#pragma warning disable RS0030 // Do not use banned APIs
                VerifyCS.Diagnostic(UseCountProperlyAnalyzer.s_rule_CA1836).WithLocation(7, 96),
#pragma warning restore RS0030 // Do not use banned APIs
    $$"""
        using System;
        using System.Linq;

        public class Test
        {
            public static void TakeBool(bool isEmpty) { }
            public static void M(System.Collections.Concurrent.ConcurrentQueue<int> queue) => TakeBool({{(negate ? "!" : "")}}queue.IsEmpty);
        }
        """, TestContext.CancellationToken);

        [TestMethod]
        [DataRow("(uint)_concurrent.Count > 0", true)]
        [DataRow("(uint)_concurrent.Count == 0", false)]
        [DataRow("((uint)_concurrent.Count).Equals(0)", false)]
        [DataRow("0.Equals((uint)_concurrent.Count)", false)]
        public async Task CSharpTestCastExpressionAsync(string expression, bool negate)
            => await VerifyCS.VerifyCodeFixAsync(
                CreateCsSnippet(expression),
#pragma warning disable RS0030 // Do not use banned APIs
                VerifyCS.Diagnostic(UseCountProperlyAnalyzer.s_rule_CA1836).WithLocation(5, 34),
#pragma warning restore RS0030 // Do not use banned APIs
                CreateCsSnippet($"{(negate ? "!" : "")}_concurrent.IsEmpty"), TestContext.CancellationToken);

        [TestMethod]
        [DataRow("CType(_concurrent.Count, UInteger) > 0", true)]
        [DataRow("CType(_concurrent.Count, UInteger) = 0", false)]
        [DataRow("CType(_concurrent.Count, UInteger).Equals(0)", false)]
        [DataRow("0.Equals(CType(_concurrent.Count, UInteger))", false)]
        public async Task BasicTestCastExpressionAsync(string expression, bool negate)
            => await VerifyVB.VerifyCodeFixAsync(
                CreateVbSnippet(expression),
#pragma warning disable RS0030 // Do not use banned APIs
                VerifyVB.Diagnostic(UseCountProperlyAnalyzer.s_rule_CA1836).WithLocation(6, 20),
#pragma warning restore RS0030 // Do not use banned APIs
                CreateVbSnippet($"{(negate ? "Not " : "")}_concurrent.IsEmpty"), TestContext.CancellationToken);

        [TestMethod]
        [DataRow("queue.Count > 0", true)]
        [DataRow("(queue.Count) > 0", true)]
        [DataRow("queue.Count > (0)", true)]
        [DataRow("queue.Count() = 0", false)]
        [DataRow("(queue.Count()) = 0", false)]
        [DataRow("queue.Count() = (0)", false)]
        [DataRow("queue.Count.Equals(0)", false)]
        [DataRow("0.Equals(queue.Count)", false)]
        [DataRow("queue.Count().Equals(0)", false)]
        [DataRow("0.Equals(queue.Count())", false)]
        public async Task BasicTestExpressionAsArgumentAsync(string expression, bool negate)
            => await VerifyVB.VerifyCodeFixAsync(
    $"""
        Imports System
        Imports System.Linq

        Public Class Test
            Public Shared Sub TakeBool(ByVal isEmpty As Boolean)
            End Sub

            Public Shared Sub M(ByVal queue As System.Collections.Concurrent.ConcurrentQueue(Of Integer))
                TakeBool({expression})
            End Sub
        End Class
        """,
#pragma warning disable RS0030 // Do not use banned APIs
                VerifyVB.Diagnostic(UseCountProperlyAnalyzer.s_rule_CA1836).WithLocation(9, 18),
#pragma warning restore RS0030 // Do not use banned APIs
    $"""
        Imports System
        Imports System.Linq

        Public Class Test
            Public Shared Sub TakeBool(ByVal isEmpty As Boolean)
            End Sub

            Public Shared Sub M(ByVal queue As System.Collections.Concurrent.ConcurrentQueue(Of Integer))
                TakeBool({(negate ? "Not " : "")}queue.IsEmpty)
            End Sub
        End Class
        """, TestContext.CancellationToken);

        [TestMethod, Ignore("Removed default support for all types but this scenario can be useful for .editorconfig")]
        [DataRow(false)]
        [DataRow(true)]
        public async Task CSharpTestIsEmptyGetter_NoDiagnosisAsync(bool useThis)
            => await VerifyCS.VerifyAnalyzerAsync(
$$"""
    class MyIntList
    {
        private System.Collections.Generic.List<int> _list;

        public bool IsEmpty {
            get {
                return {{(useThis ? "this." : "")}}Count == 0;
            }
        }
        public int Count => _list.Count;
    }
    """, TestContext.CancellationToken);

        [TestMethod, Ignore("Removed default support for all types but this scenario can be useful for .editorconfig")]
        [DataRow(false)]
        [DataRow(true)]
        public async Task BasicTestIsEmptyGetter_NoDiagnosisAsync(bool useMe)
            => await VerifyVB.VerifyAnalyzerAsync(
$"""
    Class MyIntList
        Private _list As System.Collections.Generic.List(Of Integer)
        Public ReadOnly Property IsEmpty As Boolean
            Get
                Return {(useMe ? "Me." : "")}Count = 0
            End Get
        End Property
        Public ReadOnly Property Count As Integer
            Get
                Return _list.Count
            End Get
        End Property
    End Class
    """, TestContext.CancellationToken);

        [TestMethod]
        public async Task CSharpTestIsEmptyGetter_AsLambda_NoDiagnosisAsync()
            => await VerifyCS.VerifyAnalyzerAsync(
"""
    class MyIntList
    {
        private System.Collections.Generic.List<int> _list;

        public bool IsEmpty => Count == 0;
        public int Count => _list.Count;
    }
    """, TestContext.CancellationToken);

        [TestMethod]
        public async Task CSharpTestIsEmptyGetter_WithLinq_NoDiagnosisAsync()
            => await VerifyCS.VerifyAnalyzerAsync(
"""
    using System.Collections;
    using System.Collections.Generic;
    using System.Linq;

    class MyIntList : IEnumerable<int>
    {
        public bool IsEmpty => this.Count() == 0;

        public IEnumerator<int> GetEnumerator() => default;
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
    """, TestContext.CancellationToken,
// Fallback on CA1827.
#pragma warning disable RS0030 // Do not use banned APIs
VerifyCS.Diagnostic(UseCountProperlyAnalyzer.s_rule_CA1827).WithLocation(7, 28).WithArguments("Count"));
#pragma warning restore RS0030 // Do not use banned APIs

        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public async Task BasicTestIsEmptyGetter_WithLinq_NoDiagnosisAsync(bool useMe)
            => await VerifyVB.VerifyAnalyzerAsync(
$"""
    Imports System.Collections
    Imports System.Collections.Generic
    Imports System.Linq

    Class MyIntList
        Implements IEnumerable(Of Integer)
        Public ReadOnly Property IsEmpty As Boolean
            Get
                Return {(useMe ? "Me." : "")}Count() = 0
            End Get
        End Property

        Public Function GetEnumerator() As IEnumerator(Of Integer) Implements IEnumerable(Of Integer).GetEnumerator
            Return Nothing
        End Function

        Private Function IEnumerable_GetEnumerator() As IEnumerator Implements IEnumerable.GetEnumerator
            Return GetEnumerator()
        End Function
    End Class
    """, TestContext.CancellationToken,
// Fallback on CA1827.
#pragma warning disable RS0030 // Do not use banned APIs
VerifyVB.Diagnostic(UseCountProperlyAnalyzer.s_rule_CA1827).WithLocation(9, 20).WithArguments("Count"));
#pragma warning restore RS0030 // Do not use banned APIs

        [TestMethod]
        public async Task CSharpTestIsEmptyGetter_NoThis_FixedAsync()
            => await VerifyCS.VerifyCodeFixAsync(
"""
    class MyStringIntDictionary
    {
        private System.Collections.Concurrent.ConcurrentDictionary<string, int> _dictionary;

        public bool IsEmpty => _dictionary.Count == 0;
    }
    """,
#pragma warning disable RS0030 // Do not use banned APIs
VerifyCS.Diagnostic(UseCountProperlyAnalyzer.s_rule_CA1836).WithLocation(5, 28),
#pragma warning restore RS0030 // Do not use banned APIs
"""
    class MyStringIntDictionary
    {
        private System.Collections.Concurrent.ConcurrentDictionary<string, int> _dictionary;

        public bool IsEmpty => _dictionary.IsEmpty;
    }
    """, TestContext.CancellationToken);

        [TestMethod]
        public async Task BasicTestIsEmptyGetter_NoThis_FixedAsync()
            => await VerifyVB.VerifyCodeFixAsync(
"""
    Class MyStringIntDictionary
        Private _dictionary As System.Collections.Concurrent.ConcurrentDictionary(Of String, Integer)
        Public ReadOnly Property IsEmpty As Boolean
            Get
                Return _dictionary.Count = 0
            End Get
        End Property
    End Class
    """,
#pragma warning disable RS0030 // Do not use banned APIs
VerifyVB.Diagnostic(UseCountProperlyAnalyzer.s_rule_CA1836).WithLocation(5, 20),
#pragma warning restore RS0030 // Do not use banned APIs
"""
    Class MyStringIntDictionary
        Private _dictionary As System.Collections.Concurrent.ConcurrentDictionary(Of String, Integer)
        Public ReadOnly Property IsEmpty As Boolean
            Get
                Return _dictionary.IsEmpty
            End Get
        End Property
    End Class
    """, TestContext.CancellationToken);

        [TestMethod]
        public async Task CSharpTestWhitespaceTriviaAsync()
            => await VerifyCS.VerifyCodeFixAsync(
$$"""
    class C
    {
        private System.Collections.Concurrent.ConcurrentDictionary<string, int> _dictionary;
        public int GetLength() => _dictionary.Count == 0
            ? 0 :
            _dictionary.Count;
    }
    """,
#pragma warning disable RS0030 // Do not use banned APIs
VerifyCS.Diagnostic(UseCountProperlyAnalyzer.s_rule_CA1836).WithLocation(4, 31),
#pragma warning restore RS0030 // Do not use banned APIs
"""
    class C
    {
        private System.Collections.Concurrent.ConcurrentDictionary<string, int> _dictionary;
        public int GetLength() => _dictionary.IsEmpty
            ? 0 :
            _dictionary.Count;
    }
    """, TestContext.CancellationToken);

        [TestMethod]
        public async Task CSharpTest_NestedCount_FixAllRewritesBothAsync()
            => await VerifyCS.VerifyCodeFixAsync(
"""
    class C
    {
        private System.Collections.Concurrent.ConcurrentDictionary<string, int> _dictionary;
        private System.Collections.Concurrent.ConcurrentDictionary<string, int> Pick(bool condition) => _dictionary;
        public bool Test() => {|CA1836:Pick({|CA1836:_dictionary.Count == 0|}).Count == 0|};
    }
    """,
"""
    class C
    {
        private System.Collections.Concurrent.ConcurrentDictionary<string, int> _dictionary;
        private System.Collections.Concurrent.ConcurrentDictionary<string, int> Pick(bool condition) => _dictionary;
        public bool Test() => Pick(_dictionary.IsEmpty).IsEmpty;
    }
    """, TestContext.CancellationToken);

        [TestMethod]
        public async Task BasicTest_NestedCount_FixAllRewritesBothAsync()
            => await VerifyVB.VerifyCodeFixAsync(
"""
    Class C
        Private _dictionary As System.Collections.Concurrent.ConcurrentDictionary(Of String, Integer)
        Private Function Pick(condition As Boolean) As System.Collections.Concurrent.ConcurrentDictionary(Of String, Integer)
            Return _dictionary
        End Function
        Public Function Test() As Boolean
            Return {|CA1836:Pick({|CA1836:_dictionary.Count = 0|}).Count = 0|}
        End Function
    End Class
    """,
"""
    Class C
        Private _dictionary As System.Collections.Concurrent.ConcurrentDictionary(Of String, Integer)
        Private Function Pick(condition As Boolean) As System.Collections.Concurrent.ConcurrentDictionary(Of String, Integer)
            Return _dictionary
        End Function
        Public Function Test() As Boolean
            Return Pick(_dictionary.IsEmpty).IsEmpty
        End Function
    End Class
    """, TestContext.CancellationToken);

        [TestMethod]
        [DataRow("System.ReadOnlyMemory")]
        [DataRow("System.ReadOnlySpan")]
        [DataRow("System.Memory")]
        [DataRow("System.Span")]
        public async Task CSharpTest_DisallowedTypesForCA1836_NoDiagnosisAsync(string type)
            => await VerifyCS.VerifyAnalyzerAsync(
$$"""
    class C
    {
        private {{type}}<T> GetData_Generic<T>() => default;
        private {{type}}<char> GetData_NonGeneric() => default;

        private bool Test_Generic() => GetData_Generic<byte>().Length == 0;
        private bool Test_NonGeneric() => GetData_NonGeneric().Length == 0;
    }
    """, TestContext.CancellationToken);
    }

    public abstract class PreferIsEmptyOverCountTestsBase
        : DoNotUseCountWhenAnyCanBeUsedTestsBase
    {
        protected PreferIsEmptyOverCountTestsBase(TestsSourceCodeProvider sourceProvider, VerifierBase verifier)
            : base(sourceProvider, verifier) { }

        public static IEnumerable<object[]> BinaryExpressionTestDataSource => new BinaryExpressionTestData();

        [TestMethod]
        [DynamicData(nameof(BinaryExpressionTestDataSource))]
        public async Task PropertyOnBinaryOperationAsync(bool noDiagnosis, int literal, BinaryOperatorKind @operator, bool isRightSideExpression, bool shouldNegate)
        {
            string testSource = isRightSideExpression ?
                SourceProvider.GetTargetPropertyBinaryExpressionCode(literal, @operator, SourceProvider.MemberName) :
                SourceProvider.GetTargetPropertyBinaryExpressionCode(@operator, literal, SourceProvider.MemberName);

            testSource = SourceProvider.GetCodeWithExpression(testSource);

            if (noDiagnosis)
            {
                await VerifyAsync(testSource, extensionsSource: null);
            }
            else
            {
                string fixedSource = SourceProvider.GetCodeWithExpression(SourceProvider.GetFixedIsEmptyPropertyCode(shouldNegate));
                await VerifyAsync(methodName: null, testSource, fixedSource, extensionsSource: null);
            }
        }

        [TestMethod]
        public async Task PropertyEqualsZero_FixedAsync()
            => await VerifyAsync(
                methodName: null,
                testSource: SourceProvider.GetCodeWithExpression(
                    SourceProvider.GetEqualsTargetPropertyInvocationCode(0, SourceProvider.MemberName)),
                fixedSource: SourceProvider.GetCodeWithExpression(
                    SourceProvider.GetFixedIsEmptyPropertyCode(negate: false)),
                extensionsSource: null);

        [TestMethod]
        public async Task ZeroEqualsProperty_FixedAsync()
            => await VerifyAsync(
                methodName: null,
                testSource: SourceProvider.GetCodeWithExpression(
                    SourceProvider.GetTargetPropertyEqualsInvocationCode(0, SourceProvider.MemberName)),
                fixedSource: SourceProvider.GetCodeWithExpression(
                    SourceProvider.GetFixedIsEmptyPropertyCode(negate: false)),
                extensionsSource: null);
    }

    public abstract class PreferIsEmptyOverCountLinqTestsBase
        : DoNotUseCountWhenAnyCanBeUsedTestsBase
    {
        public static readonly IEnumerable<object[]> DiagnosisOnlyTestData = new BinaryExpressionTestData()
            .Where(x => (bool)x[0] == false)
            .Select(x => new object[] { x[1], x[2], x[3], x[4] });

        protected PreferIsEmptyOverCountLinqTestsBase(TestsSourceCodeProvider sourceProvider, VerifierBase verifier)
            : base(sourceProvider, verifier) { }

        /// <summary>
        /// Scenarios that are not diagnosed with CA1836 should fallback in CA1829 and those are covered in 
        /// <see cref="UsePropertyInsteadOfCountMethodWhenAvailableOverlapTests.PropertyOnBinaryOperationAsync(int, BinaryOperatorKind, bool)"/>
        /// </summary>
        [TestMethod]
        [DynamicData(nameof(DiagnosisOnlyTestData))]
        public async Task LinqMethodOnBinaryOperationAsync(int literal, BinaryOperatorKind @operator, bool isRightSideExpression, bool shouldNegate)
        {
            string testSource = SourceProvider.GetCodeWithExpression(
                isRightSideExpression ?
                SourceProvider.GetTargetExpressionBinaryExpressionCode(literal, @operator, withPredicate: false, "Count") :
                SourceProvider.GetTargetExpressionBinaryExpressionCode(@operator, literal, withPredicate: false, "Count"),
                additionalNamspaces: SourceProvider.ExtensionsNamespace);

            string fixedSource = SourceProvider.GetCodeWithExpression(
                SourceProvider.GetFixedIsEmptyPropertyCode(shouldNegate),
                additionalNamspaces: SourceProvider.ExtensionsNamespace);

            await VerifyAsync(methodName: null, testSource, fixedSource, extensionsSource: null);
        }

        [TestMethod]
        public async Task LinqCountEqualsZero_FixedAsync()
            => await VerifyAsync(
                methodName: null,
                testSource: SourceProvider.GetCodeWithExpression(
                    SourceProvider.GetEqualsTargetExpressionInvocationCode(0, withPredicate: false, "Count"),
                    additionalNamspaces: SourceProvider.ExtensionsNamespace),
                fixedSource: SourceProvider.GetCodeWithExpression(
                    SourceProvider.GetFixedIsEmptyPropertyCode(negate: false),
                    additionalNamspaces: SourceProvider.ExtensionsNamespace),
                extensionsSource: null);

        [TestMethod]
        public async Task ZeroEqualsLinqCount_FixedAsync()
            => await VerifyAsync(
                methodName: null,
                testSource: SourceProvider.GetCodeWithExpression(
                    SourceProvider.GetTargetExpressionEqualsInvocationCode(0, withPredicate: false, "Count"),
                    additionalNamspaces: SourceProvider.ExtensionsNamespace),
                fixedSource: SourceProvider.GetCodeWithExpression(
                    SourceProvider.GetFixedIsEmptyPropertyCode(negate: false),
                    additionalNamspaces: SourceProvider.ExtensionsNamespace),
                extensionsSource: null);

    }

    [TestClass]
    public class CSharpPreferIsEmptyOverCountTests_Concurrent
        : PreferIsEmptyOverCountTestsBase
    {
        public CSharpPreferIsEmptyOverCountTests_Concurrent()
            : base(
                  new CSharpTestsSourceCodeProvider(
                      "Count",
                      "global::System.Collections.Concurrent.ConcurrentBag<int>",
                      extensionsNamespace: null, extensionsClass: null, isAsync: false),
                  new CSharpVerifier<UseCountProperlyAnalyzer, CSharpPreferIsEmptyOverCountFixer>(UseCountProperlyAnalyzer.CA1836))
        { }
    }

    [TestClass]
    public class BasicPreferIsEmptyOverCountTests_Concurrent
        : PreferIsEmptyOverCountTestsBase
    {
        public BasicPreferIsEmptyOverCountTests_Concurrent()
            : base(
                  new BasicTestsSourceCodeProvider(
                      "Count",
                      "Global.System.Collections.Concurrent.ConcurrentBag(Of Integer)",
                      extensionsNamespace: null, extensionsClass: null, isAsync: false),
                  new BasicVerifier<UseCountProperlyAnalyzer, BasicPreferIsEmptyOverCountFixer>(UseCountProperlyAnalyzer.CA1836))
        { }
    }

    [TestClass]
    public class CSharpPreferIsEmptyOverCountLinqTests_Concurrent
        : PreferIsEmptyOverCountLinqTestsBase
    {
        public CSharpPreferIsEmptyOverCountLinqTests_Concurrent()
            : base(
                  new CSharpTestsSourceCodeProvider(
                      "Count",
                      "global::System.Collections.Concurrent.ConcurrentBag<int>",
                      extensionsNamespace: "System.Linq", extensionsClass: "Enumerable",
                      isAsync: false),
                  new CSharpVerifier<UseCountProperlyAnalyzer, CSharpPreferIsEmptyOverCountFixer>(UseCountProperlyAnalyzer.CA1836))
        { }
    }
}
