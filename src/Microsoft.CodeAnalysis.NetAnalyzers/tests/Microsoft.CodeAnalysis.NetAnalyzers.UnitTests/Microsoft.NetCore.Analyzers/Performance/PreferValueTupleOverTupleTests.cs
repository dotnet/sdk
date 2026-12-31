// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Testing;
using VerifyCS = Test.Utilities.CSharpCodeFixVerifier<
    Microsoft.NetCore.Analyzers.Performance.PreferValueTupleOverTupleAnalyzer,
    Microsoft.NetCore.CSharp.Analyzers.Performance.CSharpPreferValueTupleOverTupleFixer>;
using VerifyVB = Test.Utilities.VisualBasicCodeFixVerifier<
    Microsoft.NetCore.Analyzers.Performance.PreferValueTupleOverTupleAnalyzer,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;

namespace Microsoft.NetCore.Analyzers.Performance.UnitTests
{
    [TestClass]
    public class PreferValueTupleOverTupleTests
    {
        public TestContext TestContext { get; set; }

        [TestMethod]
        public async Task TupleCreate_VarLocal_ItemReads_Fixed()
        {
            await VerifyCSAsync("""
                using System;

                class C
                {
                    void M()
                    {
                        var t = [|Tuple.Create(1, "a")|];
                        Console.WriteLine(t.Item1 + t.Item2);
                    }
                }
                """, """
                using System;

                class C
                {
                    void M()
                    {
                        var t = (1, "a");
                        Console.WriteLine(t.Item1 + t.Item2);
                    }
                }
                """);
        }

        [TestMethod]
        public async Task TupleCreate_DeconstructedOrItemRead_Fixed()
        {
            await VerifyCSAsync("""
                using System;

                class C
                {
                    int M()
                    {
                        var (a, b) = [|Tuple.Create(1, 2)|];
                        _ = [|Tuple.Create(3, 4)|];
                        return a + b + [|Tuple.Create(5, 6)|].Item2;
                    }
                }
                """, """
                using System;

                class C
                {
                    int M()
                    {
                        var (a, b) = (1, 2);
                        _ = (3, 4);
                        return a + b + (5, 6).Item2;
                    }
                }
                """);
        }

        [TestMethod]
        public async Task TupleCreate_EightItems_RestItemRead_Fixed()
        {
            await VerifyCSAsync("""
                using System;

                class C
                {
                    int M()
                    {
                        var t = [|Tuple.Create(1, 2, 3, 4, 5, 6, 7, 8)|];
                        return t.Item7 + t.Rest.Item1;
                    }
                }
                """, """
                using System;

                class C
                {
                    int M()
                    {
                        var t = (1, 2, 3, 4, 5, 6, 7, 8);
                        return t.Item7 + t.Rest.Item1;
                    }
                }
                """);
        }

        [TestMethod]
        public async Task TupleCreate_Trivia_Kept()
        {
            await VerifyCSAsync("""
                using System;

                class C
                {
                    int M()
                    {
                        // before
                        var t = /* a */ [|Tuple.Create(1, /* b */ 2)|] /* c */; // after

                        return t.Item1;
                    }
                }
                """, """
                using System;

                class C
                {
                    int M()
                    {
                        // before
                        var t = /* a */ (1, /* b */ 2) /* c */; // after

                        return t.Item1;
                    }
                }
                """);
        }

        [TestMethod]
        public async Task TupleCreate_Several_FixAll()
        {
            await VerifyCSAsync("""
                using System;

                class C
                {
                    int M()
                    {
                        var t1 = [|Tuple.Create(1, 2)|];
                        var t2 = [|Tuple.Create("a", 'b', 3.0)|];
                        var t3 = [|Tuple.Create(t1.Item1, t2.Item1)|];
                        return t1.Item2 + t2.Item2 + t3.Item2.Length;
                    }
                }
                """, """
                using System;

                class C
                {
                    int M()
                    {
                        var t1 = (1, 2);
                        var t2 = ("a", 'b', 3.0);
                        var t3 = (t1.Item1, t2.Item1);
                        return t1.Item2 + t2.Item2 + t3.Item2.Length;
                    }
                }
                """);
        }

        [TestMethod]
        public async Task TupleCreate_Nested_FixAll()
        {
            await VerifyCSAsync("""
                using System;

                class C
                {
                    int M()
                    {
                        var t = [|Tuple.Create([|Tuple.Create(1, 2)|].Item1, 3)|];
                        var u = [|Tuple.Create((Func<int>)(() => [|Tuple.Create(4, 5)|].Item2), 6)|];
                        return t.Item1 + u.Item2;
                    }
                }
                """, """
                using System;

                class C
                {
                    int M()
                    {
                        var t = ((1, 2).Item1, 3);
                        var u = ((Func<int>)(() => (4, 5).Item2), 6);
                        return t.Item1 + u.Item2;
                    }
                }
                """);
        }

        [TestMethod]
        public async Task TupleCreate_NotFixable_ReportedWithoutFix()
        {
            // explicit local type, converted argument, untyped argument, one item, named arguments,
            // a discarded value, an expression tree, and a local that is reassigned
            await VerifyCSAsync("""
                using System;
                using System.Linq.Expressions;

                class C
                {
                    void M()
                    {
                        Tuple<int, string> t1 = [|Tuple.Create(1, "a")|];
                        var t2 = [|Tuple.Create<long, string>(42, "hi")|];
                        var t3 = [|Tuple.Create<int, int>(default, 1)|];
                        var t4 = [|Tuple.Create(1)|];
                        var t5 = [|Tuple.Create(item1: 1, item2: 2)|];
                        [|Tuple.Create(1, 2)|];
                        Expression<Func<int>> e = () => [|Tuple.Create(1, 2)|].Item1;
                        var t6 = [|Tuple.Create(1, 2)|];
                        t6 = [|Tuple.Create(3, 4)|];
                        Console.WriteLine(t1.Item1 + t2.Item1 + t3.Item1 + t4.Item1 + t5.Item1 + t6.Item1);
                    }
                }
                """);
        }

        [TestMethod]
        public async Task NewTuple_Reported_NoFix()
        {
            await VerifyCSAsync("""
                using System;

                class C
                {
                    long M()
                    {
                        var t = [|new Tuple<long, string>(42, "hi")|];
                        return t.Item1;
                    }
                }
                """);
        }

        [TestMethod]
        public async Task PrivateMembers_Reported_NoFix()
        {
            await VerifyCSAsync("""
                using System;
                using System.Linq;

                class C
                {
                    private readonly Tuple<int, string> [|_pair|];
                    private Tuple<int, int> [|Point|] { get; } = [|new Tuple<int, int>(0, 0)|];

                    C()
                    {
                        _pair = [|Tuple.Create(1, "a")|];
                        Point = [|Tuple.Create(3, 4)|];
                    }

                    private static Tuple<int, int> [|MinMax|](int[] values) => [|Tuple.Create(values.Min(), values.Max())|];

                    private static int Sum(Tuple<int, int> [|pair|]) => pair.Item1 + pair.Item2;

                    int M(int[] values)
                    {
                        var range = MinMax(values);
                        return Sum([|Tuple.Create(range.Item1, range.Item2)|]) + _pair.Item1 + Point.Item2;
                    }
                }
                """);
        }

        [TestMethod]
        public async Task PrivateField_UsedFromNestedType_Reported()
        {
            await VerifyCSAsync("""
                using System;

                class C
                {
                    private static readonly Tuple<int, int> [|s_pair|] = [|Tuple.Create(1, 2)|];

                    class Nested
                    {
                        int M() => s_pair.Item1;
                    }
                }
                """);
        }

        [TestMethod]
        public async Task ExposedSignatures_NotReportedByDefault()
        {
            await VerifyCSAsync("""
                using System;

                public class C
                {
                    public readonly Tuple<int, int> Field = Tuple.Create(1, 2);
                    protected Tuple<int, int> Property { get; } = Tuple.Create(1, 2);
                    internal readonly Tuple<int, int> InternalField = Tuple.Create(1, 2);

                    public Tuple<int, int> Get() => Tuple.Create(1, 2);

                    protected int Sum(Tuple<int, int> pair) => pair.Item1 + pair.Item2;

                    internal int M() => Sum(Tuple.Create(1, 2));
                }
                """);
        }

        [TestMethod]
        public async Task ExposedSignatures_ApiSurfaceAll_Reported()
        {
            await VerifyCSAsync("""
                using System;

                public class C
                {
                    public Tuple<int, int> [|Get|]() => [|Tuple.Create(1, 2)|];

                    protected int Sum(Tuple<int, int> [|pair|]) => pair.Item1 + pair.Item2;

                    public int M() => Sum([|Tuple.Create(1, 2)|]);
                }
                """, editorConfig: "dotnet_code_quality.CA1881.api_surface = all");
        }

        [TestMethod]
        public async Task InternalMember_ApiSurfaceInternal_UsesInOtherTypesChecked()
        {
            await VerifyCSAsync("""
                using System;

                class C
                {
                    internal static Tuple<int, int> [|Get|]() => [|Tuple.Create(1, 2)|];
                    internal static Tuple<int, int> Checked() => Tuple.Create(1, 2);
                }

                class D
                {
                    int M() => C.Get().Item1 + (C.Checked() == null ? 0 : 1);
                }
                """, editorConfig: "dotnet_code_quality.CA1881.api_surface = private, internal");
        }

        [TestMethod]
        public async Task NullChecks_NotReported()
        {
            await VerifyCSAsync("""
                using System;

                class C
                {
                    private readonly Tuple<int, int> _pair = Tuple.Create(1, 2);
                    private readonly Tuple<int, int> _other;

                    C() => _other ??= Tuple.Create(1, 2);

                    int M()
                    {
                        var t1 = Tuple.Create(1, 2);
                        var t2 = Tuple.Create(1, 2);
                        var t3 = Tuple.Create(1, 2);
                        var t4 = Tuple.Create(1, 2);
                        if (t1 == null || t2 is null || _pair != null)
                        {
                            return 0;
                        }

                        return (t3?.Item1 ?? 0) + (t4 ?? t1).Item1;
                    }
                }
                """);
        }

        [TestMethod]
        public async Task ReferenceEqualityAndConversions_NotReported()
        {
            await VerifyCSAsync("""
                using System;
                using System.Collections;

                class C
                {
                    private readonly Tuple<int, int> _pair = Tuple.Create(1, 2);

                    void M()
                    {
                        var t1 = Tuple.Create(1, 2);
                        var t2 = Tuple.Create(1, 2);
                        var t3 = Tuple.Create(1, 2);
                        var t4 = Tuple.Create(1, 2);
                        Console.WriteLine(ReferenceEquals(t1, _pair));
                        Console.WriteLine(t2);
                        IStructuralEquatable equatable = t3;
                        lock (t4)
                        {
                        }
                    }
                }
                """);
        }

        [TestMethod]
        public async Task FlowsToOrFromApisOutsideTheGroup_NotReported()
        {
            await VerifyCSAsync("""
                using System;
                using System.Collections.Generic;
                using System.Threading.Tasks;

                class C
                {
                    private readonly Tuple<int, int> _fromList;
                    private readonly Tuple<int, int> _passedOn = Tuple.Create(1, 2);

                    public Tuple<int, int> Exposed { get; }

                    C(List<Tuple<int, int>> list)
                    {
                        _fromList = list[0];
                        Exposed = Tuple.Create(1, 2);
                    }

                    Task<Tuple<int, int>> M(List<Tuple<int, int>> list, Dictionary<string, Tuple<int, int>> map)
                    {
                        list.Add(Tuple.Create(1, 2));
                        map.TryGetValue("a", out var found);
                        Tuple<int, int> local = found;
                        Use(_passedOn);
                        Func<Tuple<int, int>> lambda = () => Tuple.Create(1, 2);
                        Func<Tuple<int, int>> methodGroup = Get;
                        return Task.FromResult(Tuple.Create(_fromList.Item1, local.Item1));
                    }

                    private static Tuple<int, int> Get() => Tuple.Create(1, 2);

                    private static void Use(object value) => Console.WriteLine(value);
                }
                """);
        }

        [TestMethod]
        public async Task MembersThatCannotChangeType_NotReported()
        {
            await VerifyCSAsync("""
                using System;

                interface I
                {
                    Tuple<int, int> Get();
                }

                abstract class B
                {
                    private protected abstract Tuple<int, int> Abstract();
                }

                class C : B, I
                {
                    private volatile Tuple<int, int> _volatile = Tuple.Create(1, 2);

                    Tuple<int, int> I.Get() => Tuple.Create(1, 2);

                    private protected override Tuple<int, int> Abstract() => Tuple.Create(1, 2);

                    private static int Optional(Tuple<int, int> pair = null) => pair.Item1;

                    int M() => Optional(Tuple.Create(1, 2)) + _volatile.Item1;
                }
                """);
        }

        [TestMethod]
        public async Task ReassignableFieldsAndProperties_NotReported()
        {
            await VerifyCSAsync("""
                using System;

                class C
                {
                    private static Tuple<string, int> s_last = Tuple.Create("", 0);

                    private Tuple<int, int> Size { get; set; } = Tuple.Create(1, 2);

                    static int GetAndCacheLength(string text)
                    {
                        var last = s_last;
                        if (last.Item1 != text)
                        {
                            last = Tuple.Create(text, text.Length);
                            s_last = last;
                        }

                        return last.Item2;
                    }

                    int M() => Size.Item1;
                }
                """);
        }

        [TestMethod]
        [DataRow("bool IsLoaded() => _range != null;")]
        [DataRow("C(int start) => _range = Tuple.Create(start, 4);")]
        [DataRow("void Copy() { Tuple<int, int> range = _range; Console.WriteLine(range.Item1); }")]
        public async Task GeneratedCode_UseThatCannotChange_NotReported(string generatedMember)
        {
            await VerifyCSAsync("""
                using System;

                partial class C
                {
                    private readonly Tuple<int, int> _range;

                    C() => _range = Tuple.Create(1, 2);
                }
                """, generatedSource: $$"""
                // <auto-generated/>
                using System;

                partial class C
                {
                    {{generatedMember}}
                }
                """);
        }

        [TestMethod]
        public async Task GeneratedCode_ItemRead_ReportedOnlyInUserCode()
        {
            await VerifyCSAsync("""
                using System;

                partial class C
                {
                    private readonly Tuple<int, int> [|_range|];

                    C() => _range = [|Tuple.Create(1, 2)|];
                }
                """, generatedSource: """
                // <auto-generated/>
                using System;

                partial class C
                {
                    int Read() => _range.Item1 + Tuple.Create(5, 6).Item2;
                }
                """);
        }

        [TestMethod]
        [DataRow("record")]
        [DataRow("record struct")]
        public async Task PositionalRecord_NotReported(string kind)
        {
            await VerifyCSAsync($$"""
                using System;

                class C
                {
                    private {{kind}} NullChecked(Tuple<int, int> Bounds);

                    private {{kind}} Deconstructed(Tuple<int, int> Bounds, int Other);

                    private {{kind}} OwnProperty(Tuple<int, int> Bounds)
                    {
                        public Tuple<int, int> Bounds { get; } = Bounds;
                    }

                    static int M()
                    {
                        var n = new NullChecked(Tuple.Create(1, 2));
                        var (bounds, _) = new Deconstructed(Tuple.Create(3, 4), 5);
                        var o = new OwnProperty(Tuple.Create(6, 7));
                        return n.Bounds == null || bounds == null ? 0 : o.Bounds.Item1;
                    }
                }
                """);
        }

        [TestMethod]
        public async Task Record_NonPositionalMembers_Reported()
        {
            await VerifyCSAsync("""
                using System;

                class C
                {
                    private record R(int Id)
                    {
                        private readonly Tuple<int, int> [|_range|] = [|Tuple.Create(1, 2)|];

                        private Tuple<int, int> [|Size|] { get; init; } = [|Tuple.Create(5, 6)|];

                        public int Read() => _range.Item1 + Size.Item2 + First([|Tuple.Create(3, 4)|]);

                        private static int First(Tuple<int, int> [|pair|]) => pair.Item1;
                    }
                }
                """);
        }

        [TestMethod]
        public async Task OtherLocals_NotReported()
        {
            await VerifyCSAsync("""
                using System;
                using System.Collections.Generic;

                class C
                {
                    int M(object o, List<Tuple<int, int>> list)
                    {
                        var sum = 0;
                        if (o is Tuple<int, int> matched)
                        {
                            sum += matched.Item1;
                        }

                        foreach (var item in list)
                        {
                            sum += item.Item1;
                        }

                        var copy = list[0];
                        return sum + copy.Item1;
                    }
                }
                """);
        }

        [TestMethod]
        public async Task VisualBasic_Reported()
        {
            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System

                Class C
                    Private ReadOnly [|_pair|] As Tuple(Of Integer, String) = [|Tuple.Create(1, "a")|]

                    Function M() As Integer
                        Dim t = [|Tuple.Create(1, 2)|]
                        Return t.Item1 + _pair.Item1
                    End Function
                End Class
                """, TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task VisualBasic_NotReported()
        {
            await VerifyVB.VerifyAnalyzerAsync("""
                Imports System

                Public Class C
                    Public Function Get1() As Tuple(Of Integer, Integer)
                        Return Tuple.Create(1, 2)
                    End Function

                    Function M() As Integer
                        Dim t = Tuple.Create(1, 2)
                        If t Is Nothing Then
                            Return 0
                        End If

                        Return t.Item1
                    End Function
                End Class
                """, TestContext.CancellationToken);
        }

        private async Task VerifyCSAsync([StringSyntax("C#-test")] string source, [StringSyntax("C#-test")] string fixedSource = null, string editorConfig = null, [StringSyntax("C#-test")] string generatedSource = null)
        {
            var test = new VerifyCS.Test
            {
                TestCode = source,
                FixedCode = fixedSource ?? source,
                ReferenceAssemblies = ReferenceAssemblies.Net.Net80,
                LanguageVersion = LanguageVersion.Latest,
            };

            if (editorConfig is not null)
            {
                // Groups with members visible outside their type are reported at compilation end, which makes
                // those diagnostics non-local. They are never offered a fix.
                test.CodeFixTestBehaviors = CodeFixTestBehaviors.SkipLocalDiagnosticCheck;
                test.TestState.AnalyzerConfigFiles.Add(("/.editorconfig", $"""
                    root = true

                    [*]
                    {editorConfig}
                    """));
            }

            if (generatedSource is not null)
            {
                test.TestState.Sources.Add(("Generated.cs", generatedSource));
                test.FixedState.Sources.Add(("Generated.cs", generatedSource));
            }

            await test.RunAsync(TestContext.CancellationToken);
        }
    }
}
