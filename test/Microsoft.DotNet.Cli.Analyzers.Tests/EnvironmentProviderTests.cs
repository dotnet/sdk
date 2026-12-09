// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Immutable;
using System.Composition;
using System.Composition.Hosting;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Microsoft.DotNet.Cli.Analyzers;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.DotNet.Cli.Analyzers.Tests;

// These isolated compiler/workspace tests deliberately do not consume the redist SDK.
[TestClass]
public sealed class EnvironmentProviderTests
{
    private const string SourceRoot = "/repo/src/Cli/";
    private const string DefaultPath = SourceRoot + "dotnet/Commands/Sample.cs";
    private const string Stubs = """
        #nullable enable
        using System;
        using System.Linq;
        using Microsoft.DotNet.Cli;
        using Microsoft.DotNet.Cli.Utils;
        using E = System.Environment;
        using static System.Environment;
        namespace Microsoft.DotNet.Cli
        {
            public abstract class CommandBase { }
            public abstract class CommandBase<T> : CommandBase { }
            public class ForwardingApp { }
        }
        namespace Microsoft.DotNet.Cli.Utils
        {
            public interface ICommand { }
            public interface IEnvironmentProvider
            {
                string? GetEnvironmentVariable(string name);
                string? GetEnvironmentVariable(string variable, EnvironmentVariableTarget target);
            }
            public class EnvironmentProvider : IEnvironmentProvider
            {
                public string? GetEnvironmentVariable(string name) => null;
                public string? GetEnvironmentVariable(string variable, EnvironmentVariableTarget target) => null;
            }
            public class ForwardingAppImplementation { }
            public class MSBuildForwardingAppWithoutLogging { }
        }
        namespace Microsoft.DotNet.Cli.CommandFactory { public class CommandSpec { } }
        namespace System.CommandLine { public class Command { } }
        """;

    [TestMethod]
    [DataRow("class C : CommandBase { public C() { _ = Environment.GetEnvironmentVariable(\"X\"); } }")]
    [DataRow("class C : CommandBase<int> { public C() { _ = E.GetEnvironmentVariable(\"X\"); } }")]
    [DataRow("class C : CommandBase { public C() { _ = GetEnvironmentVariable(\"X\"); } }")]
    [DataRow("class C : CommandBase { public C() { _ = global::System.Environment.GetEnvironmentVariable(\"X\", EnvironmentVariableTarget.Process); } }")]
    [DataRow("class C : CommandBase { string? x = Environment.GetEnvironmentVariable(\"X\"); }")]
    [DataRow("class C : CommandBase { public event Action Ready = () => Environment.GetEnvironmentVariable(\"X\"); }")]
    [DataRow("class C : CommandBase { static string? X { get; } = Environment.GetEnvironmentVariable(\"X\"); }")]
    [DataRow("class C(string? value) : CommandBase { public C() : this(Environment.GetEnvironmentVariable(\"X\")) { } }")]
    [DataRow("class B(string? x) : CommandBase; class C() : B(Environment.GetEnvironmentVariable(\"X\"));")]
    [DataRow("class C : CommandBase { public C() { Func<string?> f = () => Environment.GetEnvironmentVariable(\"X\"); } }")]
    [DataRow("class C : CommandBase { public C() { string? Read() => Environment.GetEnvironmentVariable(\"X\"); _ = Read(); } }")]
    [DataRow("class C { public static CommandBase Create() { _ = Environment.GetEnvironmentVariable(\"X\"); return null!; } }")]
    [DataRow("class C { public void M() { ICommand Create() { _ = Environment.GetEnvironmentVariable(\"X\"); return null!; } } }")]
    [DataRow("class C { public static System.CommandLine.Command Create() => new D(Environment.GetEnvironmentVariable(\"X\")); } class D(string? x) : System.CommandLine.Command;")]
    [DataRow("class C { public static ICommand Create() { _ = Environment.GetEnvironmentVariable(\"X\"); return null!; } }")]
    [DataRow("class C : ForwardingApp { public C() { _ = Environment.GetEnvironmentVariable(\"X\"); } }")]
    [DataRow("class C : ForwardingAppImplementation { public C() { _ = Environment.GetEnvironmentVariable(\"X\"); } }")]
    [DataRow("class C : MSBuildForwardingAppWithoutLogging { public C() { _ = Environment.GetEnvironmentVariable(\"X\"); } }")]
    [DataRow("class C { public static Microsoft.DotNet.Cli.CommandFactory.CommandSpec Create() { _ = Environment.GetEnvironmentVariable(\"X\"); return null!; } }")]
    public async Task ReportsConstructionRead(string source)
    {
        ImmutableArray<Diagnostic> diagnostics = await AnalyzeAsync(source);
        Assert.HasCount(1, diagnostics);
        Assert.AreEqual("SDKCLI0001", diagnostics[0].Id);
        Assert.AreEqual(DiagnosticSeverity.Warning, diagnostics[0].Severity);
        Assert.Contains("IEnvironmentProvider", diagnostics[0].GetMessage());
    }

    [TestMethod]
    [DataRow("class C : CommandBase { public void Execute() { _ = Environment.GetEnvironmentVariable(\"X\"); } }")]
    [DataRow("class C { public C() { _ = Environment.GetEnvironmentVariable(\"X\"); } }")]
    [DataRow("class C : CommandBase { string? Read() => Environment.GetEnvironmentVariable(\"X\"); }")]
    [DataRow("class C : CommandBase { string? X => Environment.GetEnvironmentVariable(\"X\"); }")]
    [DataRow("class C : CommandBase { string? X { get { return Environment.GetEnvironmentVariable(\"X\"); } } }")]
    [DataRow("class C : CommandBase { public C(IEnvironmentProvider provider) { _ = provider.GetEnvironmentVariable(\"X\"); } }")]
    [DataRow("class C : CommandBase { public C() { _ = Other.GetEnvironmentVariable(\"X\"); } } static class Other { public static string GetEnvironmentVariable(string x) => x; }")]
    [DataRow("class C : CommandBase { public C() { Environment.SetEnvironmentVariable(\"X\", null); } }")]
    [DataRow("class C : CommandBase { public C() { Func<string, string?> read = Environment.GetEnvironmentVariable; } }")]
    public async Task IgnoresReadsOutsideBoundary(string source)
        => Assert.IsEmpty(await AnalyzeAsync(source));

    [TestMethod]
    [DataRow("/repo/src/Cli/dotnet/CommandFactory/Resolver.cs", 1)]
    [DataRow("Q:\\repo\\src\\Cli\\dotnet\\CommandFactory\\Resolver.cs", 1)]
    [DataRow("/repo/test/Resolver.cs", 0)]
    [DataRow("/repo/src/CliOther/dotnet/CommandFactory/Resolver.cs", 0)]
    [DataRow("/repo/src/Cli/dotnet/Program.cs", 0)]
    [DataRow("/repo/src/Cli/dotnet/Telemetry/Resolver.cs", 0)]
    public async Task ScopesCommandResolutionByPath(string path, int expected)
    {
        string root = path.StartsWith('Q') ? "Q:\\repo\\src\\Cli\\" : SourceRoot;
        Assert.HasCount(expected, await AnalyzeAsync(
            "class C { string? Read() => Environment.GetEnvironmentVariable(\"X\"); }", path, root));
    }

    [TestMethod]
    public async Task SkipsGeneratedCode()
        => Assert.IsEmpty(await AnalyzeAsync(
            "// <auto-generated/>\nclass C : CommandBase { public C() { _ = Environment.GetEnvironmentVariable(\"X\"); } }",
            DefaultPath.Replace(".cs", ".g.cs")));

    [TestMethod]
    public async Task DoesNotRunWithoutRepositoryOptIn()
        => Assert.IsEmpty(await AnalyzeAsync(
            "class C : CommandBase { public C() { _ = Environment.GetEnvironmentVariable(\"X\"); } }", root: null));

    [TestMethod]
    public async Task BaselineDoesNotHideAdjacentNewCall()
    {
        const string source = """
            class C : CommandBase
            {
                public C()
                {
            #pragma warning disable SDKCLI0001 // Existing construction read.
                    _ = Environment.GetEnvironmentVariable("LEGACY");
            #pragma warning restore SDKCLI0001
                    _ = Environment.GetEnvironmentVariable("NEW");
                }
            }
            """;
        ImmutableArray<Diagnostic> diagnostics = await AnalyzeAsync(source);
        Assert.HasCount(1, diagnostics);
        Assert.Contains("\"NEW\"", diagnostics[0].Location.SourceTree!.GetText(CancellationToken.None)
            .ToString(diagnostics[0].Location.SourceSpan));
    }

    [TestMethod]
    [DataRow("IEnvironmentProvider provider", "_ = 0;", true)]
    [DataRow("IEnvironmentProvider? provider", "_ = 0;", false)]
    [DataRow("IEnvironmentProvider first, IEnvironmentProvider second", "_ = 0;", false)]
    [DataRow("", "_ = 0;", false)]
    [DataRow("IEnvironmentProvider parameter", "IEnvironmentProvider local = parameter;", false)]
    [DataRow("", "IEnvironmentProvider local = new EnvironmentProvider();", true)]
    [DataRow("", "IEnvironmentProvider local;", false)]
    [DataRow("IEnvironmentProvider? provider", "if (provider is null) return;", true)]
    [DataRow("IEnvironmentProvider provider", "provider = null;", false)]
    public async Task FixUsesOnlyUnambiguousNonNullableProvider(string parameters, string before, bool expectedFix)
    {
        string source = $$"""
            class C : CommandBase
            {
                public C({{parameters}})
                {
                    {{before}}
                    _ = Environment.GetEnvironmentVariable("X");
                }
            }
            """;
        await VerifyFixAsync(source, expectedFix);
    }

    [TestMethod]
    public async Task FixSupportsBothOverloads()
        => await VerifyFixAsync("""
            class C : CommandBase
            {
                public C(IEnvironmentProvider provider)
                {
                    _ = Environment.GetEnvironmentVariable("X", EnvironmentVariableTarget.User);
                }
            }
            """, expectedFix: true);

    [TestMethod]
    public async Task FixDeclinesUnavailableProviderOverload()
        => await VerifyFixAsync("""
            class C : CommandBase
            {
                public C(IEnvironmentProvider provider)
                {
                    _ = Environment.GetEnvironmentVariable("X", EnvironmentVariableTarget.User);
                }
            }
            """, expectedFix: false, Stubs.Replace(
                "string? GetEnvironmentVariable(string variable, EnvironmentVariableTarget target);", ""));

    [TestMethod]
    public async Task FixDeclinesIncompatibleNamedArgument()
        => await VerifyFixAsync("""
            class C : CommandBase
            {
                public C(IEnvironmentProvider provider)
                {
                    _ = Environment.GetEnvironmentVariable(variable: "X");
                }
            }
            """, expectedFix: false);

    [TestMethod]
    [DataRow("E.GetEnvironmentVariable")]
    [DataRow("GetEnvironmentVariable")]
    [DataRow("global::System.Environment.GetEnvironmentVariable")]
    [DataRow("global::System./* retain receiver comment */Environment.GetEnvironmentVariable")]
    public async Task FixHandlesAliasAndStaticImports(string call)
        => await VerifyFixAsync($$"""
            class C : CommandBase
            {
                public C(IEnvironmentProvider @event)
                {
                    _ = {{call}}("X" /* retain argument comment */);
                }
            }
            """, expectedFix: true);

    [TestMethod]
    public async Task FixUsesInterfaceForExplicitImplementation()
        => await VerifyFixAsync("""
            sealed class Provider : IEnvironmentProvider
            {
                string? IEnvironmentProvider.GetEnvironmentVariable(string name) => null;
                string? IEnvironmentProvider.GetEnvironmentVariable(string name, EnvironmentVariableTarget target) => null;
            }
            class C : CommandBase
            {
                public C(Provider provider)
                {
                    _ = Environment.GetEnvironmentVariable("X");
                }
            }
            """, expectedFix: true);

    [TestMethod]
    [DataRow(false, true)]
    [DataRow(true, false)]
    public async Task FixRespectsStaticContext(bool isStatic, bool expectedFix)
        => await VerifyFixAsync($$"""
            class C : CommandBase
            {
                private readonly IEnvironmentProvider _provider = new EnvironmentProvider();
                public {{(isStatic ? "static " : "")}}CommandBase Create()
                {
                    _ = Environment.GetEnvironmentVariable("X");
                    return thisPlaceholder;
                }
                private static CommandBase thisPlaceholder = null!;
            }
            """, expectedFix);

    private static async Task VerifyFixAsync(string source, bool expectedFix, string? stubs = null)
    {
        using AdhocWorkspace workspace = new();
        Project project = workspace.AddProject("Fix", LanguageNames.CSharp)
            .WithCompilationOptions(new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable))
            .WithParseOptions(new CSharpParseOptions(LanguageVersion.Preview))
            .AddMetadataReferences(GetReferences());
        Document document = project.AddDocument("Sample.cs", SourceText.From((stubs ?? Stubs) + "\n" + source), filePath: DefaultPath);
        Compilation compilation = (await document.Project.GetCompilationAsync())!;
        AssertNoErrors(compilation);
        ImmutableArray<Diagnostic> diagnostics = await GetDiagnosticsAsync(compilation, SourceRoot);
        Assert.HasCount(1, diagnostics);
        List<CodeAction> actions = [];
        using CompositionHost composition = new ContainerConfiguration()
            .WithAssembly(typeof(UseEnvironmentProviderCodeFixProvider).Assembly).CreateContainer();
        CodeFixProvider fixer = composition.GetExport<CodeFixProvider>();
        await fixer.RegisterCodeFixesAsync(new CodeFixContext(document, diagnostics[0],
            (action, _) => actions.Add(action), CancellationToken.None));
        Assert.HasCount(expectedFix ? 1 : 0, actions);
        if (expectedFix)
        {
            ImmutableArray<CodeActionOperation> operations = await actions[0].GetOperationsAsync(CancellationToken.None);
            Solution fixedSolution = operations.OfType<ApplyChangesOperation>().Single().ChangedSolution;
            Document fixedDocument = fixedSolution.GetDocument(document.Id)!;
            AssertNoErrors((await fixedDocument.Project.GetCompilationAsync())!);
            string fixedSource = (await fixedDocument.GetTextAsync()).ToString();
            Assert.Contains(").GetEnvironmentVariable(\"X\"", fixedSource);
            if (source.Contains("/* retain argument comment */"))
            {
                Assert.Contains("/* retain argument comment */", fixedSource);
            }
            if (source.Contains("/* retain receiver comment */"))
            {
                Assert.Contains("/* retain receiver comment */", fixedSource);
            }
            Assert.IsEmpty(await GetDiagnosticsAsync((await fixedDocument.Project.GetCompilationAsync())!, SourceRoot));
        }
    }

    private static async Task<ImmutableArray<Diagnostic>> AnalyzeAsync(
        string source, string path = DefaultPath, string? root = SourceRoot)
    {
        SyntaxTree tree = CSharpSyntaxTree.ParseText(Stubs + "\n" + source,
            new CSharpParseOptions(LanguageVersion.Preview), path);
        CSharpCompilation compilation = CSharpCompilation.Create("Sample", [tree], GetReferences(),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        AssertNoErrors(compilation);
        return await GetDiagnosticsAsync(compilation, root);
    }

    private static Task<ImmutableArray<Diagnostic>> GetDiagnosticsAsync(Compilation compilation, string? root)
        => compilation.WithAnalyzers([new UseEnvironmentProviderAnalyzer()],
            new AnalyzerOptions([], new OptionsProvider(root))).GetAnalyzerDiagnosticsAsync();

    private static IEnumerable<MetadataReference> GetReferences()
        => ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Select(path => MetadataReference.CreateFromFile(path));

    private static void AssertNoErrors(Compilation compilation)
        => Assert.IsEmpty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error)
            .Select(d => d.ToString()).ToArray());

    private sealed class OptionsProvider(string? root) : AnalyzerConfigOptionsProvider
    {
        public override AnalyzerConfigOptions GlobalOptions { get; } = new Options(root);
        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => new Options(null);
        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => new Options(null);
    }

    private sealed class Options(string? root) : AnalyzerConfigOptions
    {
        public override bool TryGetValue(string key, out string value)
        {
            value = root ?? "";
            return key == "build_property.CliAnalyzerSourceRoot" && root is not null;
        }
    }
}
