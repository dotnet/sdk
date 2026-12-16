// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Testing;
using Test.Utilities;
using VerifyCS = Test.Utilities.CSharpCodeFixVerifier<
    Microsoft.NetCore.Analyzers.Performance.UseConcreteTypeAnalyzer,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;
using VerifyVB = Test.Utilities.VisualBasicCodeFixVerifier<
    Microsoft.NetCore.Analyzers.Performance.UseConcreteTypeAnalyzer,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;

namespace Microsoft.NetCore.Analyzers.Performance.UnitTests
{
    public partial class UseConcreteTypeTests
    {
        [TestMethod]
        [DataRow("class", "condition ? default(D) : new D()", "D?")]
        [DataRow("class", "condition ? new D() : default(D)", "D?")]
        [DataRow("class", "condition ? default : new D()", "D?")]
        [DataRow("class", "default(D) ?? new D()", "D")]
        [DataRow("class", "(condition ? default(D) : new D()) ?? new D()", "D")]
        [DataRow("class", "condition ? default(object) : new D()", "D?")]
        [DataRow("struct", "condition ? default(D) : new D()", "D")]
        [DataRow("struct", "condition ? new D() : default(D)", "D")]
        [DataRow("struct", "default(D)", "D")]
        public async Task ShouldTrigger_DefaultValue_CSharp(string typeKind, string expression, string concreteType)
        {
            await TestCSAsync($$"""
                {{typeKind}} D { }

                class C
                {
                    private object {|#0:_field|};
                    private object {|#1:Property|} { get; set; }

                    public C(bool condition)
                    {
                        _field = {{expression}};
                        Property = {{expression}};
                    }

                    public void Use(bool condition)
                    {
                        _field.ToString();
                        Property.ToString();
                        object {|#2:local|} = {{expression}};
                        local.ToString();
                        Consume({{expression}});
                    }

                    private void Consume(object {|#3:value|}) => value.ToString();

                    private object {|#4:Build|}(bool condition) => {{expression}};
                }
                """,
                VerifyCS.Diagnostic(UseConcreteTypeAnalyzer.UseConcreteTypeForField)
                    .WithLocation(0).WithArguments("_field", "object", concreteType),
                VerifyCS.Diagnostic(UseConcreteTypeAnalyzer.UseConcreteTypeForProperty)
                    .WithLocation(1).WithArguments("Property", "object", concreteType),
                VerifyCS.Diagnostic(UseConcreteTypeAnalyzer.UseConcreteTypeForLocal)
                    .WithLocation(2).WithArguments("local", "object", concreteType),
                VerifyCS.Diagnostic(UseConcreteTypeAnalyzer.UseConcreteTypeForParameter)
                    .WithLocation(3).WithArguments("value", "object", concreteType),
                VerifyCS.Diagnostic(UseConcreteTypeAnalyzer.UseConcreteTypeForMethodReturn)
                    .WithLocation(4).WithArguments("Build", "object", concreteType));
        }

        [TestMethod]
        public async Task ShouldTrigger_DefaultValuePreservesNullability_CSharp()
        {
            await TestCSAsync("""
                #nullable enable

                class C
                {
                    private object? {|#0:BuildNullable|}(bool condition)
                        => condition ? default(C) : new C();

                    private object {|#1:BuildNonNullable|}()
                        => default(C) ?? new C();
                }
                """,
                VerifyCS.Diagnostic(UseConcreteTypeAnalyzer.UseConcreteTypeForMethodReturn)
                    .WithLocation(0).WithArguments("BuildNullable", "object?", "C?"),
                VerifyCS.Diagnostic(UseConcreteTypeAnalyzer.UseConcreteTypeForMethodReturn)
                    .WithLocation(1).WithArguments("BuildNonNullable", "object", "C"));
        }

        [TestMethod]
        [DataRow("Condition ? default(D) : new D()", "D?")]
        [DataRow("Condition ? new D() : default(D)", "D?")]
        [DataRow("default(D) ?? new D()", "D")]
        public async Task ShouldTrigger_DefaultValueInInitializers_CSharp(string expression, string concreteType)
        {
            await TestCSAsync($$"""
                class D { }

                class C
                {
                    private static bool Condition => true;
                    private object {|#0:_field|} = {{expression}};
                    private object {|#1:Property|} { get; } = {{expression}};

                    public void Use()
                    {
                        _field.ToString();
                        Property.ToString();
                    }
                }
                """,
                VerifyCS.Diagnostic(UseConcreteTypeAnalyzer.UseConcreteTypeForField)
                    .WithLocation(0).WithArguments("_field", "object", concreteType),
                VerifyCS.Diagnostic(UseConcreteTypeAnalyzer.UseConcreteTypeForProperty)
                    .WithLocation(1).WithArguments("Property", "object", concreteType));
        }

        [TestMethod]
        [DataRow("Class", "End Class")]
        [DataRow("Structure", "End Structure")]
        public async Task ShouldTrigger_DefaultValue_VisualBasic(string declaration, string endDeclaration)
        {
            await VerifyVB.VerifyAnalyzerAsync($$"""
                {{declaration}} D
                {{endDeclaration}}

                Class C
                    Public Sub Use(condition As Boolean)
                        Dim {|#0:local|} As Object
                        local = If(condition, CType(Nothing, D), New D())
                        local.ToString()
                    End Sub
                End Class
                """, TestContext.CancellationToken,
                VerifyVB.Diagnostic(UseConcreteTypeAnalyzer.UseConcreteTypeForLocal)
                    .WithLocation(0).WithArguments("local", "Object", "D"));
        }

        [TestMethod]
        [DataRow("condition ? new C() : throw new System.Exception()")]
        [DataRow("condition ? throw new System.Exception() : new C()")]
        [DataRow("new C() ?? throw new System.Exception()")]
        [DataRow("condition ? new C() : (condition ? throw new System.Exception() : new C())")]
        [DataRow("condition ? throw new System.Exception() : (new C() ?? throw new System.Exception())")]
        public async Task ShouldTrigger_ThrowExpression_CSharp(string expression)
        {
            await TestCSAsync($$"""
                class C
                {
                    private object {|#0:_field|};
                    private object {|#1:Property|} { get; set; }

                    public C() { }

                    public C(bool condition)
                    {
                        _field = {{expression}};
                        Property = {{expression}};
                    }

                    public void Use(bool condition)
                    {
                        _field.ToString();
                        Property.ToString();
                        object {|#2:local|} = {{expression}};
                        local.ToString();
                        Consume({{expression}});
                    }

                    private void Consume(object {|#3:value|}) => value.ToString();

                    private object {|#4:Build|}(bool condition) => {{expression}};
                }
                """,
                VerifyCS.Diagnostic(UseConcreteTypeAnalyzer.UseConcreteTypeForField)
                    .WithLocation(0).WithArguments("_field", "object", "C"),
                VerifyCS.Diagnostic(UseConcreteTypeAnalyzer.UseConcreteTypeForProperty)
                    .WithLocation(1).WithArguments("Property", "object", "C"),
                VerifyCS.Diagnostic(UseConcreteTypeAnalyzer.UseConcreteTypeForLocal)
                    .WithLocation(2).WithArguments("local", "object", "C"),
                VerifyCS.Diagnostic(UseConcreteTypeAnalyzer.UseConcreteTypeForParameter)
                    .WithLocation(3).WithArguments("value", "object", "C"),
                VerifyCS.Diagnostic(UseConcreteTypeAnalyzer.UseConcreteTypeForMethodReturn)
                    .WithLocation(4).WithArguments("Build", "object", "C"));
        }

        [TestMethod]
        public async Task ShouldTrigger_ThrowExpressionPreservesNullability_CSharp()
        {
            await TestCSAsync("""
                #nullable enable

                class C
                {
                    private object? {|#0:BuildNullable|}(bool condition)
                        => condition ? null : (condition ? new C() : throw new System.Exception());

                    private object {|#1:BuildNonNullable|}(C? value)
                        => value ?? throw new System.Exception();
                }
                """,
                VerifyCS.Diagnostic(UseConcreteTypeAnalyzer.UseConcreteTypeForMethodReturn)
                    .WithLocation(0).WithArguments("BuildNullable", "object?", "C?"),
                VerifyCS.Diagnostic(UseConcreteTypeAnalyzer.UseConcreteTypeForMethodReturn)
                    .WithLocation(1).WithArguments("BuildNonNullable", "object", "C"));
        }

        [TestMethod]
        [DataRow("Condition ? new D() : throw new System.Exception()")]
        [DataRow("Condition ? throw new System.Exception() : new D()")]
        [DataRow("new D() ?? throw new System.Exception()")]
        public async Task ShouldTrigger_ThrowExpressionInInitializers_CSharp(string expression)
        {
            await TestCSAsync($$"""
                class D { }

                class C
                {
                    private static bool Condition => true;
                    private object {|#0:_field|} = {{expression}};
                    private object {|#1:Property|} { get; } = {{expression}};

                    public void Use()
                    {
                        _field.ToString();
                        Property.ToString();
                    }
                }
                """,
                VerifyCS.Diagnostic(UseConcreteTypeAnalyzer.UseConcreteTypeForField)
                    .WithLocation(0).WithArguments("_field", "object", "D"),
                VerifyCS.Diagnostic(UseConcreteTypeAnalyzer.UseConcreteTypeForProperty)
                    .WithLocation(1).WithArguments("Property", "object", "D"));
        }

        [TestMethod]
        [WorkItem(6904, "https://github.com/dotnet/roslyn-analyzers/issues/6904")]
        public async Task AwaitBug()
        {
            await TestCSAsync("""
                                using System.Threading.Tasks;

                                public class Class1
                                {
                                    private I Prop { get; set; } = new Impl1(); //<-- CA1859

                                    public async Task Init()
                                    {
                                        Prop = await Task.FromResult<I>(new Impl2());
                                        Prop.M();
                                    }
                                }

                                internal interface I
                                {
                                    void M();
                                }

                                internal class Impl1 : I
                                {
                                    public void M() { }
                                }

                                internal class Impl2 : I
                                {
                                    public void M() { }
                                }

                """);
        }

        [TestMethod]
        [WorkItem(7078, "https://github.com/dotnet/roslyn-analyzers/issues/7078")]
        public async Task IndexerBug()
        {
            await TestCSAsync("""
                                using System.Collections.Generic;

                                public struct MailAddress { }

                                public class C
                                {
                                    private IList<MailAddress> {|#1:_field|};
                                    private IList<MailAddress> {|#2:Property|} { get; set; }

                                    internal void ParseValue1(string addresses)
                                    {
                                        IList<MailAddress> {|#0:result|} = ParseMultipleAddresses(addresses);

                                        var x = result[0];
                                    }
                                    internal void ParseValue2(string addresses)
                                    {
                                        IList<MailAddress> {|#3:result|} = ParseMultipleAddresses(addresses);

                                #nullable enable
                                        var x = result?[0];
                                #nullable disable
                                    }
                                    internal void ParseValue3(string addresses)
                                    {
                                        _field = ParseMultipleAddresses(addresses);

                                        var x = _field[0];
                                    }

                                    internal void ParseValue4(string addresses)
                                    {
                                        Property = ParseMultipleAddresses(addresses);

                                        var x = Property[0];
                                    }

                                    internal static List<MailAddress> ParseMultipleAddresses(string data) => new();
                                }

                """,
            VerifyCS.Diagnostic(UseConcreteTypeAnalyzer.UseConcreteTypeForLocal)
                .WithLocation(0)
                .WithArguments("result", "System.Collections.Generic.IList<MailAddress>", "System.Collections.Generic.List<MailAddress>"),
            VerifyCS.Diagnostic(UseConcreteTypeAnalyzer.UseConcreteTypeForField)
                .WithLocation(1)
                .WithArguments("_field", "System.Collections.Generic.IList<MailAddress>", "System.Collections.Generic.List<MailAddress>"),
            VerifyCS.Diagnostic(UseConcreteTypeAnalyzer.UseConcreteTypeForProperty)
                .WithLocation(2)
                .WithArguments("Property", "System.Collections.Generic.IList<MailAddress>", "System.Collections.Generic.List<MailAddress>"),
            VerifyCS.Diagnostic(UseConcreteTypeAnalyzer.UseConcreteTypeForLocal)
                .WithLocation(3)
                .WithArguments("result", "System.Collections.Generic.IList<MailAddress>", "System.Collections.Generic.List<MailAddress>"));
        }

        [TestMethod]
        [WorkItem(7127, "https://github.com/dotnet/roslyn-analyzers/issues/7127")]
        public async Task ImmutableArrayBug()
        {
            await TestCSAsync("""
                                using System.Collections.Generic;
                                using System.Collections.Immutable;

                                public class Class1
                                {
                                    private IEnumerable<int> {|#0:CreateImmutableArrayPrivately|}()
                                    {
                                        return new ImmutableArray<int>
                                        {
                                            1, 2, 3, 4
                                        };
                                    }
                                }

                """, VerifyCS.Diagnostic(UseConcreteTypeAnalyzer.UseConcreteTypeForMethodReturn)
                .WithLocation(0)
                .WithArguments("CreateImmutableArrayPrivately", "System.Collections.Generic.IEnumerable<int>", "System.Collections.Immutable.ImmutableArray<int>"));
        }

        [TestMethod]
        [WorkItem(6751, "https://github.com/dotnet/roslyn-analyzers/issues/6751")]
        public async Task MultipleReturns()
        {
            await TestCSAsync("""
                                using System;
                                using System.Collections.Generic;

                                public abstract class Base { }
                                public sealed class Derived1 : Base { }
                                public sealed class Derived2 : Base { }

                                internal sealed class Test
                                {
                                    private static IEnumerable<Base> M(int i)
                                    {
                                        try
                                        {
                                            switch (i)
                                            {
                                                case 0: return new Derived1[1];
                                                case 1: return new Derived2[1];
                                                default: throw new ArgumentException();
                                            }
                                        }
                                        finally
                                        {
                                        }
                                    }
                                }

                """);
        }

        [TestMethod]
        [WorkItem(6565, "https://github.com/dotnet/roslyn-analyzers/issues/6565")]
        public async Task DiscoverArrayUpgrades()
        {
            await TestCSAsync("""
                                using System;
                                using System.Collections.Generic;

                                public class X
                                {
                                    private static IList<string> {|#0:GetListPrivate|}()
                                    {
                                        return Array.Empty<string>();
                                    }
                                }

                """, VerifyCS.Diagnostic(UseConcreteTypeAnalyzer.UseConcreteTypeForMethodReturn)
                .WithLocation(0)
                .WithArguments("GetListPrivate", "System.Collections.Generic.IList<string>", "string[]"));
        }

        [TestMethod]
        [WorkItem(6687, "https://github.com/dotnet/roslyn-analyzers/issues/6687")]
        public async Task ShouldNotTrigger_ConflictingOverloads()
        {
            await TestCSAsync("""
                                abstract class Base
                                {
                                    public virtual string M(object o) => "M(object)";
                                }

                                sealed class Derived : Base
                                {
                                    public void M(string s) {}
                                }

                                internal class C
                                {

                                    private readonly Base _a = new Derived();

                                    public void Trigger()
                                    {
                                        var s = _a.M("");
                                    }
                                }

                """, $"dotnet_code_quality.CA1859.api_surface = private,internal");
        }

        [TestMethod]
        [WorkItem(6704, "https://github.com/dotnet/roslyn-analyzers/issues/6704")]
        public async Task ShouldNotTrigger_ExplicitInterfaceImplementation()
        {
            await TestCSAsync("""
                                class Class1
                                {
                                    public void FalseWarning()
                                    {
                                        I obj = new Derived();
                                        obj.M();
                                    }
                                }

                                interface I
                                {
                                    void M();
                                }

                                class Base : I
                                {
                                    void I.M()
                                    {
                                    }
                                }

                                class Derived : Base
                                {
                                }

                """, $"dotnet_code_quality.CA1859.api_surface = private,internal");
        }

        [TestMethod]
        [WorkItem(6659, "https://github.com/dotnet/roslyn-analyzers/issues/6659")]
        public async Task ShouldNotTrigger_Visibility()
        {
            await TestCSAsync("""
                                internal class C
                                {
                                    internal object Obj = new Nested();
                                    internal object GetObj() => new Nested();

                                    private sealed class Nested { }

                                    public void Test(object o)
                                    {
                                        o.ToString();
                                    }

                                    public void Foo()
                                    {
                                        Obj.ToString();
                                        Test(new Nested());
                                    }
                                }

                """, $"dotnet_code_quality.CA1859.api_surface = private,internal");
        }

        [TestMethod]
        public async Task ShouldNotTrigger_VisibilityNestedTypes()
        {
            await TestCSAsync("""
                                using System;

                                public class Program
                                {
                	                private static class NestedClass1
                	                {
                		                public static IDisposable Method()
                		                {
                			                return new NestedClass2();
                		                }

                		                private sealed class NestedClass2 : IDisposable
                		                {
                			                public void Dispose()
                			                {
                			                }
                		                }
                	                }
                                }

                """, $"dotnet_code_quality.CA1859.api_surface = private,internal");
        }

        [TestMethod]
        [WorkItem(54361, "https://github.com/dotnet/sdk/issues/54361")]
        public async Task ShouldNotTrigger_FileLocalReturnType()
        {
            await TestCSAsync("""
                                using System;
                                using System.Collections.Generic;

                                class C
                                {
                                    IDisposable Foo() => new Bar();
                                    IEnumerable<IDisposable> GetItems() => new List<Bar>();
                                    IEnumerable<IDisposable> GetArray() => new[] { new Bar() };
                                }

                                file class Bar : IDisposable
                                {
                                    public void Dispose() { }
                                }

                """);
        }

        [TestMethod]
        public async Task ShouldTrigger_FileLocalContainingType()
        {
            await TestCSAsync("""
                                using System;

                                file class C
                                {
                                    IDisposable {|#0:Foo|}() => new Bar();
                                }

                                file class Bar : IDisposable
                                {
                                    public void Dispose() { }
                                }

                """,
                VerifyCS.Diagnostic(UseConcreteTypeAnalyzer.UseConcreteTypeForMethodReturn)
                    .WithLocation(0)
                    .WithArguments("Foo", "System.IDisposable", "Bar"));
        }

        [TestMethod]
        [WorkItem(54361, "https://github.com/dotnet/sdk/issues/54361")]
        public async Task ShouldTrigger_NestedTypeInFileLocalContainingType()
        {
            await TestCSAsync("""
                                using System;

                                file class Outer
                                {
                                    class Inner
                                    {
                                        IDisposable {|#0:Foo|}() => new Bar();
                                    }
                                }

                                file class Bar : IDisposable
                                {
                                    public void Dispose() { }
                                }

                """,
                VerifyCS.Diagnostic(UseConcreteTypeAnalyzer.UseConcreteTypeForMethodReturn)
                    .WithLocation(0)
                    .WithArguments("Foo", "System.IDisposable", "Bar"));
        }

        [TestMethod]
        [WorkItem(54361, "https://github.com/dotnet/sdk/issues/54361")]
        public async Task ShouldNotTrigger_FileLocalTypeInMemberSignatures()
        {
            await TestCSAsync("""
                                class C
                                {
                                    private I _field = new Bar();
                                    private I Property { get; set; } = new Bar();

                                    private static void Consume(I value)
                                    {
                                        value.M();
                                    }

                                    void M()
                                    {
                                        _field.M();
                                        Property.M();
                                        Consume(new Bar());
                                    }
                                }

                                interface I
                                {
                                    void M();
                                }

                                file class Bar : I
                                {
                                    public void M() { }
                                }

                """);
        }

        [TestMethod]
        [WorkItem(54361, "https://github.com/dotnet/sdk/issues/54361")]
        public async Task ShouldTrigger_FileLocalTypeInFileLocalMemberSignatures()
        {
            await TestCSAsync("""
                                file class C
                                {
                                    private I {|#0:_field|} = new Bar();
                                    private I {|#1:Property|} { get; set; } = new Bar();

                                    private static void Consume(I {|#2:value|})
                                    {
                                        value.M();
                                    }

                                    void M()
                                    {
                                        _field.M();
                                        Property.M();
                                        Consume(new Bar());
                                    }
                                }

                                interface I
                                {
                                    void M();
                                }

                                file class Bar : I
                                {
                                    public void M() { }
                                }

                """,
                VerifyCS.Diagnostic(UseConcreteTypeAnalyzer.UseConcreteTypeForField)
                    .WithLocation(0)
                    .WithArguments("_field", "I", "Bar"),
                VerifyCS.Diagnostic(UseConcreteTypeAnalyzer.UseConcreteTypeForProperty)
                    .WithLocation(1)
                    .WithArguments("Property", "I", "Bar"),
                VerifyCS.Diagnostic(UseConcreteTypeAnalyzer.UseConcreteTypeForParameter)
                    .WithLocation(2)
                    .WithArguments("value", "I", "Bar"));
        }

        [TestMethod]
        [WorkItem(54361, "https://github.com/dotnet/sdk/issues/54361")]
        public async Task ShouldTrigger_LocalFileLocalType()
        {
            await TestCSAsync("""
                                using System;

                                class C
                                {
                                    void M()
                                    {
                                        IDisposable {|#0:value|} = new Bar();
                                        value.Dispose();
                                    }
                                }

                                file class Bar : IDisposable
                                {
                                    public void Dispose() { }
                                }

                """,
                VerifyCS.Diagnostic(UseConcreteTypeAnalyzer.UseConcreteTypeForLocal)
                    .WithLocation(0)
                    .WithArguments("value", "System.IDisposable", "Bar"));
        }

        [TestMethod]
        [WorkItem(54361, "https://github.com/dotnet/sdk/issues/54361")]
        public async Task ShouldNotTrigger_FileLocalPointerArrayReturnType()
        {
            const string source = """
                                using System;

                                unsafe class C
                                {
                                    Array GetArray() => new Bar*[1];
                                }

                                file struct Bar
                                {
                                    public int Value;
                                }

                """;

            await new VerifyCS.Test
            {
                TestCode = source,
                ReferenceAssemblies = ReferenceAssemblies.Net.Net70,
                LanguageVersion = CodeAnalysis.CSharp.LanguageVersion.Preview,
                SolutionTransforms =
                {
                    (solution, projectId) => solution.WithProjectCompilationOptions(projectId,
                        ((CSharpCompilationOptions)solution.GetProject(projectId)!.CompilationOptions!).WithAllowUnsafe(true))
                }
            }.RunAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        public async Task ShouldNotTrigger_VirtualOverrides()
        {
            const string Source = """
                                internal class Foo {}

                                internal class Base
                                {
                                    public virtual object GetObj() => new object();
                                }

                                internal class Derived : Base
                                {
                                    public override object GetObj() => new Foo();
                                }

                """;

            await TestCSAsync(Source, $"dotnet_code_quality.CA1859.api_surface = public,private,internal");
        }

        [TestMethod]
        public async Task ShouldNotTrigger_ParameterAssignment()
        {
            const string Source = """
                                class Foo
                                {
                                    static void Main()
                                    {
                                        Test(typeof(Foo));
                                    }

                                    private static void Test(object elementType)
                                    {
                                        elementType = elementType.ToString();
                                    }
                                }
                """;

            await TestCSAsync(Source);
        }

        [TestMethod]
        public async Task ShouldNotTrigger_ConflictingReturns()
        {
            const string Source = """
                                using System;

                                class C
                                {
                                    private object Foo(int i)
                                    {
                                        C c = new C();
                                        if (i == 0)
                                        {
                                            return false;
                                        }
                                        return c;
                                    }
                                }
                """;

            await TestCSAsync(Source);
        }

        [TestMethod]
        public async Task ShouldNotTrigger_Switch()
        {
            const string Source = """
                                using System.Collections.Generic;

                                class Foo
                                {
                                    private static object Test(int arg)
                                    {
                                        if (arg > 4)
                                            return new List<string>();

                                        return arg switch
                                        {
                                            0 => new List<int>(),
                                            1 => new HashSet<int>(),
                                            _ => new Dictionary<long, int>(),
                                        };
                                    }
                                }
                """;

            await TestCSAsync(Source);
        }

        [TestMethod]
        public async Task ShouldNotTrigger_ValidatePublicSymbolUsage()
        {
            const string Source = """
                #nullable enable

                                using System;
                                using System.Collections.Generic;

                                namespace Example
                                {
                                    public interface IFoo
                                    {
                                        public void M();
                                    }

                                    public class Foo : IFoo
                                    {
                                        public void M() {}
                                    }

                                    public class C1
                                    {
                                        internal void M(IFoo foo)
                                        {
                                            foo.M();
                                        }

                                        public void M2()
                                        {
                                            M(new Foo());
                                        }
                                    }

                                    public class C2
                                    {
                                        public void M(C1 c1, IFoo f)
                                        {
                                            c1.M(f);
                                        }
                                    }
                                }
                """;

            await TestCSAsync(Source, $"dotnet_code_quality.CA1859.api_surface = public,private,internal");
        }

        [TestMethod]
        [WorkItem(50362, "https://github.com/dotnet/roslyn-analyzers/issues/50362")]
        public async Task ShouldNotTrigger_PropertyWithSetterMoreAccessibleThanGetter()
        {
            await TestCSAsync(@"
                using System;
                using System.Threading.Tasks;

                public class Class1
                {
                    public I Prop { private get; set; } = new Impl1();

                    void M()
                    {
                        Prop.M();
                        Prop.MyProperty = 1;
                        Prop[1] = 1;
                        Prop.Evt += (s, e) => { };
                    }
                }

                public interface I
                {
                    int MyProperty { get; set; }
                    int this[int i] { get; set; }
                    event EventHandler Evt;
                    void M();
                }

                public class Impl1 : I
                {
                    public int MyProperty { get; set; }
                    public int this[int i] { get => i; set { } }
                    public event EventHandler Evt;
                    public void M() { }
                }
            ");
        }

        [TestMethod]
        [WorkItem(50362, "https://github.com/dotnet/roslyn-analyzers/issues/50362")]
        public async Task ShouldNotTrigger_ProtectedGetterPublicSetter()
        {
            await TestCSAsync(@"
                namespace Example
                {
                    public interface IFoo { void Bar(); }
                    public class Foo : IFoo { public void Bar() { } }

                    public class Container
                    {
                        public IFoo Prop { protected get; set; } = new Foo();

                        void M() => Prop.Bar();
                    }
                }
            ", $"dotnet_code_quality.CA1859.api_surface = public,internal,private");
        }

        [TestMethod]
        [WorkItem(50362, "https://github.com/dotnet/roslyn-analyzers/issues/50362")]
        public async Task ShouldNotTrigger_InternalGetterPublicSetter()
        {
            await TestCSAsync(@"
                namespace Example
                {
                    public interface IFoo { void Bar(); }
                    public class Foo : IFoo { public void Bar() { } }

                    public class Container
                    {
                        public IFoo Prop { internal get; set; } = new Foo();

                        void M() => Prop.Bar();
                    }
                }
            ", $"dotnet_code_quality.CA1859.api_surface = public,internal,private");
        }

        [TestMethod]
        [WorkItem(50362, "https://github.com/dotnet/roslyn-analyzers/issues/50362")]
        public async Task ShouldNotTrigger_PrivateProtectedGetterPublicSetter()
        {
            await TestCSAsync(@"
                namespace Example
                {
                    public interface IFoo { void Bar(); }
                    public class Foo : IFoo { public void Bar() { } }

                    public class Container
                    {
                        public IFoo Prop { private protected get; set; } = new Foo();

                        void M() => Prop.Bar();
                    }
                }
            ", $"dotnet_code_quality.CA1859.api_surface = public,internal,private");
        }

        [TestMethod]
        [WorkItem(50362, "https://github.com/dotnet/roslyn-analyzers/issues/50362")]
        public async Task ShouldStillTrigger_PublicGetterPrivateSetter()
        {
            await TestCSAsync(@"
                namespace Example
                {
                    public interface IFoo { void Bar(); }
                    public class Foo : IFoo { public void Bar() { } }

                    public class Container
                    {
                        public IFoo {|#0:Prop|} { get; private set; } = new Foo();

                        void M() => Prop.Bar();
                    }
                }
            ",
            $"dotnet_code_quality.CA1859.api_surface = public,internal,private",
            VerifyCS.Diagnostic(UseConcreteTypeAnalyzer.UseConcreteTypeForProperty)
                .WithLocation(0)
                .WithArguments("Prop", "Example.IFoo", "Example.Foo"));
        }

        [TestMethod]
        [DataRow("private", "", true)]
        [DataRow("private", "private", true)]
        [DataRow("private", "public", false)]
        [DataRow("private", "public,private", true)]
        [DataRow("public", "", false)]
        [DataRow("public", "private", false)]
        [DataRow("public", "public", true)]
        [DataRow("public", "public,private", true)]
        public async Task ConfigTest(string accessibility, string editorConfigText, bool trigger)
        {
            var source = $$"""
                                namespace Example
                                {
                                    public interface IFoo
                                    {
                                        void Bar();
                                    }

                                    public class Foo : IFoo
                                    {
                                        public void Bar() { }
                                    }

                                    public static class Tester
                                    {
                                        {{accessibility}} static void M1(IFoo {|#0:foo|})
                                        {
                                            foo.Bar();
                                        }

                                        private static void M2()
                                        {
                                            M1(new Foo());
                                        }
                                    }
                                }
                """;

            if (trigger)
            {
                if (string.IsNullOrEmpty(editorConfigText))
                {
                    await TestCSAsync(source,
                        VerifyCS.Diagnostic(UseConcreteTypeAnalyzer.UseConcreteTypeForParameter)
                                .WithLocation(0)
                                .WithArguments("foo", "Example.IFoo", "Example.Foo"));
                }
                else
                {
                    await TestCSAsync(source, $"dotnet_code_quality.CA1859.api_surface = {editorConfigText}",
                        VerifyCS.Diagnostic(UseConcreteTypeAnalyzer.UseConcreteTypeForParameter)
                                .WithLocation(0)
                                .WithArguments("foo", "Example.IFoo", "Example.Foo"));
                }
            }
            else
            {
                if (string.IsNullOrEmpty(editorConfigText))
                {
                    await TestCSAsync(source);
                }
                else
                {
                    await TestCSAsync(source, $"dotnet_code_quality.CA1859.api_surface = {editorConfigText}");
                }
            }
        }

        [TestMethod]
        public async Task ShouldNotTrigger1()
        {
            const string Source = """
                #nullable enable

                                using System;
                                using System.Collections.Generic;

                                namespace Example
                                {
                                    public class BaseType
                                    {
                                    }

                                    public class Derived1 : BaseType
                                    {
                                    }

                                    public class Derived2 : BaseType
                                    {
                                        private BaseType? Foo(int x)
                                        {
                                            if (x == 0) return null;
                                            if (x == 1) return new Derived1();

                                            return this;
                                        }
                                    }
                                }
                """;

            await TestCSAsync(Source);
        }

        [TestMethod]
        public async Task ShouldNotTrigger2()
        {
            const string Source = """
                #nullable enable

                                using System.Collections.Generic;

                                namespace System
                                {
                                    public static partial class MemoryExtensions
                                    {
                                        public static unsafe bool SequenceEqual<T>(this ReadOnlySpan<T> span, ReadOnlySpan<T> other, IEqualityComparer<T>? comparer = null)
                                        {
                                            comparer = EqualityComparer<T>.Default;
                                            return comparer!.Equals(span[0], other[0]);
                                        }

                                        public static int CommonPrefixLength<T>(this Span<T> span, ReadOnlySpan<T> other, IEqualityComparer<T>? comparer)
                                        {
                                            return comparer!.Equals(span[0], other[0]) ? 0 : 1;
                                        }

                                        public static bool Foo()
                                        {
                                            Span<byte> s1 = stackalloc byte[2];
                                            Span<byte> s2 = stackalloc byte[2];
                                            return SequenceEqual(s1, s2, EqualityComparer<byte>.Default);
                                        }

                                        public static int Bar()
                                        {
                                            Span<byte> s1 = stackalloc byte[2];
                                            Span<byte> s2 = stackalloc byte[2];
                                            return CommonPrefixLength(s1, s2, EqualityComparer<byte>.Default);
                                        }
                                    }
                                }
                """;

            await TestCSAsync(Source);
        }

        [TestMethod]
        public async Task ShouldNotTrigger3()
        {
            const string Source = """
                #nullable enable

                                using System;
                                using System.IO;

                                namespace Example
                                {
                                    internal static class C
                                    {
                                        private static Stream GetStream(int i)
                                        {
                                            if (i == 0)
                                            {
                                                return Stream.Null;
                                            }

                                            return new MyStream();
                                        }
                                    }
                                }

                                public class MyStream : MemoryStream { }

                """;

            await TestCSAsync(Source);
        }

        [TestMethod]
        public async Task ShouldNotTrigger4()
        {
            const string Source = """
                #nullable enable

                                using System;
                                using System.IO;

                                namespace Example
                                {
                                    internal partial class C
                                    {
                                        private partial Stream GetStream(int i);
                                    }

                                    internal partial class C
                                    {
                                        private partial Stream GetStream(int i)
                                        {
                                            return new MyStream();
                                        }
                                    }
                                }

                                public class MyStream : MemoryStream { }

                """;

            await TestCSAsync(Source);
        }

        [TestMethod]
        public async Task ShouldNotTrigger5()
        {
            const string Source = """
                #nullable enable

                                interface IFoo
                                {
                                    int M();
                                }

                                internal class C : IFoo
                                {
                                    int IFoo.M() => 42;
                                }

                                internal class Use
                                {
                                    static int Bar()
                                    {
                                        IFoo f = new C();
                                        return f.M();
                                    }
                                }

                """;

            await TestCSAsync(Source);
        }

        [TestMethod]
        [WorkItem(50328, "https://github.com/dotnet/sdk/issues/50328")]
        public async Task ShouldNotTrigger6()
        {
            const string Source = """
                #nullable enable
                                interface IFoo
                                {
                                    int M() => 42;
                                }
                                public class C : IFoo
                                {
                                }
                                public class Use
                                {
                                    static int Bar()
                                    {
                                        IFoo f = new C();
                                        return f.M();
                                    }
                                }

                """;

            await TestCSAsync(Source);
        }

        [TestMethod]
        public async Task ShouldTrigger_InterpolatedString_Mameof()
        {
            const string Source = """
                                namespace Example
                                {
                                    public class C1
                                    {
                                        private object {|#0:M0|}()
                                        {
                                            var x = 1;
                                            return $"Hello {x}";
                                        }

                                        private object {|#1:M1|}()
                                        {
                                            return nameof(M1);
                                        }
                                    }
                                }
                """;

            await TestCSAsync(Source,
                VerifyCS.Diagnostic(UseConcreteTypeAnalyzer.UseConcreteTypeForMethodReturn)
                        .WithLocation(0)
                        .WithArguments("M0", "object", "string"),
                VerifyCS.Diagnostic(UseConcreteTypeAnalyzer.UseConcreteTypeForMethodReturn)
                        .WithLocation(1)
                        .WithArguments("M1", "object", "string"));
        }

        [TestMethod]
        public async Task ShouldTrigger1()
        {
            const string Source = """
                                namespace Example
                                {
                                    public interface IFoo<T>
                                    {
                                        void Bar();
                                    }

                                    public class Foo<T> : IFoo<T>
                                    {
                                        public void Bar() { }
                                    }

                                    public static class Tester
                                    {
                                        private static void Do<T>(IFoo<T> {|#0:foo|})
                                        {
                                            foo.Bar();
                                        }

                                        private static void MakeCall()
                                        {
                                            Do<int>(new Foo<int>());
                                        }
                                     }
                                }
                """;

            await TestCSAsync(Source,
                "dotnet_code_quality.CA1859.api_surface = all",
                VerifyCS.Diagnostic(UseConcreteTypeAnalyzer.UseConcreteTypeForParameter)
                        .WithLocation(0)
                        .WithArguments("foo", "Example.IFoo<T>", "Example.Foo<int>"));
        }

        [TestMethod]
        public async Task ShouldTrigger2()
        {
            const string Source = """
                                namespace Example
                                {
                                    public interface IFoo<T>
                                    {
                                        void Bar();
                                    }

                                    public class Foo<T> : IFoo<T>
                                    {
                                        public void Bar() { }
                                    }

                                    public static class Tester
                                    {
                                        private static void Do<T>(IFoo<T> {|#0:foo|})
                                        {
                                            foo.Bar();
                                        }

                                        private static void MakeCall<T>()
                                        {
                                            Do<T>(new Foo<T>());
                                        }
                                     }
                                }
                """;

            await TestCSAsync(Source,
                VerifyCS.Diagnostic(UseConcreteTypeAnalyzer.UseConcreteTypeForParameter)
                        .WithLocation(0)
                        .WithArguments("foo", "Example.IFoo<T>", "Example.Foo<T>"));
        }

        [TestMethod]
        public async Task ShouldTrigger3()
        {
            const string Source = """
                #nullable enable

                                using System;
                                using System.IO;

                                namespace Example
                                {
                                    internal class C
                                    {
                                        private MemoryStream? _stream;

                                        private Stream {|#0:GetStream|}()
                                        {
                                            return _stream ?? Create();
                                        }

                                        private MemoryStream Create() => new MemoryStream();
                                    }
                                }

                """;

            await TestCSAsync(Source,
                VerifyCS.Diagnostic(UseConcreteTypeAnalyzer.UseConcreteTypeForMethodReturn)
                        .WithLocation(0)
                        .WithArguments("GetStream", "System.IO.Stream", "System.IO.MemoryStream"));
        }

        [TestMethod]
        public async Task ShouldTrigger4()
        {
            const string Source = """
                #nullable enable

                                using System;
                                using System.IO;

                                namespace Example
                                {
                                    internal class C
                                    {
                                        private MemoryStream? _stream;

                                        private Stream? {|#0:GetStream|}()
                                        {
                                            return _stream ?? Create();
                                        }

                                        private MemoryStream? Create() => new MemoryStream();
                                    }
                                }

                """;

            await TestCSAsync(Source,
                VerifyCS.Diagnostic(UseConcreteTypeAnalyzer.UseConcreteTypeForMethodReturn)
                        .WithLocation(0)
                        .WithArguments("GetStream", "System.IO.Stream?", "System.IO.MemoryStream?"));
        }

        [TestMethod]
        public async Task Params()
        {
            const string Source = """
                                namespace Example
                                {
                                    public interface IFoo
                                    {
                                        void Bar();
                                    }

                                    public class Foo : IFoo
                                    {
                                        public void Bar() {}
                                    }

                                    public class Test
                                    {
                                        private void Method(IFoo {|#0:foo|})
                                        {
                                            foo.Bar();
                                        }

                                        private void Method2(IFoo foo)
                                        {
                                            foo.Bar();
                                        }

                                        private void Caller(IFoo ifoo)
                                        {
                                            Method(new Foo());
                                            Method2(new Foo());
                                            Method2(ifoo);
                                        }
                                    }
                                }
                """;

            await TestCSAsync(Source,
                VerifyCS.Diagnostic(UseConcreteTypeAnalyzer.UseConcreteTypeForParameter)
                        .WithLocation(0)
                        .WithArguments("foo", "Example.IFoo", "Example.Foo"));
        }

        [TestMethod]
        public async Task Conditional()
        {
            const string Source = """
                #nullable enable
                            namespace Example
                            {
                                public interface IFoo
                                {
                                    void Bar();
                                }

                                public class Foo : IFoo
                                {
                                    public void Bar() {}
                                }

                                public class FooProvider
                                {
                                    public Foo Foo { get { return new Foo(); } }
                                }

                                public class AttributeData
                                {
                                    public SyntaxReference? ApplicationReference { get; }
                                }

                                public abstract class SyntaxReference
                                {
                                    public abstract SyntaxNode GetSyntax();
                                }

                                public abstract class SyntaxNode
                                {
                                    public Location GetLocation() => new();
                                }

                                public class Location
                                {
                                }

                                public class Test
                                {
                                    private IFoo? {|#0:Method1|}(FooProvider? provider)
                                    {
                                        return provider?.Foo;
                                    }

                                    private void Method2()
                                    {
                                        AttributeData attr = new();
                                        _ = attr.ApplicationReference?.GetSyntax().GetLocation();
                                    }
                                }
                            }
                """;

            await TestCSAsync(Source,
                VerifyCS.Diagnostic(UseConcreteTypeAnalyzer.UseConcreteTypeForMethodReturn)
                        .WithLocation(0)
                        .WithArguments("Method1", "Example.IFoo?", "Example.Foo?"));
        }

        [TestMethod]
        public async Task Tuples()
        {
            const string Source = """
                            namespace Example
                            {
                                public interface IFoo
                                {
                                    void Bar();
                                }

                                public class Foo : IFoo
                                {
                                    public void Bar() {}
                                }

                                public class Test
                                {
                                    private IFoo {|#0:MethodTuple|}(int x)
                                    {
                                        switch (x)
                                        {
                                            case 0:
                                            {
                                                Foo l; IFoo m;
                                                (l, m) = MakeTuple();
                                                return l;
                                            }

                                            case 1:
                                            {
                                                var (l, m) = MakeTuple();
                                                return l;
                                            }

                                            default: return new Foo();
                                        }
                                    }

                                    public (Foo, IFoo) MakeTuple()
                                    {
                                        return (new Foo(), new Foo());
                                    }
                                }
                            }
                """;

            await TestCSAsync(Source,
                VerifyCS.Diagnostic(UseConcreteTypeAnalyzer.UseConcreteTypeForMethodReturn)
                        .WithLocation(0)
                        .WithArguments("MethodTuple", "Example.IFoo", "Example.Foo"));
        }

        [TestMethod]
        [DataRow("Pair<List<int>, int[], bool>", "T1, T2, T3", "T2", "T1")]
        [DataRow("Pair<List<int>, int[]>", "T1, T2", "T2", "T1")]
        [DataRow("Pair<int>", "T", "int[]", "List<int>")]
        [DataRow("Pair", "", "int[]", "List<int>")]
        public async Task ShouldNotTrigger_CustomDeconstruction(string type, string typeParameters, string firstType, string secondType)
        {
            string declaration = string.IsNullOrEmpty(typeParameters) ? "Pair" : $"Pair<{typeParameters}>";
            await TestCSAsync($$"""
                using System.Collections.Generic;

                public class PairConsumer
                {
                    public void M()
                    {
                        IList<int> x = new List<int>(), y = new int[0];
                        (x, y) = new {{type}}();
                        x.Clear();
                        y.Clear();
                        var (a, b) = new {{type}}();
                    }
                }

                public sealed class {{declaration}}
                {
                    public void Deconstruct(out {{firstType}} first, out {{secondType}} second)
                    {
                        first = default;
                        second = default;
                    }
                }
                """);
        }

        [TestMethod]
        [DataRow("(x, y)", "new Pair()")]
        [DataRow("(x, y)", "(Pair)MakeTuple()")]
        [DataRow("(x, y)", "(new int[0], new List<int>())")]
        [DataRow("(_, (x, y))", "(0, new Pair())")]
        public async Task ShouldNotTrigger_UnknownDeconstruction(string target, string value)
        {
            await TestCSAsync($$"""
                using System.Collections.Generic;

                public class C
                {
                    public void M()
                    {
                        IList<int> x = new List<int>(), y = new int[0];
                        {{target}} = {{value}};
                        x.Clear();
                        y.Clear();
                    }

                    public (List<int>, int[]) MakeTuple() => (new List<int>(), new int[0]);
                }

                public sealed class Pair
                {
                    public static explicit operator Pair((List<int>, int[]) value) => new Pair();
                }

                public static class Extensions
                {
                    public static void Deconstruct(this Pair pair, out int[] first, out List<int> second)
                    {
                        first = new int[0];
                        second = new List<int>();
                    }
                }
                """);
        }

        [TestMethod]
        public async Task ShouldNotTrigger_ParameterReassignedByCustomDeconstruction()
        {
            await TestCSAsync("""
                using System.Collections.Generic;

                public class C
                {
                    public void Run() => Use(new List<int>());

                    private void Use(IList<int> items)
                    {
                        (items, _) = new Pair();
                        items.Clear();
                    }
                }

                public sealed class Pair
                {
                    public void Deconstruct(out int[] first, out int second)
                    {
                        first = new int[0];
                        second = 0;
                    }
                }
                """);
        }

        [TestMethod]
        [DataRow("(x, y)", "(int[], List<int>)", "(new int[0], new List<int>())")]
        [DataRow("(_, _, _, _, _, _, _, x, y)", "(int, int, int, int, int, int, int, int[], List<int>)", "(0, 0, 0, 0, 0, 0, 0, new int[0], new List<int>())")]
        [DataRow("(_, (x, y))", "(int, (int[], List<int>))", "(0, (new int[0], new List<int>()))")]
        public async Task ShouldNotTrigger_TupleDeconstructionWithDifferentAssignments(string target, string returnType, string value)
        {
            await TestCSAsync($$"""
                using System.Collections.Generic;

                public class C
                {
                    public void M()
                    {
                        IList<int> x = new List<int>(), y = new int[0];
                        {{target}} = Make();
                        x.Clear();
                        y.Clear();
                    }

                    public {{returnType}} Make() => {{value}};
                }
                """);
        }

        [TestMethod]
        [DataRow("(x, y)", "(List<int>, int[])", "(new List<int>(), new int[0])")]
        [DataRow("(_, _, _, _, _, _, _, x, y)", "(int, int, int, int, int, int, int, List<int>, int[])", "(0, 0, 0, 0, 0, 0, 0, new List<int>(), new int[0])")]
        [DataRow("(_, (x, y))", "(int, (List<int>, int[]))", "(0, (new List<int>(), new int[0]))")]
        public async Task ShouldTrigger_TupleDeconstruction(string target, string returnType, string value)
        {
            await TestCSAsync($$"""
                using System.Collections.Generic;

                public class C
                {
                    public void M()
                    {
                        IList<int> {|#0:x|}, {|#1:y|};
                        {{target}} = Make();
                        x.Clear();
                        y.GetEnumerator();
                    }

                    public {{returnType}} Make() => {{value}};
                }
                """,
                VerifyCS.Diagnostic(UseConcreteTypeAnalyzer.UseConcreteTypeForLocal)
                    .WithLocation(0).WithArguments("x", "System.Collections.Generic.IList<int>", "System.Collections.Generic.List<int>"),
                VerifyCS.Diagnostic(UseConcreteTypeAnalyzer.UseConcreteTypeForLocal)
                    .WithLocation(1).WithArguments("y", "System.Collections.Generic.IList<int>", "int[]"));
        }

        [TestMethod]
        public async Task Locals()
        {
            const string Source = """
                #nullable enable
                            using System;

                            namespace Example
                            {
                                public interface IFoo
                                {
                                    void Bar();
                                }

                                public class Foo : IFoo
                                {
                                    public void Bar() {}
                                }

                                public class Test
                                {
                                    private static readonly Foo _fooField = new();
                                    private Foo FooMethod() => new Foo();
                                    private void FooRefMethod(ref Foo x) { }
                                    private void FooOutMethod(out Foo x) { x = new Foo(); }
                                    private Foo FooProp { get { return _fooField; } }

                                    private static readonly IFoo _ifooField = (IFoo)new Foo();
                                    private IFoo IFooMethod() => _ifooField;
                                    private void IFooRefMethod(ref IFoo x) { }
                                    private void IFooOutMethod(out IFoo x) { x = new Foo(); }
                                    private IFoo IFooProp { get { return _ifooField; } }

                                    public void Method(int x, Foo fooParam, IFoo ifooParam)
                                    {
                                        Foo fooLocal = new Foo();
                                        Foo[] fooArray = new Foo[0];
                                        Func<Foo> fooDelegate = FooMethod;

                                        IFoo ifooLocal = new Foo();
                                        IFoo[] ifooArray = new IFoo[0];
                                        Func<IFoo> ifooDelegate = IFooMethod;

                                        IFoo? {|#0:l0|} = null;
                                        IFoo? l1 = new Foo();
                                        IFoo? l2 = new Foo();
                                        IFoo? l3 = new Foo();
                                        IFoo? l4 = new Foo();
                                        IFoo? l5 = new Foo();
                                        IFoo? l6 = new Foo();
                                        IFoo? l7 = new Foo();
                                        IFoo? l8 = new Foo();
                                        IFoo? l9 = new Foo();

                                        switch (x)
                                        {
                                            case 0: l0 = new Foo(); break;
                                            case 1: l0 = null; break;
                                            case 2: l0 = null!; break;
                                            case 3: l0 = _fooField; break;
                                            case 4: l0 = fooArray[0]; break;
                                            case 5: l0 = FooProp; break;
                                            case 6: l0 = fooLocal; break;
                                            case 7: l0 = fooParam; break;
                                            case 8: l0 = FooMethod(); break;
                                            case 9: l0 = fooDelegate(); break;
                                        }

                                        l1 = ifooLocal;
                                        l2 = _ifooField;
                                        l3 = ifooArray[0];
                                        l4 = IFooProp;
                                        l5 = IFooMethod();
                                        l6 = ifooParam;
                                        l7 = ifooDelegate();
                                        IFooRefMethod(ref l8);
                                        IFooOutMethod(out l9);

                                        // induce virtual calls to trigger the diags
                                        l0?.Bar();
                                        l1?.Bar();
                                        l2?.Bar();
                                        l3?.Bar();
                                        l4?.Bar();
                                        l5?.Bar();
                                        l6?.Bar();
                                        l7?.Bar();
                                        l8?.Bar();
                                        l9?.Bar();
                                    }
                                }
                            }
                """;

            await TestCSAsync(Source,
                VerifyCS.Diagnostic(UseConcreteTypeAnalyzer.UseConcreteTypeForLocal)
                        .WithLocation(0)
                        .WithArguments("l0", "Example.IFoo?", "Example.Foo?"));
        }

        [TestMethod]
        public async Task Complex()
        {
            const string Source = """
                #pragma warning disable CS0619

                            namespace Example
                            {
                                public interface IFoo
                                {
                                    void Bar();
                                }

                                public class Foo : IFoo
                                {
                                    public void Bar() {}
                                }

                                public class Test
                                {
                                    IFoo {|#0:f0|} = MakeFoo();
                                    IFoo {|#1:f1|} = new Foo();
                                    IFoo {|#2:f2|};
                                    IFoo {|#3:f3|};
                                    IFoo {|#4:f4|};
                                    IFoo {|#5:f5|};
                                    IFoo {|#6:f6|};

                                    public Test(int x)
                                    {
                                        f2 = MakeFoo();
                                        f3 = (x == 0) ? new Foo() : MakeFoo();
                                        f4 = new Foo();
                                        f5 ??= MakeFoo();
                                        f6 = MakeFoo() ?? MakeFoo();
                                    }

                                    public void M(int x)
                                    {
                                        IFoo {|#7:l0|} = MakeFoo();
                                        IFoo {|#8:l1|} = (x == 0) ? new Foo() : MakeFoo();
                                        IFoo {|#9:l2|} = new Foo();
                                        IFoo {|#10:l3|}; l3 = MakeFoo();
                                        IFoo {|#11:l4|}; l4 = (x == 0) ? new Foo() : MakeFoo();
                                        IFoo {|#12:l5|}; l5 = new Foo();
                                        IFoo {|#13:l6|}; l6 = null; l6 ??= MakeFoo();
                                        IFoo {|#14:l7|}; l7 = MakeFoo() ?? MakeFoo();

                                        // make virtual calls so the analyzer will trigger
                                        l0.Bar();
                                        l1.Bar();
                                        l2.Bar();
                                        l3.Bar();
                                        l4.Bar();
                                        l5.Bar();
                                        l6.Bar();
                                        l7.Bar();
                                        f0.Bar();
                                        f1.Bar();
                                        f2.Bar();
                                        f3.Bar();
                                        f4.Bar();
                                        f5.Bar();
                                        f6.Bar();
                                    }

                                    static Foo MakeFoo() => new Foo();
                                }
                            }
                """;

            await TestCSAsync(Source,
                VerifyCS.Diagnostic(UseConcreteTypeAnalyzer.UseConcreteTypeForField)
                    .WithLocation(0)
                    .WithArguments("f0", "Example.IFoo", "Example.Foo"),

                VerifyCS.Diagnostic(UseConcreteTypeAnalyzer.UseConcreteTypeForField)
                    .WithLocation(1)
                    .WithArguments("f1", "Example.IFoo", "Example.Foo"),

                VerifyCS.Diagnostic(UseConcreteTypeAnalyzer.UseConcreteTypeForField)
                    .WithLocation(2)
                    .WithArguments("f2", "Example.IFoo", "Example.Foo"),

                VerifyCS.Diagnostic(UseConcreteTypeAnalyzer.UseConcreteTypeForField)
                    .WithLocation(3)
                    .WithArguments("f3", "Example.IFoo", "Example.Foo"),

                VerifyCS.Diagnostic(UseConcreteTypeAnalyzer.UseConcreteTypeForField)
                    .WithLocation(4)
                    .WithArguments("f4", "Example.IFoo", "Example.Foo"),

                VerifyCS.Diagnostic(UseConcreteTypeAnalyzer.UseConcreteTypeForField)
                    .WithLocation(5)
                    .WithArguments("f5", "Example.IFoo", "Example.Foo"),

                VerifyCS.Diagnostic(UseConcreteTypeAnalyzer.UseConcreteTypeForField)
                    .WithLocation(6)
                    .WithArguments("f6", "Example.IFoo", "Example.Foo"),

                VerifyCS.Diagnostic(UseConcreteTypeAnalyzer.UseConcreteTypeForLocal)
                    .WithLocation(7)
                    .WithArguments("l0", "Example.IFoo", "Example.Foo"),

                VerifyCS.Diagnostic(UseConcreteTypeAnalyzer.UseConcreteTypeForLocal)
                    .WithLocation(8)
                    .WithArguments("l1", "Example.IFoo", "Example.Foo"),

                VerifyCS.Diagnostic(UseConcreteTypeAnalyzer.UseConcreteTypeForLocal)
                    .WithLocation(9)
                    .WithArguments("l2", "Example.IFoo", "Example.Foo"),

                VerifyCS.Diagnostic(UseConcreteTypeAnalyzer.UseConcreteTypeForLocal)
                    .WithLocation(10)
                    .WithArguments("l3", "Example.IFoo", "Example.Foo"),

                VerifyCS.Diagnostic(UseConcreteTypeAnalyzer.UseConcreteTypeForLocal)
                    .WithLocation(11)
                    .WithArguments("l4", "Example.IFoo", "Example.Foo"),

                VerifyCS.Diagnostic(UseConcreteTypeAnalyzer.UseConcreteTypeForLocal)
                    .WithLocation(12)
                    .WithArguments("l5", "Example.IFoo", "Example.Foo"),

                VerifyCS.Diagnostic(UseConcreteTypeAnalyzer.UseConcreteTypeForLocal)
                    .WithLocation(13)
                    .WithArguments("l6", "Example.IFoo", "Example.Foo?"),

                VerifyCS.Diagnostic(UseConcreteTypeAnalyzer.UseConcreteTypeForLocal)
                    .WithLocation(14)
                    .WithArguments("l7", "Example.IFoo", "Example.Foo"));
        }

        [TestMethod]
        public async Task Fields()
        {
            const string Source = """
                #nullable enable
                            using System;

                            namespace Example
                            {
                                public interface IFoo
                                {
                                    void Bar();
                                }

                                public class Foo : IFoo
                                {
                                    public void Bar() {}
                                }

                                public class Test
                                {
                                    private static readonly Foo _fooField = new();
                                    private Foo FooMethod() => new Foo();
                                    private void FooRefMethod(ref Foo x) { }
                                    private void FooOutMethod(out Foo x) { x = new Foo(); }
                                    private Foo FooProp { get { return _fooField; } }

                                    private static readonly IFoo _ifooField = (IFoo)new Foo();
                                    private IFoo IFooMethod() => _ifooField;
                                    private void IFooRefMethod(ref IFoo x) { }
                                    private void IFooOutMethod(out IFoo x) { x = new Foo(); }
                                    private IFoo IFooProp { get { return _ifooField; } }

                                    private IFoo? {|#0:l0|} = null;
                                    private IFoo? l1 = new Foo();
                                    private IFoo? l2 = new Foo();
                                    private IFoo? l3 = new Foo();
                                    private IFoo? l4 = new Foo();
                                    private IFoo? l5 = new Foo();
                                    private IFoo? l6 = new Foo();
                                    private IFoo? l7 = new Foo();
                                    private IFoo? l8 = new Foo();
                                    private IFoo? l9 = new Foo();
                                    public IFoo? l10 = new Foo();
                                    internal IFoo? l11 = new Foo();

                                    public void Method(int x, Foo fooParam, IFoo ifooParam)
                                    {
                                        Foo fooLocal = new Foo();
                                        Foo[] fooArray = new Foo[0];
                                        Func<Foo> fooDelegate = FooMethod;

                                        IFoo ifooLocal = new Foo();
                                        IFoo[] ifooArray = new IFoo[0];
                                        Func<IFoo> ifooDelegate = IFooMethod;

                                        switch (x)
                                        {
                                            case 0: l0 = new Foo(); break;
                                            case 1: l0 = null; break;
                                            case 2: l0 = null!; break;
                                            case 3: l0 = _fooField; break;
                                            case 4: l0 = fooArray[0]; break;
                                            case 5: l0 = FooProp; break;
                                            case 6: l0 = fooLocal; break;
                                            case 7: l0 = fooParam; break;
                                            case 8: l0 = FooMethod(); break;
                                            case 9: l0 = fooDelegate(); break;
                                        }

                                        l1 = ifooLocal;
                                        l2 = _ifooField;
                                        l3 = ifooArray[0];
                                        l4 = IFooProp;
                                        l5 = IFooMethod();
                                        l6 = ifooParam;
                                        l7 = ifooDelegate();
                                        IFooRefMethod(ref l8!);
                                        IFooOutMethod(out l9);

                                        // induce virtual calls to trigger the diags
                                        l0?.Bar();
                                        l1?.Bar();
                                        l2?.Bar();
                                        l3?.Bar();
                                        l4?.Bar();
                                        l5?.Bar();
                                        l6?.Bar();
                                        l7?.Bar();
                                        l8?.Bar();
                                        l9?.Bar();
                                        l10?.Bar();
                                        l11?.Bar();
                                    }
                                }
                            }
                """;

            await TestCSAsync(Source,
                VerifyCS.Diagnostic(UseConcreteTypeAnalyzer.UseConcreteTypeForField)
                        .WithLocation(0)
                        .WithArguments("l0", "Example.IFoo?", "Example.Foo?"));
        }

        [TestMethod]
        public async Task Properties()
        {
            const string Source = """
                #nullable enable
                            using System;

                            namespace Example
                            {
                                public interface IFoo
                                {
                                    void Bar();
                                }

                                public class Foo : IFoo
                                {
                                    public void Bar() {}
                                }

                                public class Test
                                {
                                    private Foo _f = new Foo();

                                    private IFoo {|#0:P0|} { get { return new Foo(); } }
                                    private IFoo {|#1:P1|} { get; } = new Foo();
                                    private IFoo {|#2:P2|} => new Foo();
                                    private IFoo {|#3:P3|} => _f;
                                    private IFoo {|#4:P4|} { get { return _f; } }
                                    private IFoo? {|#5:P5|} { get; set; }
                                    private IFoo? P6 { get; set; }

                                    public void M(IFoo ifoo)
                                    {
                                        P5 = new Foo();
                                        P6 = ifoo;

                                        // induce virtual calls to trigger the diags
                                        P0.Bar();
                                        P1.Bar();
                                        P2.Bar();
                                        P3.Bar();
                                        P4.Bar();
                                        P5.Bar();
                                        P6.Bar();
                                    }
                                }
                            }
                """;

            await TestCSAsync(Source,
                VerifyCS.Diagnostic(UseConcreteTypeAnalyzer.UseConcreteTypeForProperty)
                        .WithLocation(0)
                       .WithArguments("P0", "Example.IFoo", "Example.Foo"),
                VerifyCS.Diagnostic(UseConcreteTypeAnalyzer.UseConcreteTypeForProperty)
                        .WithLocation(1)
                        .WithArguments("P1", "Example.IFoo", "Example.Foo"),
                VerifyCS.Diagnostic(UseConcreteTypeAnalyzer.UseConcreteTypeForProperty)
                        .WithLocation(2)
                        .WithArguments("P2", "Example.IFoo", "Example.Foo"),
                VerifyCS.Diagnostic(UseConcreteTypeAnalyzer.UseConcreteTypeForProperty)
                        .WithLocation(3)
                        .WithArguments("P3", "Example.IFoo", "Example.Foo"),
                VerifyCS.Diagnostic(UseConcreteTypeAnalyzer.UseConcreteTypeForProperty)
                        .WithLocation(4)
                        .WithArguments("P4", "Example.IFoo", "Example.Foo"),
                VerifyCS.Diagnostic(UseConcreteTypeAnalyzer.UseConcreteTypeForProperty)
                        .WithLocation(5)
                        .WithArguments("P5", "Example.IFoo?", "Example.Foo?"));
        }

        [TestMethod]
        public async Task Methods()
        {
            const string Source = """
                            using System;
                            using System.Threading.Tasks;

                            namespace Example
                            {
                                public interface IFoo
                                {
                                    void Bar();
                                }

                                public class Foo : IFoo
                                {
                                    public void Bar() {}
                                }

                                public interface I4
                                {
                                    IFoo M4();
                                }

                                public class Test : I4
                                {
                                    public IFoo M1() => new Foo();
                                    internal IFoo M2() => new Foo();
                                    private IFoo {|#0:M3|}() => new Foo();
                                    IFoo I4.M4() => new Foo();
                                    private static IFoo M5() => new Foo();
                                    private IFoo M6() => new Foo();

                                    private async Task<string> M7(Task stuff)
                                    {
                                        await stuff;
                                        return "Hello";
                                    }

                                    private async Task<IFoo> M8(Task stuff)
                                    {
                                        await stuff;
                                        return (IFoo)new Foo();
                                    }

                                    private static Func<IFoo> _func = M5;

                                    private void Trigger() => Dispatch(M6);
                                    private void Dispatch(Func<IFoo> func) => func();
                                }
                            }
                """;

            await TestCSAsync(Source,
                VerifyCS.Diagnostic(UseConcreteTypeAnalyzer.UseConcreteTypeForMethodReturn)
                        .WithLocation(0)
                        .WithArguments("M3", "Example.IFoo", "Example.Foo"));
        }

        [TestMethod]
        public async Task OutParams()
        {
            const string Source = """
                            namespace Example
                            {
                                public interface IFoo
                                {
                                    void Bar();
                                }

                                public class Foo : IFoo
                                {
                                    public void Bar() {}
                                }

                                public class Test
                                {
                                    public void M1()
                                    {
                                        if (!GetIFoo(out var f))
                                        {
                                            f = new Foo();
                                        }

                                        f.Bar();
                                    }

                                    public bool GetIFoo(out IFoo ifoo)
                                    {
                                        ifoo = new Foo();
                                        return true;
                                    }
                                }
                            }
                """;

            await TestCSAsync(Source);
        }

        [TestMethod, WorkItem(6852, "https://github.com/dotnet/roslyn-analyzers/issues/6852")]
        public async Task ShouldNotCrashForInvocationsIntoMetadata()
        {
            const string Source = """
                using System;

                class C
                {
                    private void M(ValueTuple<Action> vt)
                    {
                        vt.Item1();
                    }
                }

                """;

            await TestCSAsync(Source);
        }

        private async Task TestCSAsync([StringSyntax("C#-test")] string source, params DiagnosticResult[] diagnosticResults)
        {
            var test = new VerifyCS.Test
            {
                TestCode = source,
                ReferenceAssemblies = ReferenceAssemblies.Net.Net70,
                LanguageVersion = CodeAnalysis.CSharp.LanguageVersion.Preview,
            };

            test.ExpectedDiagnostics.AddRange(diagnosticResults);
            await test.RunAsync(TestContext.CancellationToken);
        }

        private async Task TestCSAsync([StringSyntax("C#-test")] string source, string editorConfigText, params DiagnosticResult[] diagnosticResults)
        {
            var test = new VerifyCS.Test
            {
                TestCode = source,
                ReferenceAssemblies = ReferenceAssemblies.Net.Net70,
                LanguageVersion = CodeAnalysis.CSharp.LanguageVersion.Preview,
                TestState =
                {
                    AnalyzerConfigFiles =
                    {
                        ("/.editorconfig", $"""
                            root = true
                            [*]
                            {editorConfigText}
                            """)
                    }
                }
            };

            test.ExpectedDiagnostics.AddRange(diagnosticResults);
            await test.RunAsync(TestContext.CancellationToken);
        }
    }
}
