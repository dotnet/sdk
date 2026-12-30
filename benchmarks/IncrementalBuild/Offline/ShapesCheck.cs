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
    private readonly string _scratch, _dotnet, _server;
    private string _root;
    private readonly Dictionary<string, string> _extra = [];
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
                return check.Parity(graph, int.Parse(projects), "shapes");
            case ["parity", var graph, var projects, "saved"]:
                return check.Parity(graph, int.Parse(projects), "shapes-saved");
            case ["saved"]:
                return check.Saved();
            case ["fallback"]:
                return check.Fallbacks();
            case ["time", var graph, var projects, var rounds, var variants]:
                check.Time(graph, int.Parse(projects), int.Parse(rounds), variants.Split(','));
                return 0;
            default:
                throw new ArgumentException("Expected parity <graph> <projects> [saved], saved, fallback, or time <graph> <projects> <rounds> <variants>.");
        }
    }

    private int Parity(string graph, int projects, string variant)
    {
        var (entry, answer) = Create(graph, projects);
        if (variant == "shapes-saved")
        {
            Build(variant, entry);
            Clean();
            if (graph.EndsWith("-git"))
            {
                Commit();
            }
            entry = Move("another/much-longer/folder", entry);
        }
        Build("stock", entry);
        Answer(entry, answer);
        var expected = Snapshot();
        Clean();
        string output = Build(variant, entry);
        Console.Write(output);
        if (output.Contains("using dotnet build") || variant == "shapes-saved" && !output.Contains("reuse "))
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
            ("package with build logic", false, _ => Edit("Library1", "<ItemGroup>", "<ItemGroup><PackageReference Include=\"Microsoft.CodeAnalysis.Analyzers\" Version=\"3.11.0\" />")),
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

    private string Move(string folder, string entry)
    {
        string from = _root, to = Path.Combine(_scratch, folder);
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        Directory.Move(from, to);
        _root = to;
        return Path.Combine(to, Path.GetRelativePath(from, entry));
    }

    // Saved results must be reused after changes that don't affect them, and never after ones that do.
    private int Saved()
    {
        _extra["GITHUB_RUN_ID"] = "1";
        var (entry, answer) = Create("flat-git", 5);
        string props = "", library = "";
        Locate();
        (string Name, bool Reused, Action Change)[] cases =
        [
            ("first build", false, () => { }),
            ("nothing changed", true, () => { }),
            ("new commit", true, Commit),
            ("new CI run", true, () => _extra["GITHUB_RUN_ID"] = "2"),
            ("new CI credential", true, () => Credential("one")),
            ("changed CI credential", true, () => Credential("two")),
            ("another folder", true, () => { entry = Move("clone/src", entry); Locate(); }),
            ("lost timestamps", true, () =>
            {
                foreach (string file in Directory.EnumerateFiles(Path.Combine(_scratch, "cache"), "*", SearchOption.AllDirectories))
                {
                    File.SetLastWriteTimeUtc(file, DateTime.UnixEpoch.AddYears(40));
                }
            }),
            ("source edit", true, () => File.AppendAllText(Path.Combine(_root, "Library1", "C1.cs"), "public class Added { }")),
            ("new source file", true, () => File.WriteAllText(Path.Combine(_root, "Library1", "New.cs"), "public class New { }")),
            ("new project of a known shape", true, () => AddProject()),
            ("new shared properties", false, () => File.WriteAllText(props, "<Project><PropertyGroup><Nullable>enable</Nullable></PropertyGroup></Project>")),
            ("changed shared properties", false, () => File.WriteAllText(props, "<Project><PropertyGroup><Nullable>disable</Nullable></PropertyGroup></Project>")),
            ("shared property that reads a file", false, () => File.WriteAllText(props, "<Project><PropertyGroup><X>$([System.IO.File]::Exists('x'))</X></PropertyGroup></Project>")),
            ("shared property removed again", false, () => File.WriteAllText(props, "<Project><PropertyGroup><Version>2.0.0</Version></PropertyGroup></Project>")),
            ("version from the CI run", false, () => File.WriteAllText(props, "<Project><PropertyGroup><Version>1.0.$(GITHUB_RUN_ID)</Version></PropertyGroup></Project>")),
            ("same CI run", true, () => { }),
            ("new CI run that changes the version", false, () => _extra["GITHUB_RUN_ID"] = "3"),
            ("CI variable that appears", false, () => _extra["GITHUB_NEW"] = "1"),
            ("back to a fixed version", false, () => File.WriteAllText(props, "<Project><PropertyGroup><Version>2.0.0</Version></PropertyGroup></Project>")),
            ("changed project", false, () => File.WriteAllText(library, File.ReadAllText(library).Replace("</PropertyGroup>", "<DefineConstants>ONE</DefineConstants></PropertyGroup>"))),
            ("package added", false, () => File.WriteAllText(library, File.ReadAllText(library).Replace("<ItemGroup>", "<ItemGroup><PackageReference Include=\"Newtonsoft.Json\" Version=\"13.0.3\" />"))),
            ("package unchanged", true, () => { }),
            ("package in another folder without timestamps", true, () =>
            {
                entry = Move("third", entry);
                Locate();
                foreach (string file in Directory.EnumerateFiles(Path.Combine(_scratch, "cache"), "*", SearchOption.AllDirectories))
                {
                    File.SetLastWriteTimeUtc(file, DateTime.UnixEpoch.AddYears(40));
                }
            }),
            ("floating version", false, () => File.WriteAllText(library, File.ReadAllText(library).Replace("13.0.3", "13.0.*"))),
            ("back to the fixed version", true, () => File.WriteAllText(library, File.ReadAllText(library).Replace("13.0.*", "13.0.3"))),
            ("property that names a file", false, () => File.WriteAllText(props, "<Project><PropertyGroup><Rules>$(MSBuildThisFileDirectory)my.ruleset</Rules></PropertyGroup></Project>")),
            ("property removed", true, () => File.WriteAllText(props, "<Project><PropertyGroup><Version>2.0.0</Version></PropertyGroup></Project>")),
            ("Git URL rewrite", false, () => Git("config", "url.https://github.com/other/.insteadOf", "https://github.com/example/")),
            ("user Git configuration", false, () =>
            {
                string settings = Directory.CreateDirectory(Path.Combine(_scratch, "xdg", "git")).Parent!.FullName;
                File.WriteAllText(Path.Combine(settings, "git", "config"), "[core]\n");
                _extra["XDG_CONFIG_HOME"] = settings;
            }),
            ("changed user Git configuration", false, () => File.WriteAllText(Path.Combine(_scratch, "xdg", "git", "config"), "[url \"https://github.com/third/\"]\n\tinsteadOf = https://github.com/other/\n")),
            ("environment variable", false, () => _extra["SomeProperty"] = "1"),
            ("damaged results", false, Damage),
            ("repaired results", true, () => { }),
        ];
        int failed = 0;
        foreach (var (name, reused, change) in cases)
        {
            Clean();
            change();
            string output = Build("shapes-saved", entry);
            Answer(entry, answer);
            var actual = Snapshot();
            Clean();
            Build("stock", entry);
            var expected = Snapshot();
            int different = expected.Count(f => actual.TryGetValue(f.Key, out var bytes) ? !bytes.AsSpan().SequenceEqual(f.Value) : !(f.Key.EndsWith(".assets.cache") || f.Key.EndsWith(".AssemblyReference.cache")))
                + actual.Keys.Except(expected.Keys).Count();
            bool ok = output.Contains("reuse ") == reused && !output.Contains("using dotnet build") && different == 0;
            failed += ok ? 0 : 1;
            Console.WriteLine($"{(ok ? "ok" : "FAILED")}: {name}: {(reused ? "reused" : "rebuilt")} expected, {different} different: {output.Trim()}");
        }
        return failed;

        void Locate()
        {
            props = Path.Combine(_root, "Directory.Build.props");
            library = Path.Combine(_root, "Library1", "Library1.csproj");
        }

        // What actions/checkout does: older versions write the setting, newer ones include a file.
        void Credential(string value)
        {
            string file = Path.Combine(_scratch, $"credentials-{value}.config");
            File.WriteAllText(file, $"[http \"https://github.com/\"]\n\textraheader = {value}\n");
            Git("config", "http.https://github.com/.extraheader", value);
            Git("config", $"includeIf.gitdir:{_root}/.git.path", file);
        }

        void AddProject()
        {
            string added = Directory.CreateDirectory(Path.Combine(_root, "Library9")).FullName;
            File.Copy(library, Path.Combine(added, "Library9.csproj"));
            File.WriteAllText(Path.Combine(added, "C9.cs"), "public static class C9 { public static int F() => Value.Read(); }");
            File.WriteAllText(entry, File.ReadAllText(entry).Replace("<ItemGroup>", "<ItemGroup><ProjectReference Include=\"../Library9/Library9.csproj\" />"));
        }

        void Damage()
        {
            foreach (string file in Directory.EnumerateFiles(Path.Combine(_scratch, "cache"), "*.rsp", SearchOption.AllDirectories))
            {
                File.AppendAllText(file, "/define:DAMAGED\n");
            }
        }
    }

    private void Time(string graph, int projects, int rounds, string[] variants)
    {
        var (entry, answer) = Create(graph, projects);
        if (variants.Contains("shapes-ci"))
        {
            _extra["GITHUB_RUN_ID"] = "0";
        }
        if (variants.Any(IsSaved))
        {
            Build("shapes-saved", entry);
        }
        Console.WriteLine("graph,projects,round,position,variant,ms,detail");
        for (int round = 1; round <= rounds; round++)
        {
            for (int position = 0; position < variants.Length; position++)
            {
                string variant = variants[(position + round - 1) % variants.Length];
                Clean();
                if (variant == "shapes-ci")
                {
                    // What differs between CI runs that share saved results. Needs a -git graph.
                    entry = Move($"run{round}/src", entry);
                    Commit();
                    _extra["GITHUB_RUN_ID"] = $"{round}";
                }
                long start = Stopwatch.GetTimestamp();
                string output = Build(variant, entry, out long end);
                Answer(entry, answer);
                string detail = output.Split('\n').FirstOrDefault(l => l.StartsWith("shapes:"))?.Replace(",", ";") ?? "";
                Console.WriteLine($"{graph},{projects},{round},{position},{variant},{Stopwatch.GetElapsedTime(start, end).TotalMilliseconds:F0},{detail}");
            }
        }
    }

    private static bool IsSaved(string variant) => variant is "shapes-saved" or "shapes-ci";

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
        string[] arguments = variant.StartsWith("shapes") ? [.. Self(), "build", entry] : ["build", entry, "--tl:off", "-v:q", "-nr:false"];
        // An environment variable is also a property, so every build gets its own new compiler server.
        Dictionary<string, string> settings = new(_extra) { ["SharedCompilationId"] = id };
        if (IsSaved(variant))
        {
            settings["SHAPES_CACHE"] = Path.Combine(_scratch, "cache");
        }
        if (variant != "stock")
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

    // A "-git" suffix commits the tree, because the SDK then records the commit in every assembly.
    private (string Entry, int Answer) Create(string graph, int count)
    {
        var created = CreateTree(graph.Replace("-git", ""), count);
        if (graph.EndsWith("-git"))
        {
            File.WriteAllText(Path.Combine(_root, ".gitignore"), "bin/\nobj/\n");
            Git("init", "-q", "-b", "main");
            Git("remote", "add", "origin", "https://github.com/example/shapes.git");
            Commit();
        }
        return created;
    }

    private void Commit()
    {
        Git("add", "-A");
        Git("-c", "user.name=check", "-c", "user.email=check@example.com", "-c", "commit.gpgsign=false", "commit", "-q", "--allow-empty", "-m", $"{_runs}");
    }

    private void Git(params string[] arguments)
    {
        using var process = Process.Start(new ProcessStartInfo("git", arguments) { WorkingDirectory = _root })!;
        process.WaitForExit();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"git {string.Join(' ', arguments)} exited {process.ExitCode}.");
        }
    }

    private (string Entry, int Answer) CreateTree(string graph, int count)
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
