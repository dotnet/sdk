// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using static IncrementalBuild.Deployment;

namespace IncrementalBuild;

internal record BuildResult(string Mode, int ExitCode = 0, int? Compilers = null, int? Copies = null)
{
    public bool Journal { get; init; }
    public bool Hosted { get; init; }
    public string? Target { get; init; }
    public double Milliseconds { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<Phase>? Phases { get; init; }
}

internal sealed class BuildPlan(List<ProjectGraph> graph, DirectoryInfo capture, string? sharedDirectory) : IDisposable
{
    internal static readonly string[] AncestorInputs =
    [
        "global.json", ".editorconfig", ".globalconfig", "NuGet.Config", "NuGet.config", "nuget.config",
        "Directory.Build.props", "Directory.Build.targets", "Directory.Build.rsp", "Directory.Packages.props"
    ];

    private sealed record Action(ProjectGraph Project, string Compiler, string Response,
        string Assembly, string Reference, string PromotedReference, string Target, HashSet<string> Sources)
    {
        public List<string> Destinations { get; } = [];
    }

    private readonly List<Action> _actions = [];
    private Action[][] _levels = [];
    private CompilerPool? _pool;
    private Dictionary<string, byte[]> _snapshot = [];
    private DirectoryJournal? _journal;
    private readonly HashSet<string> _externalInputs = [];

    public bool UsingJournal => _journal != null;
    public bool Hosted { get; private set; }
    public string? Target => _actions[^1].Project.Executable ? _actions[^1].Target : null;

    public static (BuildPlan? Plan, BuildResult Result) Create(string entry, bool journal, bool hosted, bool commonOutput,
        bool parallel, bool packages, PhaseLog? log)
    {
        static (BuildPlan?, BuildResult) Fallback(string entry, bool commonOutput)
        {
            if (commonOutput)
            {
                Console.Error.WriteLine("Unsupported common output graph. Restart without --common-output.");
                return (null, new("unsupported", 1));
            }
            return (null, new("fallback", Run(Environment.CurrentDirectory, "build", entry, "--tl:off", "-v:q")));
        }

        List<ProjectGraph>? graph = ProjectGraph.Read(entry, allowPackages: packages);
        if (graph == null || (commonOutput && (graph.Any(p => !p.PlainSdk) || graph.Select(p => p.Framework).Distinct().Count() != 1)))
        {
            return Fallback(entry, commonOutput);
        }

        var plan = new BuildPlan(graph, Directory.CreateTempSubdirectory("sdk-plan-"),
            commonOutput ? SharedDirectory(entry) : null);
        bool keep = false;
        try
        {
            if (!plan.Scan(out var before, inputsOnly: true))
            {
                return Fallback(entry, commonOutput);
            }

            log?.Mark("discover");
            int code = Run(Environment.CurrentDirectory, ["build", entry, "-t:Rebuild", "--tl:off", "-v:q",
                "-p:ProvideCommandLineArgs=true", $"-p:CaptureRoot={plan.CapturePath}",
                $"-p:CustomAfterMicrosoftCommonTargets={Path.Combine(AppContext.BaseDirectory, "Capture.targets")}",
                .. LayoutOptions(entry, commonOutput)]);
            log?.Mark("sdk-rebuild");
            if (code != 0)
            {
                return (null, new("sdk", code));
            }
            // The SDK can inject the Blazor assets package without a PackageReference.
            if (graph.Any(p => p.HasPackages || !p.PlainSdk) && graph.Any(p => !PackageInputs.CanReplay(p.FileName)))
            {
                Console.Error.WriteLine("Unsupported restored package inputs. Not retaining the plan.");
                return (null, new("sdk"));
            }

            if (journal && OperatingSystem.IsLinux() &&
                System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture is
                    System.Runtime.InteropServices.Architecture.X64 or System.Runtime.InteropServices.Architecture.Arm64)
            {
                plan._journal = new();
            }
            if (!plan.Scan(out plan._snapshot) || !plan.Scan(out var after, inputsOnly: true) ||
                Changes(before, after).Any())
            {
                Console.Error.WriteLine("Inputs changed during planning. Retry the build.");
                return (null, new("invalidated", 1));
            }

            log?.Mark("snapshot");
            if (!plan.LoadActions())
            {
                Console.Error.WriteLine("Unsupported compiler layout. Not retaining the plan.");
                return (null, new("sdk"));
            }

            if (hosted)
            {
                string compiler = plan._actions[0].Compiler;
                plan.Hosted = plan._actions.All(a => a.Compiler == compiler) && CompilerHost.TryLoad(compiler);
                if (!plan.Hosted)
                {
                    Console.Error.WriteLine("Compiler does not match driver SDK. Using the external client.");
                }
            }
            plan.Schedule(parallel && plan.Hosted);
            log?.Mark("load-plan");
            keep = true;
            return (plan, new("planned"));
        }
        finally
        {
            if (!keep)
            {
                plan.Dispose();
            }
        }
    }

    private string CapturePath => capture.FullName;

    private void Schedule(bool parallel)
    {
        if (!parallel)
        {
            _levels = [.. _actions.Select(a => new[] { a })];
            return;
        }

        _pool = new CompilerPool(2);
        // ProjectGraph is dependency-first. Within a level no action reads another's outputs.
        var depths = new Dictionary<string, int>();
        foreach (Action action in _actions)
        {
            depths.Add(action.Project.FileName, action.Project.Dependencies.Count == 0
                ? 0 : 1 + action.Project.Dependencies.Max(p => depths[p]));
        }
        _levels = [.. _actions.GroupBy(a => depths[a.Project.FileName]).OrderBy(g => g.Key).Select(g => g.ToArray())];
    }

    private bool LoadActions()
    {
        foreach (ProjectGraph project in graph)
        {
            string prefix = Path.Combine(CapturePath, project.Name);
            if (!File.Exists(prefix + ".plan") || !File.Exists(prefix + ".rsp"))
            {
                return false;
            }

            string[] fields = File.ReadAllLines(prefix + ".plan");
            if (fields.Length < 7 || fields[0] != project.FileName || !File.Exists(fields[1]) ||
                fields.Skip(2).Take(3).Any(p => !IsOutput(project, p)) ||
                (sharedDirectory == null ? !IsOutput(project, fields[5]) : Path.GetDirectoryName(fields[5]) != sharedDirectory) ||
                fields.Skip(2).Any(path => !_snapshot.ContainsKey(path)) ||
                Path.GetFileName(fields[5]) != project.Name + ".dll" ||
                !File.Exists(Path.ChangeExtension(fields[2], ".pdb")) ||
                !_snapshot.ContainsKey(Path.ChangeExtension(fields[5], ".pdb")))
            {
                return false;
            }

            // MSBuild returns each source as an unquoted item. Response files tokenize
            // whitespace again; leave switches with their own internal quotes intact.
            string[] arguments = File.ReadAllLines(prefix + ".rsp");
            for (int i = 0; i < arguments.Length; i++)
            {
                string argument = arguments[i];
                if (!argument.Contains('"') && argument.Any(char.IsWhiteSpace))
                {
                    arguments[i] = $"\"{argument}\"";
                }
            }
            File.WriteAllLines(prefix + ".rsp", arguments);

            // wwwroot inputs can also affect fingerprinted assets and endpoint manifests.
            string webRoot = Path.Combine(project.DirectoryPath, "wwwroot") + Path.DirectorySeparatorChar;
            var sources = fields.Skip(6).Where(p => !IsOutput(project, p) &&
                !p.StartsWith(webRoot, StringComparison.OrdinalIgnoreCase)).ToHashSet();
            _actions.Add(new(project, fields[1], prefix + ".rsp", fields[2], fields[3], fields[4], fields[5], sources));
        }

        var actions = _actions.ToDictionary(a => a.Project.FileName);
        foreach (Action consumer in _actions)
        {
            if (sharedDirectory != null)
            {
                consumer.Destinations.Add(consumer.Target);
                continue;
            }
            foreach (string producer in consumer.Project.Dependencies.Append(consumer.Project.FileName))
            {
                Action action = actions[producer];
                string destination = Path.Combine(Path.GetDirectoryName(consumer.Target)!, Path.GetFileName(action.Target));
                if (!_snapshot.ContainsKey(destination) || !_snapshot.ContainsKey(Path.ChangeExtension(destination, ".pdb")))
                {
                    return false;
                }
                action.Destinations.Add(destination);
            }
        }
        return true;
    }

    public BuildResult Execute(PhaseLog? log)
    {
        if (!ReadChanges(out var changed))
        {
            return new("plan");
        }

        log?.Mark("detect");
        if (changed.Count == 0)
        {
            return new("noop", 0, 0, 0);
        }
        if (changed.Any(path => !_snapshot.ContainsKey(path) || !_actions.Any(a => a.Sources.Contains(path))))
        {
            return new("plan");
        }

        int compilers = 0;
        int copies = 0;
        var contracts = new HashSet<string>();
        var writes = new HashSet<string>();
        foreach (Action[] level in _levels)
        {
            if (level.Length == 1 && !Affected(level[0]))
            {
                continue;
            }
            Action[] batch = level.Length == 1 ? level : [.. level.Where(Affected)];
            if (batch.Length == 0)
            {
                continue;
            }
            compilers += batch.Length;
            log?.Mark("schedule");
            int code = batch.Length == 1
                ? Compile(batch[0])
                : _pool!.Compile(batch.Select(a => (a.Project.FileName, a.Response)).ToArray()).FirstOrDefault(c => c != 0);
            log?.Mark("compile", batch.Length == 1 ? batch[0].Project.Name : $"batch of {batch.Length}");
            if (code != 0)
            {
                return new("compile", code, compilers, copies);
            }
            foreach (Action action in batch)
            {
                Deploy(action);
            }
        }

        log?.Mark("schedule");
        if (!ReadChanges(out var written) || !written.IsSubsetOf(writes))
        {
            Console.Error.WriteLine("Inputs changed during compilation. Retry the build.");
            return new("invalidated", 1, compilers, copies);
        }
        log?.Mark("validate");
        return new("compile", 0, compilers, copies);

        bool Affected(Action action) =>
            action.Sources.Overlaps(changed) || action.Project.Dependencies.Overlaps(contracts);

        int Compile(Action action) => Hosted
            ? new CompilerHost(action.Project.FileName).Compile(action.Response)
            : Run(action.Project.DirectoryPath, action.Compiler, "/shared", "/nologo", "/noconfig", "@" + action.Response);

        void Deploy(Action action)
        {
            writes.Add(action.Assembly);
            writes.Add(Path.ChangeExtension(action.Assembly, ".pdb"));
            writes.Add(action.Reference);
            if (!File.ReadAllBytes(action.Reference).AsSpan().SequenceEqual(File.ReadAllBytes(action.PromotedReference)))
            {
                Replace(action.Reference, action.PromotedReference);
                writes.Add(action.PromotedReference);
                contracts.Add(action.Project.FileName);
            }

            log?.Mark("contract", action.Project.Name);
            foreach (string destination in action.Destinations)
            {
                Replace(action.Assembly, destination);
                writes.Add(destination);
                string pdb = Path.ChangeExtension(destination, ".pdb");
                Replace(Path.ChangeExtension(action.Assembly, ".pdb"), pdb);
                writes.Add(pdb);
                copies += 2;
            }
            log?.Mark("deploy", action.Project.Name);
        }
    }

    private bool ReadChanges(out HashSet<string> changed)
    {
        changed = [];
        if (_journal == null)
        {
            if (!Scan(out var current))
            {
                return false;
            }
            changed = Changes(_snapshot, current).ToHashSet();
            _snapshot = current;
            return true;
        }

        var paths = new HashSet<string>(_externalInputs);
        if (!_journal.Drain(paths))
        {
            Console.Error.WriteLine("Directory structure or watch continuity changed; discarding plan.");
            return false;
        }
        foreach (string path in paths)
        {
            if (!File.Exists(path))
            {
                if (_snapshot.ContainsKey(path) || Directory.Exists(path))
                {
                    return false;
                }
                continue; // a transient file, e.g. a completed atomic copy
            }
            if (!_snapshot.TryGetValue(path, out var previous) || new FileInfo(path).LinkTarget != null)
            {
                return false;
            }
            byte[] digest = Digest(path);
            if (!digest.AsSpan().SequenceEqual(previous))
            {
                _snapshot[path] = digest;
                changed.Add(path);
            }
        }
        return true;
    }

    private static bool IsOutput(ProjectGraph project, string path) =>
        path.StartsWith(Path.Combine(project.DirectoryPath, "bin") + Path.DirectorySeparatorChar, StringComparison.Ordinal) ||
        path.StartsWith(Path.Combine(project.DirectoryPath, "obj") + Path.DirectorySeparatorChar, StringComparison.Ordinal);

    private bool Scan(out Dictionary<string, byte[]> snapshot, bool inputsOnly = false)
    {
        snapshot = [];
        var ancestors = new HashSet<string>();
        foreach (ProjectGraph project in graph)
        {
            var projectDirectory = new DirectoryInfo(project.DirectoryPath);
            for (var dir = projectDirectory; dir != null && ancestors.Add(dir.FullName); dir = dir.Parent)
            {
                if (dir.LinkTarget != null)
                {
                    return false;
                }
                foreach (string name in AncestorInputs)
                {
                    string path = Path.Combine(dir.FullName, name);
                    if (dir != projectDirectory)
                    {
                        _externalInputs.Add(path);
                    }
                    if (File.Exists(path))
                    {
                        if (new FileInfo(path).LinkTarget != null ||
                            (name.StartsWith("Directory.", StringComparison.Ordinal) && !SharedSettings.IsSupported(path)))
                        {
                            return false;
                        }
                        snapshot[path] = Digest(path);
                    }
                }
            }

            var pending = new Stack<string>();
            pending.Push(project.DirectoryPath);
            while (pending.TryPop(out string? folder))
            {
                if (!inputsOnly && _journal != null && !_journal.Watch(folder))
                {
                    Console.Error.WriteLine("Could not watch all project directories. Using full scans.");
                    _journal.Dispose();
                    _journal = null;
                }
                foreach (string path in Directory.EnumerateFileSystemEntries(folder))
                {
                    FileAttributes attributes = File.GetAttributes(path);
                    if ((attributes & FileAttributes.ReparsePoint) != 0)
                    {
                        return false;
                    }
                    if (inputsOnly && IsOutput(project, path))
                    {
                        continue;
                    }
                    if ((attributes & FileAttributes.Directory) != 0)
                    {
                        if (Path.GetFileName(path) != ".git")
                        {
                            pending.Push(path);
                        }
                    }
                    else
                    {
                        if (!ProjectGraph.IsSupportedInput(path))
                        {
                            return false;
                        }
                        snapshot[path] = Digest(path);
                    }
                }
            }
        }
        return true;
    }

    private static IEnumerable<string> Changes(Dictionary<string, byte[]> old, Dictionary<string, byte[]> next) =>
        old.Keys.Union(next.Keys).Where(p => !old.TryGetValue(p, out var a) ||
            !next.TryGetValue(p, out var b) || !a.AsSpan().SequenceEqual(b));

    private static int Run(string directory, params string[] args)
    {
        var start = new ProcessStartInfo("dotnet") { WorkingDirectory = directory, RedirectStandardOutput = true };
        foreach (string arg in args)
        {
            start.ArgumentList.Add(arg);
        }
        using var process = Process.Start(start)!;
        process.StandardOutput.BaseStream.CopyTo(Console.OpenStandardError());
        process.WaitForExit();
        return process.ExitCode;
    }

    public void Dispose()
    {
        _journal?.Dispose();
        capture.Delete(recursive: true);
    }
}
