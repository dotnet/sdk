// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis.CSharp;
using Test.Utilities;
using VerifyCS = Test.Utilities.CSharpCodeFixVerifier<
    Microsoft.NetCore.Analyzers.Performance.PreferDictionaryTryMethodsOverContainsKeyGuardAnalyzer,
    Microsoft.NetCore.CSharp.Analyzers.Performance.CSharpPreferDictionaryTryMethodsOverContainsKeyGuardFixer>;
using VerifyVB = Test.Utilities.VisualBasicCodeFixVerifier<
    Microsoft.NetCore.Analyzers.Performance.PreferDictionaryTryMethodsOverContainsKeyGuardAnalyzer,
    Microsoft.NetCore.VisualBasic.Analyzers.Performance.BasicPreferDictionaryTryMethodsOverContainsKeyGuardFixer>;

namespace Microsoft.NetCore.Analyzers.Performance.UnitTests
{
    [TestClass]
    public class PreferDictionaryTryAddOverGuardedAddTests
    {
        public TestContext TestContext { get; set; }


        #region C# Tests

        private static string FormatCSharpTemplate(string content) => $$"""
            using System;
            using System.Collections.Generic;
            using System.Collections.Immutable;

            namespace UnitTests {
                public class Test {
                    public void M() {
                        var d = new Dictionary<int, int>();
                        {{content}}
                    }
                }

                public class FakeDictionary<TKey, TValue> {
                    public bool ContainsKey(TKey key) => throw null;
                    public void Add(TKey key, TValue value) => throw null;
                }
            }
            """;

        private const string CheckNegativeReturnedValue = """
            if (!{|#0:d.ContainsKey(5)|})
            {
            	{|#1:d.Add(5, 6)|};
            }
            """;

        private const string CheckNegativeReturnedValueFixed = """
            d.TryAdd(5, 6);
            """;

        private const string CheckNegativeReturnedValueInVariable = """
            var value = 6;
            if (!{|#0:d.ContainsKey(5)|})
            {
            	{|#1:d.Add(5, value)|};
            }
            """;

        private const string CheckNegativeReturnedValueInVariableFixed = """
            var value = 6;
            d.TryAdd(5, value);
            """;

        private const string CheckNegativeReturnedValueWithoutBraces = """
            if (!{|#0:d.ContainsKey(5)|})
            	{|#1:d.Add(5, 6)|};
            """;

        private const string CheckNegativeReturnedValueWithElseRemoval = """
            if (!{|#0:d.ContainsKey(5)|})
            {
            	{|#1:d.Add(5, 6)|};
            } 
            else
            {
                var value = d[5];
                Console.WriteLine($"Value: {value}");
            }
            """;

        private const string CheckNegativeReturnedValueWithElseRemovalFixed = """
            if (!d.TryAdd(5, 6))
            {
                var value = d[5];
                Console.WriteLine($"Value: {value}");
            }
            """;

        private const string CheckNegativeReturnedValueWithElse = """
            if (!{|#0:d.ContainsKey(5)|})
            {
                {|#1:d.Add(5, 6)|};
                Console.WriteLine($"Value: {d[5]}");
            }
            else
            {
                var value = d[5];
                Console.WriteLine($"Value: {value}");
            }
            """;

        private const string CheckNegativeReturnedValueWithElseFixed = """
            if (d.TryAdd(5, 6))
            {
                Console.WriteLine($"Value: {d[5]}");
            }
            else
            {
                var value = d[5];
                Console.WriteLine($"Value: {value}");
            }
            """;

        private const string CheckNegativeReturnedValueAndPreserveLogic = """
            if (!{|#0:d.ContainsKey(5)|})
            {
                {|#1:d.Add(5, 6)|};
                Console.WriteLine($"Value: {d[5]}");
            }
            """;

        private const string CheckNegativeReturnedValueAndPreserveLogicFixed = """
            if (d.TryAdd(5, 6))
            {
                Console.WriteLine($"Value: {d[5]}");
            }
            """;

        private const string CheckPositiveReturnedValueAndPreserveLogic = """
            if ({|#0:d.ContainsKey(5)|})
            {
                Console.WriteLine($"Value existed: {d[5]}");
            }
            else
            {
                {|#1:d.Add(5, 6)|};
                Console.WriteLine($"Value added: {d[5]}");
            }
            """;

        private const string CheckPositiveReturnedValueAndPreserveLogicFixed = """
            if (!d.TryAdd(5, 6))
            {
                Console.WriteLine($"Value existed: {d[5]}");
            }
            else
            {
                Console.WriteLine($"Value added: {d[5]}");
            }
            """;

        private const string CheckPositiveReturnedValueAndPreserveLogicRedundantElse = """
            if ({|#0:d.ContainsKey(5)|})
            {
                Console.WriteLine($"Value existed: {d[5]}");
            }
            else
            {
                {|#1:d.Add(5, 6)|};
            }
            """;

        private const string CheckPositiveReturnedValueAndPreserveLogicRedundantElseFixed = """
            if (!d.TryAdd(5, 6))
            {
                Console.WriteLine($"Value existed: {d[5]}");
            }
            """;

        private const string FakeDictionary = """
            var dict = new FakeDictionary<int, int>();
            if(!dict.ContainsKey(5))
            {
                dict.Add(5, 6);
            }
            """;

        private const string LongRunningOperation = """
            if(!d.ContainsKey(5))
            {
                d.Add(5, LongRunningOperation());
            }

            int LongRunningOperation() => throw null;
            """;

        private const string LongRunningOperationCapturedInVariable = """
            if(!d.ContainsKey(5))
            {
                var result = LongRunningOperation();
                d.Add(5, result);
            }

            int LongRunningOperation() => throw null;
            """;

        private const string WithObjectInstantiation = """
            if(!d.ContainsKey(5))
            {
                d.Add(5, new int());
            }
            """;

        private const string NotGuardedByContainsKey = """
            if(!d.ContainsValue(5))
            {
                d.Add(5, 5);
            }
            """;

        private const string AddOnDifferentDictionary = """
            var d2 = new Dictionary<int, int>();
            if (d2.ContainsKey(5))
            {
                Console.WriteLine($"Value existed: {d2[5]}");
            }
            else
            {
                d.Add(5, 6);
            }
            """;

        private const string KeyIsModified = """
            var key = 1;
            if (!d.ContainsKey(key))
            {
                key++;
                d.Add(key, 2);
            }
            """;

        private const string DictionaryIsReplaced = """
            var key = 1;
            if (!d.ContainsKey(key))
            {
                d = new Dictionary<int, int>();
                d.Add(key, 2);
            }
            """;

        private const string DictionaryDoesNotHaveTryAddMethod = """
            var builder = ImmutableDictionary.CreateBuilder<int, int>();
            var key = 1;
            if (!builder.ContainsKey(key))
            {
                builder.Add(key, 2);
            }
            """;

        #endregion

        #region VB Tests

        private static string FormatVbTemplate(string content) => $"""
            Imports System
            Imports System.Collections.Generic

            Namespace UnitTests
                Public Class Test
                    Public Function M()
                        Dim d = New Dictionary(Of Integer, Integer)
                        {content}
                    End Function

                    Private Class FakeDictionary(Of TKey, TValue)
                        Public Function ContainsKey(ByVal key As TKey) As Boolean
                            Return False
                        End Function

                        Public Function Add(key As TKey, value As TValue)
                        End Function
                    End Class
                End Class
            End Namespace
            """;

        private const string CheckNegativeReturnedValueVb = """
            If Not {|#0:d.ContainsKey(5)|} Then
            	{|#1:d.Add(5, 6)|}
            End If
            """;

        private const string CheckNegativeReturnedValueVbFixed = """
            d.TryAdd(5, 6)
            """;

        private const string CheckNegativeReturnedValueWithElseRemovalVb = """
            If Not {|#0:d.ContainsKey(5)|} Then
            	{|#1:d.Add(5, 6)|}
            Else
                Dim value = d(5)
                Console.WriteLine($"Value: {value}")
            End If
            """;

        private const string CheckNegativeReturnedValueWithElseRemovalVbFixed = """
            If Not d.TryAdd(5, 6) Then
                Dim value = d(5)
                Console.WriteLine($"Value: {value}")
            End If
            """;

        private const string CheckNegativeReturnedValueWithElseVb = """
            If Not {|#0:d.ContainsKey(5)|} Then
                {|#1:d.Add(5, 6)|}
                Console.WriteLine($"Value: {d(5)}")
            Else
                Dim value = d(5)
                Console.WriteLine($"Value: {value}")
            End If
            """;

        private const string CheckNegativeReturnedValueWithElseVbFixed = """
            If d.TryAdd(5, 6) Then
                Console.WriteLine($"Value: {d(5)}")
            Else
                Dim value = d(5)
                Console.WriteLine($"Value: {value}")
            End If
            """;

        private const string CheckNegativeReturnedValueAndPreserveLogicVb = """
            If Not {|#0:d.ContainsKey(5)|} Then
                {|#1:d.Add(5, 6)|}
                Console.WriteLine($"Value: {d(5)}")
            End If
            """;

        private const string CheckNegativeReturnedValueAndPreserveLogicVbFixed = """
            If d.TryAdd(5, 6) Then
                Console.WriteLine($"Value: {d(5)}")
            End If
            """;

        private const string CheckPositiveReturnedValueAndPreserveLogicVb = """
            If {|#0:d.ContainsKey(5)|} Then
                Console.WriteLine($"Value existed: {d(5)}")
            Else
                {|#1:d.Add(5, 6)|}
                Console.WriteLine($"Value added: {d(5)}")
            End If
            """;

        private const string CheckPositiveReturnedValueAndPreserveLogicVbFixed = """
            If Not d.TryAdd(5, 6) Then
                Console.WriteLine($"Value existed: {d(5)}")
            Else
                Console.WriteLine($"Value added: {d(5)}")
            End If
            """;

        private const string CheckPositiveReturnedValueAndPreserveLogicRedundantElseVb = """
            If {|#0:d.ContainsKey(5)|} Then
                Console.WriteLine($"Value existed: {d(5)}")
            Else
                {|#1:d.Add(5, 6)|}
            End If
            """;

        private const string CheckPositiveReturnedValueAndPreserveLogicRedundantElseVbFixed = """
            If Not d.TryAdd(5, 6) Then
                Console.WriteLine($"Value existed: {d(5)}")
            End If
            """;

        private const string FakeDictionaryVb = """
            Dim dict = New FakeDictionary(Of Integer, Integer)
            If Not dict.ContainsKey(5) Then
                dict.Add(5, 6)
            End If
            """;

        private const string LongRunningOperationVb = """
            Dim LongRunningOperation = Function() As Integer
                Return 2
            End Function

            If Not d.ContainsKey(5) Then
                d.Add(5, LongRunningOperation())
            End If
            """;

        private const string NotGuardedByContainsKeyVb = """
            If Not d.ContainsValue(5) Then
                d.Add(5, 5)
            End If
            """;

        private const string AddOnDifferentDictionaryVb = """
            Dim d2 = New Dictionary(Of Integer, Integer)
            If d2.ContainsKey(5) Then
                Console.WriteLine($"Value existed: {d2(5)}")
            Else
                d.Add(5, 6)
            End If
            """;

        #endregion

        [TestMethod]
        [DataRow(CheckNegativeReturnedValue, CheckNegativeReturnedValueFixed)]
        [DataRow(CheckNegativeReturnedValueInVariable, CheckNegativeReturnedValueInVariableFixed)]
        [DataRow(CheckNegativeReturnedValueWithoutBraces, CheckNegativeReturnedValueFixed)]
        [DataRow(CheckNegativeReturnedValueWithElseRemoval, CheckNegativeReturnedValueWithElseRemovalFixed)]
        [DataRow(CheckNegativeReturnedValueWithElse, CheckNegativeReturnedValueWithElseFixed)]
        [DataRow(CheckNegativeReturnedValueAndPreserveLogic, CheckNegativeReturnedValueAndPreserveLogicFixed)]
        [DataRow(CheckPositiveReturnedValueAndPreserveLogic, CheckPositiveReturnedValueAndPreserveLogicFixed)]
        [DataRow(CheckPositiveReturnedValueAndPreserveLogicRedundantElse, CheckPositiveReturnedValueAndPreserveLogicRedundantElseFixed)]
        public Task ShouldReportDiagnosticAsync(string codeSnippet, string fixedCodeSnippet)
        {
            string testCode = CreateCSharpTestClass(codeSnippet);
            string fixedCode = CreateCSharpTestClass(fixedCodeSnippet);
            var diagnostic = VerifyCS.Diagnostic(PreferDictionaryTryMethodsOverContainsKeyGuardAnalyzer.PreferTryAddRuleId).WithLocation(0).WithLocation(1);

            return new VerifyCS.Test
            {
                TestCode = testCode,
                FixedCode = fixedCode,
                ExpectedDiagnostics = { diagnostic },
                DisabledDiagnostics = { PreferDictionaryTryMethodsOverContainsKeyGuardAnalyzer.PreferTryGetValueRuleId }
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        [DataRow(FakeDictionary)]
        [DataRow(LongRunningOperation)]
        [DataRow(LongRunningOperationCapturedInVariable)]
        [DataRow(WithObjectInstantiation)]
        [DataRow(NotGuardedByContainsKey)]
        [DataRow(AddOnDifferentDictionary)]
        [DataRow(KeyIsModified)]
        [DataRow(DictionaryIsReplaced)]
        [DataRow(DictionaryDoesNotHaveTryAddMethod)]
        public Task ShouldNotReportDiagnosticAsync(string codeSnippet)
        {
            string testCode = CreateCSharpTestClass(codeSnippet);

            return new VerifyCS.Test
            {
                TestCode = testCode,
                DisabledDiagnostics = { PreferDictionaryTryMethodsOverContainsKeyGuardAnalyzer.PreferTryGetValueRuleId }
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        public Task ValueIsCreatedInConditionalBlock()
        {
            return new VerifyCS.Test
            {
                TestCode = """
                    using System.Collections.Generic;
                    using System.Xml;

                    #nullable enable
                    namespace UnitTests {
                        public class Program
                        {
                    	    private SchemaInfo _schemaInfo = null!;
                    	    private Dictionary<string, UndeclaredNotation>? _undeclaredNotations;

                    	    private void Run()
                    	    {
                    		    XmlQualifiedName notationName = GetNameQualified(false);
                    		    SchemaNotation? notation = null;
                    		    if (!_schemaInfo.Notations.ContainsKey(notationName.Name))
                    		    {
                    			    _undeclaredNotations?.Remove(notationName.Name);
                    			    notation = new SchemaNotation(notationName);
                    			    _schemaInfo.Notations.Add(notation.Name.Name, notation);
                    		    }
                    	    }

                    	    private XmlQualifiedName GetNameQualified(bool _) => throw null!;
                        }

                        class SchemaNotation
                        {
                    	    internal SchemaNotation(XmlQualifiedName _) => throw null!;

                    	    public XmlQualifiedName Name => throw null!;
                        }

                        class SchemaInfo
                        {
                    	    public Dictionary<string, SchemaNotation> Notations => throw null!;
                        }

                        class UndeclaredNotation {}
                    }
                    """,
                LanguageVersion = LanguageVersion.CSharp8,
                DisabledDiagnostics = { PreferDictionaryTryMethodsOverContainsKeyGuardAnalyzer.PreferTryGetValueRuleId }
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        [DataRow(CheckNegativeReturnedValueVb, CheckNegativeReturnedValueVbFixed)]
        [DataRow(CheckNegativeReturnedValueWithElseRemovalVb, CheckNegativeReturnedValueWithElseRemovalVbFixed)]
        [DataRow(CheckNegativeReturnedValueWithElseVb, CheckNegativeReturnedValueWithElseVbFixed)]
        [DataRow(CheckNegativeReturnedValueAndPreserveLogicVb, CheckNegativeReturnedValueAndPreserveLogicVbFixed)]
        [DataRow(CheckPositiveReturnedValueAndPreserveLogicVb, CheckPositiveReturnedValueAndPreserveLogicVbFixed)]
        [DataRow(CheckPositiveReturnedValueAndPreserveLogicRedundantElseVb, CheckPositiveReturnedValueAndPreserveLogicRedundantElseVbFixed)]
        public Task ShouldReportDiagnosticVbAsync(string codeSnippet, string fixedCodeSnippet)
        {
            string testCode = CreateVbTestClass(codeSnippet);
            string fixedCode = CreateVbTestClass(fixedCodeSnippet);
            var diagnostic = VerifyVB.Diagnostic(PreferDictionaryTryMethodsOverContainsKeyGuardAnalyzer.PreferTryAddRuleId).WithLocation(0).WithLocation(1);

            return new VerifyVB.Test
            {
                TestCode = testCode,
                FixedCode = fixedCode,
                ExpectedDiagnostics = { diagnostic },
                DisabledDiagnostics = { PreferDictionaryTryMethodsOverContainsKeyGuardAnalyzer.PreferTryGetValueRuleId }
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        [DataRow(FakeDictionaryVb)]
        [DataRow(LongRunningOperationVb)]
        [DataRow(NotGuardedByContainsKeyVb)]
        [DataRow(AddOnDifferentDictionaryVb)]
        public Task ShouldNotReportDiagnosticVbAsync(string codeSnippet)
        {
            string testCode = CreateVbTestClass(codeSnippet);

            return new VerifyVB.Test
            {
                TestCode = testCode,
                DisabledDiagnostics = { PreferDictionaryTryMethodsOverContainsKeyGuardAnalyzer.PreferTryGetValueRuleId }
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod, WorkItem(6824, "https://github.com/dotnet/roslyn-analyzers/issues/6824")]
        public Task WhenArgumentIsAParameter()
        {
            return new VerifyCS.Test
            {
                TestCode = """
                    using System.Collections.Generic;

                    public class Test
                    {
                        private readonly Dictionary<string, int> _data;

                        public void Diagnostic1(string key)
                        {
                            int value = 42;
                            if (!{|#0:_data.ContainsKey(key)|})
                            {
                                {|#1:_data.Add(key, value)|};
                            }
                        }

                        public void Diagnostic2(string key, int value)
                        {
                            if (!{|#2:_data.ContainsKey(key)|})
                            {
                                {|#3:_data.Add(key, value)|};
                            }
                        }
                    }
                    """,
                FixedCode = """
                    using System.Collections.Generic;

                    public class Test
                    {
                        private readonly Dictionary<string, int> _data;

                        public void Diagnostic1(string key)
                        {
                            int value = 42;
                            _data.TryAdd(key, value);
                        }

                        public void Diagnostic2(string key, int value)
                        {
                            _data.TryAdd(key, value);
                        }
                    }
                    """,
                ExpectedDiagnostics =
                {
                    VerifyCS.Diagnostic(PreferDictionaryTryMethodsOverContainsKeyGuardAnalyzer.PreferTryAddRuleId).WithLocation(0).WithLocation(1),
                    VerifyCS.Diagnostic(PreferDictionaryTryMethodsOverContainsKeyGuardAnalyzer.PreferTryAddRuleId).WithLocation(2).WithLocation(3)
                }
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod, WorkItem(7217, "https://github.com/dotnet/roslyn-analyzers/issues/7217")]
        public Task WhenAddInIndirectContainsKeyClause_NoDiagnostic()
        {
            const string code = """
                                using System.Collections.Generic;
                                using System.Linq;

                                class Program
                                {
                                    private Dictionary<string, List<string>> _dictionary = new Dictionary<string, List<string>>();

                                    public void Test(string key)
                                    {
                                        List<string> data = new List<string>();

                                        if (!_dictionary.ContainsKey(key))
                                        {
                                            DbContext context = new DbContext();
                                            data = context.LoadData(key);
                                            if (data != null && data.Any())
                                            {
                                                _dictionary.Add(key, data);
                                            }
                                        }
                                    }

                                    public class DbContext
                                    {
                                        public List<string> LoadData(string key) => new List<string>();
                                    }
                                }
                                """;

            return VerifyCS.VerifyAnalyzerAsync(code, TestContext.CancellationToken);
        }

        private static string CreateCSharpTestClass(string content)
        {
            return FormatCSharpTemplate(content);
        }

        private static string CreateVbTestClass(string content)
        {
            return FormatVbTemplate(content);
        }
    }
}