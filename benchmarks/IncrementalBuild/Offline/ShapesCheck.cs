// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;

// Compares a shapes build with an ordinary build of the same tree at the same path.
internal sealed class ShapeCheck
{
    private readonly string[] _tool;
    private readonly string _scratch, _root, _dotnet, _server;
    private int _runs;

    private ShapeCheck(string[] tool)
    {
        _tool = tool;
        _scratch = Directory.CreateDirectory(tool[2]).FullName;
        _root = Path.Combine(_scratch, "work");
        _dotnet = Path.GetFullPath(Path.Combine(tool[0], "..", "..", "dotnet"));
        _server = Path.Combine(tool[0], "Roslyn", "bincore", "VBCSCompiler.dll");
    }

    public static int Run(string[] tool, string[] args)
    {
        var check = new ShapeCheck(tool);
        switch (args)
        {
            case ["parity", var graph, var projects]:
                return check.Parity(graph, int.Parse(projects));
            case ["fallback"]:
                return check.Fallbacks();
            case ["time", var graph, var projects, var rounds, var variants]:
                check.Time(graph, int.Parse(projects), int.Parse(rounds), variants.Split(','));
                return 0;
            default:
                throw new ArgumentException("Expected parity <graph> <projects>, fallback, or time <graph> <projects> <rounds> <variants>.");
        }
    }

    private int Parity(string graph, int projects)
    {
        var (entry, answer) = Create(graph, projects);
        Build("stock", entry);
        Answer(entry, answer);
        var expected = Snapshot();
        Clean();
        string output = Build("shapes", entry);
        Console.Write(output);
        if (output.Contains("using dotnet build"))
        {
            return 1;
        }
        Answer(entry, answer);
        var actual = Snapshot();
        int different = 0, missing = 0;
        foreach (string file in expected.Keys.Union(actual.Keys).Order(StringComparer.Ordinal))
        {
            if (!actual.TryGetValue(file, out var bytes))
            {
                if (file.EndsWith(".assets.cache") || file.EndsWith(".AssemblyReference.cache"))
                {
                    missing++;
                    continue;
                }
                Report("missing", "");
            }
            else if (!expected.TryGetValue(file, out var original))
            {
                Report("extra", "");
            }
            else if (!original.AsSpan().SequenceEqual(bytes))
            {
                int at = original.AsSpan().CommonPrefixLength(bytes);
                Report("different", $"at {at}: {Around(bytes)} instead of {Around(original)}");

                string Around(byte[] all) => Encoding.UTF8.GetString(all, Math.Max(0, at - 60), Math.Min(all.Length, at + 60) - Math.Max(0, at - 60)).Replace("\n", "\\n");
            }

            void Report(string kind, string detail)
            {
                if (different++ < 12)
                {
                    Console.WriteLine($"{kind}: {file} {detail}");
                }
            }
        }
        Console.WriteLine($"files {expected.Count}, different {different}, caches left out {missing}, bytes {expected.Values.Sum(b => (long)b.Length)}");

        // The next ordinary build must trust the derived outputs, then notice a real change.
        var before = Assemblies();
        Build("stock", entry);
        int rebuilt = Assemblies().Count(a => before[a.Key] != a.Value);
        Console.WriteLine($"assemblies rewritten by the next dotnet build: {rebuilt}");
        string shared = Directory.EnumerateFiles(_root, "Value.cs", SearchOption.AllDirectories).Single();
        File.WriteAllText(shared, File.ReadAllText(shared).Replace("=> 1;", "=> 2;"));
        Build("stock", entry);
        Answer(entry, answer / 11 * 12);
        Console.WriteLine("edit after shapes: correct");
        return different + rebuilt == 0 ? 0 : 1;
    }

    // Each change makes projects irregular in a way the SDK handles and templates can't.
    private int Fallbacks()
    {
        (string Name, bool Regular, Action<string> Change)[] cases =
        [
            ("plain", true, _ => { }),
            ("shared properties", true, _ => Write("Directory.Build.props", "<Project><PropertyGroup><LangVersion>preview</LangVersion><Nullable>enable</Nullable></PropertyGroup></Project>")),
            ("shared editorconfig", true, _ => Write(".editorconfig", "root = true\n[*.cs]\ndotnet_diagnostic.CS0168.severity = none\n")),
            ("condition on a project name", false, _ => Write("Directory.Build.props", "<Project><PropertyGroup Condition=\"'$(MSBuildProjectName)' == 'Library1'\"><LangVersion>preview</LangVersion></PropertyGroup></Project>")),
            ("shared target", false, _ => Write("Directory.Build.targets", "<Project><Target Name=\"X\" AfterTargets=\"Build\" /></Project>")),
            ("nested shared properties", false, _ => Write("Library1/Directory.Build.props", "<Project />")),
            ("target in a project", false, _ => Edit("Library1", "</Project>", "<Target Name=\"X\" AfterTargets=\"Build\" /></Project>")),
            ("embedded resource", false, _ => Write("Library1/Text.resx", "<root />")),
            ("renamed assembly", false, _ => Edit("Library1", "</PropertyGroup>", "<AssemblyName>Other</AssemblyName></PropertyGroup>")),
            ("one project differs", true, _ => Edit("Library1", "</PropertyGroup>", "<DefineConstants>ONE</DefineConstants></PropertyGroup>")),
            ("package", true, _ => Edit("Library1", "<ItemGroup>", "<ItemGroup><PackageReference Include=\"Newtonsoft.Json\" Version=\"13.0.3\" />")),
            ("package with build logic", false, _ => Edit("Library1", "<ItemGroup>", "<ItemGroup><PackageReference Include=\"System.Text.Json\" Version=\"9.0.0\" /><PackageReference Include=\"Microsoft.CodeAnalysis.Analyzers\" Version=\"3.11.0\" />")),
            ("built before", false, entry => Build("stock", entry)),
        ];
        int failed = 0;
        foreach (var (name, regular, change) in cases)
        {
            var (entry, answer) = Create("flat", 5);
            change(entry);
            string output = Build("shapes", entry);
            Answer(entry, answer);
            bool ok = regular != output.Contains("using dotnet build");
            failed += ok ? 0 : 1;
            Console.WriteLine($"{(ok ? "ok" : "FAILED")}: {name}: {output.Trim()}");
        }

        var (broken, _) = Create("flat", 5);
        Write("Library1/Broken.cs", "class Broken { int F() => missing; }");
        var (exit, errors) = Execute("shapes", broken);
        bool reported = exit != 0 && errors.Contains("CS0103") && !Directory.EnumerateFiles(_root, "App.dll", SearchOption.AllDirectories).Any();
        Console.WriteLine($"{(reported ? "ok" : "FAILED")}: compile error: {errors.Trim()}");
        Write("Library1/Broken.cs", "");
        Build("stock", broken);
        Console.WriteLine("ok: dotnet build recovers after the error is fixed");
        return failed + (reported ? 0 : 1);

        void Write(string file, string text) => File.WriteAllText(Path.Combine(_root, file), text);
        void Edit(string project, string from, string to)
        {
            string file = Path.Combine(project, project + ".csproj");
            Write(file, File.ReadAllText(Path.Combine(_root, file)).Replace(from, to));
        }
    }

    private void Time(string graph, int projects, int rounds, string[] variants)
    {
        var (entry, answer) = Create(graph, projects);
        Console.WriteLine("graph,projects,round,position,variant,ms,detail");
        for (int round = 1; round <= rounds; round++)
        {
            for (int position = 0; position < variants.Length; position++)
            {
                string variant = variants[(position + round - 1) % variants.Length];
                Clean();
                long start = Stopwatch.GetTimestamp();
                string output = Build(variant, entry, out long end);
                Answer(entry, answer);
                string detail = output.Split('\n').FirstOrDefault(l => l.StartsWith("shapes:"))?.Replace(",", ";") ?? "";
                Console.WriteLine($"{graph},{projects},{round},{position},{variant},{Stopwatch.GetElapsedTime(start, end).TotalMilliseconds:F0},{detail}");
            }
        }
    }

    private string Build(string variant, string entry) => Build(variant, entry, out _);

    private string Build(string variant, string entry, out long end)
    {
        var (exit, output) = Execute(variant, entry, out end);
        return exit == 0 ? output : throw new InvalidDataException($"{variant} exited {exit}: {output}");
    }

    private (int Exit, string Output) Execute(string variant, string entry) => Execute(variant, entry, out _);

    private (int Exit, string Output) Execute(string variant, string entry, out long end)
    {
        string id = $"shapes-{Environment.ProcessId}-{_runs++}";
        string[] arguments = variant == "shapes" ? [.. Self(), "build", entry] : ["build", entry, "--tl:off", "-v:q", "-nr:false"];
        // An environment variable is also a property, so every build gets its own new compiler server.
        Dictionary<string, string> settings = new() { ["SharedCompilationId"] = id };
        if (variant is "shapes" or "pgo-off")
        {
            settings["DOTNET_TieredPGO"] = "0";
        }
        var result = Start(arguments, settings);
        end = Stopwatch.GetTimestamp();
        Start([_server, "-shutdown", $"-pipename:{id}"], []);
        return result;

        string[] Self()
        {
            string host = Path.Combine(_tool[0], "Roslyn", "bincore", "VBCSCompiler");
            return ["exec", "--runtimeconfig", host + ".runtimeconfig.json", "--depsfile", host + ".deps.json",
                Environment.GetCommandLineArgs()[0], _tool[0], _tool[1], Path.Combine(_scratch, "tool")];
        }
    }

    private (int Exit, string Output) Start(string[] arguments, Dictionary<string, string> settings)
    {
        var start = new ProcessStartInfo(_dotnet, arguments) { WorkingDirectory = _scratch, RedirectStandardOutput = true };
        ShapeBuild.Environment(start);
        start.Environment["DOTNET_CLI_HOME"] = Path.Combine(_scratch, "home");
        foreach (var (name, value) in settings)
        {
            start.Environment[name] = value;
        }
        using var process = Process.Start(start)!;
        // Compiler servers inherit this pipe, so don't wait for it to close.
        var output = new StringBuilder();
        process.OutputDataReceived += (_, e) => { lock (output) { output.AppendLine(e.Data); } };
        process.BeginOutputReadLine();
        process.WaitForExit(System.Threading.Timeout.InfiniteTimeSpan);
        lock (output)
        {
            return (process.ExitCode, output.ToString());
        }
    }

    private void Answer(string entry, int expected)
    {
        string name = Path.GetFileNameWithoutExtension(entry);
        string output = Directory.EnumerateFiles(Path.Combine(Path.GetDirectoryName(entry)!, "bin"), name, SearchOption.AllDirectories).Single();
        // The launcher only finds an installed runtime.
        using var process = Process.Start(new ProcessStartInfo(output) { RedirectStandardOutput = true, Environment = { ["DOTNET_ROOT"] = Path.GetDirectoryName(_dotnet) } })!;
        string actual = process.StandardOutput.ReadToEnd().Trim();
        process.WaitForExit();
        if (actual != expected.ToString())
        {
            throw new InvalidDataException($"Expected {expected}, got {actual}.");
        }
    }

    private IEnumerable<string> OutputFiles() => Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories).Where(f => f.Contains("/obj/") || f.Contains("/bin/"));

    private Dictionary<string, byte[]> Snapshot() => OutputFiles().ToDictionary(f => Path.GetRelativePath(_root, f), f =>
        f.EndsWith(".FileListAbsolute.txt") ? Encoding.UTF8.GetBytes(string.Join('\n', File.ReadAllLines(f).Order(StringComparer.Ordinal))) : File.ReadAllBytes(f));

    private Dictionary<string, DateTime> Assemblies() => OutputFiles().Where(f => f.EndsWith(".dll")).ToDictionary(f => f, File.GetLastWriteTimeUtc);

    private void Clean()
    {
        foreach (string directory in Directory.EnumerateFiles(_root, "*.csproj", SearchOption.AllDirectories).Select(f => Path.GetDirectoryName(f)!).ToArray())
        {
            foreach (string output in new[] { "bin", "obj" }.Select(o => Path.Combine(directory, o)).Where(Directory.Exists))
            {
                Directory.Delete(output, recursive: true);
            }
        }
    }

    private (string Entry, int Answer) Create(string graph, int count)
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
        string framework = $"net{Environment.Version.Major}.0";
        int libraries = count - 2;
        string api = "public static class Value { public const int K = 10; public static int Read() => 1; }";
        string body = "=> Value.Read() + Value.K; }";
        if (graph == "flat")
        {
            Project("Shared", "Shared", "", [], "", ("Value.cs", api));
            for (int i = 0; i < libraries; i++)
            {
                Project($"Library{i}", $"Library{i}", "", ["Shared"], "", ($"C{i}.cs", $"public static class C{i} {{ public static int F() {body}"));
            }
            return (Project("App", "App", "<OutputType>Exe</OutputType>", Enumerable.Range(0, libraries).Select(i => $"Library{i}"), "", Main()), libraries * 11);
        }
        if (graph is not ("layered" or "packages"))
        {
            throw new ArgumentException($"Unknown graph {graph}.");
        }

        // Names that are prefixes of each other, mixed case, nested folders, several
        // source files, different settings, and an entry point that sorts last.
        string[] styles = ["Core{0}", "Core{0}.Data", "Core{0}-Extra", "core{0}_lower", "Zeta.{0}"];
        const int width = 5;
        Project("Core", "src/Core", "<Nullable>enable</Nullable>", [], "", ("Value.cs", api));
        List<string> names = [];
        for (int i = 0; i < libraries; i++)
        {
            string name = string.Format(styles[i % styles.Length], i / styles.Length);
            int layer = i / width;
            string[] references = layer == 0 ? ["Core"] : [names[(layer - 1) * width + (i + 1) % width], names[(layer - 1) * width + i % width]];
            string settings = i % 3 == 1 ? "<AllowUnsafeBlocks>true</AllowUnsafeBlocks>" : "";
            // Two versions of one package, so NuGet has to choose by distance.
            string packages = graph == "packages" && i % 7 == 1 ? $"<PackageReference Include=\"Newtonsoft.Json\" Version=\"13.0.{(layer == 0 ? 3 : 4)}\" />" : "";
            Project(name, $"src/layer{layer}/{name}", settings, references, packages,
                ($"C{i}.cs", $"public static class C{i} {{ public static int F() {body}"),
                ("Deep/B.cs", $"namespace N{i}; internal class B {{ }}"), ("a.cs", $"namespace N{i}; internal class A {{ }}"), ("Z.cs", $"namespace N{i}; internal class Z {{ }}"));
            names.Add(name);
        }
        return (Project("ZzApp", "app/ZzApp", "<OutputType>Exe</OutputType>", names.Skip((libraries - 1) / width * width).Reverse().Append(names[0]).Distinct(), "",
            ("Program.cs", $"System.Console.WriteLine({string.Join('+', Reachable().Select(i => $"C{i}.F()"))});")), Reachable().Count() * 11);

        // The last layer may be narrower than the others and leave some projects unreferenced.
        IEnumerable<int> Reachable()
        {
            HashSet<int> found = [0];
            Queue<int> next = new(Enumerable.Range((libraries - 1) / width * width, libraries - (libraries - 1) / width * width));
            while (next.TryDequeue(out int i))
            {
                if (found.Add(i) && i >= width || i == 0)
                {
                    if (i >= width)
                    {
                        next.Enqueue((i / width - 1) * width + (i + 1) % width);
                        next.Enqueue((i / width - 1) * width + i % width);
                    }
                }
            }
            return found.Order();
        }

        (string, string) Main() => ("Program.cs", $"System.Console.WriteLine({string.Join('+', Enumerable.Range(0, libraries).Select(i => $"C{i}.F()"))});");

        string Project(string name, string path, string properties, IEnumerable<string> references, string packages, params (string File, string Text)[] sources)
        {
            string directory = Directory.CreateDirectory(Path.Combine(_root, path)).FullName;
            string items = string.Concat(references.Select(r => $"<ProjectReference Include=\"{Path.GetRelativePath(directory, Directory.EnumerateFiles(_root, r + ".csproj", SearchOption.AllDirectories).Single())}\" />"));
            string file = Path.Combine(directory, name + ".csproj");
            File.WriteAllText(file, $"""
                <Project Sdk="Microsoft.NET.Sdk"><PropertyGroup>{properties}<TargetFramework>{framework}</TargetFramework></PropertyGroup><ItemGroup>{packages}{items}</ItemGroup></Project>
                """);
            foreach (var (source, text) in sources)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(directory, source))!);
                File.WriteAllText(Path.Combine(directory, source), text);
            }
            return file;
        }
    }
}
