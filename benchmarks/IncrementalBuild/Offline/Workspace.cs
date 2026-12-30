// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CommandLine;
using Microsoft.CodeAnalysis.CompilerServer;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

// Compiles the same C# as one assembly or many, using command lines captured
// from a real SDK build and the installed compiler's own driver.
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
if (args.Length != 7)
{
    throw new ArgumentException("Expected SDK, capture targets, scratch directory, assembly counts, file count, rounds and modes.");
}

string sdk = args[0], scratch = Path.GetFullPath(args[2]);
int[] counts = [.. args[3].Split(',').Select(int.Parse)];
int files = int.Parse(args[4]), rounds = int.Parse(args[5]);
string[] modes = args[6].Split(',');
string roslyn = Path.Combine(sdk, "Roslyn", "bincore");
string dotnet = Path.GetFullPath(Path.Combine(sdk, "..", "..", "dotnet"));

var seed = Seed.Capture(dotnet, args[1], Path.Combine(scratch, "seed"));
var host = new CompilerServerHost(roslyn, null, EmptyCompilerServerLogger.Instance);
var builders = modes.ToDictionary(mode => mode, mode => (IWorkspaceBuilder)(mode switch
{
    "server" => new ServerBuilder(host),
    "workspace" => new WorkspaceBuilder(roslyn, host.AnalyzerAssemblyLoader),
    _ => throw new ArgumentException($"Unknown mode {mode}.")
}));
Console.WriteLine("round,assemblies,files,mode,position,ms,cpu_ms,allocated_mb,gc_pause_ms");
foreach (int count in counts)
{
    var tree = new SourceTree(Path.Combine(scratch, "work"), seed, count, files);
    Dictionary<string, byte[]>? expected = null;
    for (int round = 0; round <= rounds; round++)
    {
        for (int position = 0; position < modes.Length; position++)
        {
            string mode = modes[(position + round) % modes.Length];
            tree.Clean();
            GC.Collect();
            GC.WaitForPendingFinalizers();
            var builder = builders[mode];
            long allocated = GC.GetTotalAllocatedBytes(precise: true);
            var pause = GC.GetTotalPauseDuration();
            var cpu = Environment.CpuUsage.TotalTime;
            long start = Stopwatch.GetTimestamp();
            Run(tree, builder);
            double elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            cpu = Environment.CpuUsage.TotalTime - cpu;
            pause = GC.GetTotalPauseDuration() - pause;
            allocated = GC.GetTotalAllocatedBytes(precise: true) - allocated;
            Console.WriteLine($"{round},{count},{files},{mode},{position},{elapsed:F1},{cpu.TotalMilliseconds:F0},{allocated / 1048576.0:F1},{pause.TotalMilliseconds:F1}");

            var actual = tree.Outputs();
            if (expected == null)
            {
                expected = actual;
                tree.Verify(dotnet);
            }
            else if (tree.Compare(expected, actual) is { } difference)
            {
                throw new InvalidDataException($"{mode} differs from {modes[0]}: {difference}");
            }
        }
    }
    tree.Delete();
}

static void Run(SourceTree tree, IWorkspaceBuilder builder)
{
    foreach (var wave in tree.Waves)
    {
        int failed = 0;
        Parallel.ForEach(wave, new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount }, unit =>
        {
            var (exit, output) = builder.Compile(unit, alone: wave.Length < Environment.ProcessorCount);
            if (exit != 0 || output.Length > 0)
            {
                Console.Error.WriteLine($"{unit.Name}: exit {exit} {output}");
                Interlocked.Increment(ref failed);
            }
        });
        if (failed != 0)
        {
            throw new InvalidDataException($"{failed} compilations reported errors.");
        }
    }
}

internal sealed record Unit(string Name, string Directory, string[] Arguments);

internal interface IWorkspaceBuilder
{
    (int Exit, string Output) Compile(Unit unit, bool alone);
}

// The installed VBCSCompiler request handler without the named pipe. It already
// shares framework metadata between requests.
internal sealed class ServerBuilder(CompilerServerHost host) : IWorkspaceBuilder
{
    public (int Exit, string Output) Compile(Unit unit, bool alone)
    {
        var request = new RunRequest(unit.Name, LanguageNames.CSharp, unit.Directory, Path.GetTempPath(), null, unit.Arguments);
        return host.RunCompilation(request, default) is CompletedBuildResponse response
            ? (response.ReturnCode, response.Output)
            : (-1, "The compiler server rejected the request.");
    }
}

internal sealed class WorkspaceBuilder(string roslyn, IAnalyzerAssemblyLoaderInternal loader) : IWorkspaceBuilder
{
    private readonly WorkspaceState _state = new(roslyn, loader);

    public (int Exit, string Output) Compile(Unit unit, bool alone)
    {
        var output = new StringWriter(CultureInfo.InvariantCulture);
        int exit = new WorkspaceCompiler(_state, unit, alone).Run(output);
        return (exit, output.ToString());
    }
}

internal sealed class WorkspaceState(string roslyn, IAnalyzerAssemblyLoaderInternal loader)
{
    private readonly ConcurrentDictionary<string, Lazy<(ImmutableArray<DiagnosticAnalyzer>, ImmutableArray<ISourceGenerator>, DiagnosticInfo[])>> _extensions = new();
    public string Roslyn { get; } = roslyn;
    public IAnalyzerAssemblyLoaderInternal Loader { get; } = loader;

    public (ImmutableArray<DiagnosticAnalyzer>, ImmutableArray<ISourceGenerator>, DiagnosticInfo[]) Extensions(
        string key, Func<(ImmutableArray<DiagnosticAnalyzer>, ImmutableArray<ISourceGenerator>, DiagnosticInfo[])> create) =>
        _extensions.GetOrAdd(key, _ => new(create)).Value;
}

internal sealed class WorkspaceCompiler(WorkspaceState state, Unit unit, bool alone) : CSharpCompiler(
    CSharpCommandLineParser.Default, null, alone ? unit.Arguments : [.. unit.Arguments, "/parallel-"],
    new BuildPaths(state.Roslyn, unit.Directory, null, Path.GetTempPath()), null, state.Loader)
{
    internal override Func<string, MetadataReferenceProperties, PortableExecutableReference> GetMetadataProvider() =>
        CompilerServerHost.SharedAssemblyReferenceProvider;

    // The IDE already shares analyzer instances between projects.
    protected override void ResolveAnalyzersFromArguments(List<DiagnosticInfo> diagnostics, CommonMessageProvider messageProvider,
        CompilationOptions compilationOptions, bool skipAnalyzers, out ImmutableArray<DiagnosticAnalyzer> analyzers,
        out ImmutableArray<ISourceGenerator> generators)
    {
        string key = $"{skipAnalyzers}|{string.Join('|', Arguments.AnalyzerReferences.Select(r => Path.GetFullPath(r.FilePath, unit.Directory)))}";
        (analyzers, generators, var errors) = state.Extensions(key, () =>
        {
            List<DiagnosticInfo> found = [];
            base.ResolveAnalyzersFromArguments(found, messageProvider, compilationOptions, skipAnalyzers, out var a, out var g);
            return (a, g, [.. found]);
        });
        diagnostics.AddRange(errors);
    }
}

internal sealed record Seed(string Root, string Shared, string Library, string App)
{
    public static Seed Capture(string dotnet, string targets, string root)
    {
        string framework = $"net{Environment.Version.Major}.0";
        Project("Shared", "", "", "Value.cs");
        Project("Library0", "", "Shared", "C0.cs");
        Project("App", "<OutputType>Exe</OutputType>", "Library0", "Program.cs");
        string capture = Directory.CreateDirectory(Path.Combine(root, "capture")).FullName;
        var start = new ProcessStartInfo(dotnet, ["build", Path.Combine(root, "App", "App.csproj"), "-v:q", "--tl:off", "-nr:false",
            "-p:UseSharedCompilation=false", "-p:ProvideCommandLineArgs=true", $"-p:CustomAfterMicrosoftCommonTargets={targets}",
            $"-p:CaptureRoot={capture}"]) { RedirectStandardOutput = true, WorkingDirectory = root };
        using var process = Process.Start(start)!;
        string output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0)
        {
            throw new InvalidDataException(output);
        }
        return new(root, Read("Shared"), Read("Library0"), Read("App"));

        string Read(string name) => File.ReadAllText(Path.Combine(capture, name + ".rsp"));
        void Project(string name, string properties, string reference, string source)
        {
            string directory = Directory.CreateDirectory(Path.Combine(root, name)).FullName;
            string item = reference == "" ? "" : $"<ProjectReference Include=\"../{reference}/{reference}.csproj\" />";
            File.WriteAllText(Path.Combine(directory, name + ".csproj"), $"""
                <Project Sdk="Microsoft.NET.Sdk"><PropertyGroup>{properties}<TargetFramework>{framework}</TargetFramework></PropertyGroup><ItemGroup>{item}</ItemGroup></Project>
                """);
            File.WriteAllText(Path.Combine(directory, source), name == "App" ? "System.Console.WriteLine();" : "");
        }
    }
}

internal sealed class SourceTree
{
    private readonly string _root;
    private readonly Seed _seed;
    private readonly int _files;
    public Unit[][] Waves { get; }

    public SourceTree(string root, Seed seed, int count, int files)
    {
        _root = root;
        _seed = seed;
        _files = files;
        string api = "public static class Value { public const int K = 10; public static int Read() => 1; }";
        string main = $"System.Console.WriteLine({string.Join("+", Enumerable.Range(0, files).Select(i => $"C{i}.F()"))});";
        if (count < 3)
        {
            var sources = Library(0, 1).Append(("Value.cs", api)).Append(("Program.cs", main));
            Waves = [[Create("App", seed.App, "App", sources, [])]];
            return;
        }

        string[] names = [.. Enumerable.Range(0, count - 2).Select(i => $"Library{i}")];
        Waves =
        [
            [Create("Shared", seed.Shared, "Shared", [("Value.cs", api)], [])],
            [.. names.Select((name, i) => Create(name, seed.Library, "Library0", Library(i, names.Length), ["Shared"]))],
            [Create("App", seed.App, "App", [("Program.cs", main)], [.. names, "Shared"])]
        ];
    }

    private IEnumerable<(string, string)> Library(int index, int stride)
    {
        for (int i = index; i < _files; i += stride)
        {
            yield return ($"C{i}.cs", $"public static class C{i} {{ public static int F() => Value.Read() + Value.K; }}");
        }
    }

    private Unit Create(string name, string template, string from, IEnumerable<(string Name, string Text)> sources, string[] references)
    {
        string directory = Path.Combine(_root, name), original = Path.Combine(_seed.Root, from);
        string obj = Path.Combine("obj", "Debug", $"net{Environment.Version.Major}.0");
        Directory.CreateDirectory(Path.Combine(directory, obj, "ref"));
        List<string> lines = [];
        foreach (string line in template.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (line.StartsWith('/'))
            {
                if (line.StartsWith("/reference:") && line.Contains(_seed.Root))
                {
                    lines.AddRange(references.Select(r => $"/reference:\"{Path.Combine(_root, r, obj, "ref", r + ".dll")}\""));
                    references = [];
                }
                else
                {
                    // The SDK copies refint to ref when it changes; write the final file directly here.
                    lines.Add(line.Replace(from, name).Replace("refint", "ref"));
                }
            }
            else if (line.Contains("obj/"))
            {
                Copy(line);
                lines.Add($"\"{line.Replace(from, name)}\"");
            }
        }
        Copy(Path.Combine(obj, from + ".GeneratedMSBuildEditorConfig.editorconfig"));
        foreach (var (file, text) in sources)
        {
            File.WriteAllText(Path.Combine(directory, file), text);
            lines.Add(file);
        }
        return new(name, directory, ["/noconfig", "/nologo", .. CommandLineParser.SplitCommandLineIntoArguments(string.Join('\n', lines), removeHashComments: false)]);

        void Copy(string relative)
        {
            string text = File.ReadAllText(Path.Combine(original, relative.Trim('"')));
            File.WriteAllText(Path.Combine(directory, relative.Trim('"').Replace(from, name)), text.Replace(original, directory).Replace(from, name));
        }
    }

    public void Clean()
    {
        foreach (var unit in Waves.SelectMany(w => w))
        {
            foreach (string file in Directory.EnumerateFiles(Path.Combine(unit.Directory, "obj"), "*", SearchOption.AllDirectories))
            {
                if (Path.GetExtension(file) is ".dll" or ".pdb")
                {
                    File.Delete(file);
                }
            }
        }
    }

    public Dictionary<string, byte[]> Outputs() => Waves.SelectMany(w => w)
        .SelectMany(u => Directory.EnumerateFiles(Path.Combine(u.Directory, "obj"), "*", SearchOption.AllDirectories))
        .Where(f => Path.GetExtension(f) is ".dll" or ".pdb").ToDictionary(f => f, File.ReadAllBytes);

    public string? Compare(Dictionary<string, byte[]> expected, Dictionary<string, byte[]> actual) =>
        expected.Count != actual.Count ? $"{actual.Count} files instead of {expected.Count}" :
        expected.FirstOrDefault(e => !actual.TryGetValue(e.Key, out var bytes) || !e.Value.AsSpan().SequenceEqual(bytes)).Key;

    public void Verify(string dotnet)
    {
        string run = Directory.CreateDirectory(Path.Combine(_root, "run")).FullName;
        foreach (string file in Outputs().Keys.Where(f => f.EndsWith(".dll") && Path.GetFileName(Path.GetDirectoryName(f)) != "ref"))
        {
            File.Copy(file, Path.Combine(run, Path.GetFileName(file)));
        }
        string config = Path.Combine(run, "App.runtimeconfig.json");
        File.Copy(Directory.EnumerateFiles(Path.Combine(_seed.Root, "App", "bin"), "App.runtimeconfig.json", SearchOption.AllDirectories).Single(), config);
        using var process = Process.Start(new ProcessStartInfo(dotnet, ["exec", Path.Combine(run, "App.dll")]) { RedirectStandardOutput = true })!;
        string answer = process.StandardOutput.ReadToEnd().Trim();
        process.WaitForExit();
        Directory.Delete(run, recursive: true);
        if (answer != (_files * 11).ToString())
        {
            throw new InvalidDataException($"Expected {_files * 11}, got {answer}.");
        }
    }

    public void Delete() => Directory.Delete(_root, recursive: true);
}
