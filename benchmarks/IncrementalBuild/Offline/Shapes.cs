// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CommandLine;
using Microsoft.CodeAnalysis.CompilerServer;

// Builds a fresh tree by running the real SDK once per kind of project. Every
// other project's files are derived from its kind, then all sources compile in
// one process. Anything it can't prove regular goes to an ordinary build.
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
if (args.Length < 4)
{
    throw new ArgumentException("Expected SDK, capture targets, scratch directory and build or check.");
}

return args[3] switch
{
    "build" => ShapeBuild.Run(args[0], args[1], args[2], Path.GetFullPath(args[4])),
    "check" => ShapeCheck.Run(args[..3], args[4..]),
    "survey" => Survey.Run(args[4..]),
    "replay" => Replay.Run(args[0], args[1], args[2], Path.GetFullPath(args[4])),
    "replay-check" => ReplayCheck.Run(args[..3], Path.GetFullPath(args[4]), args[5]),
    _ => throw new ArgumentException($"Unknown command {args[3]}.")
};

internal sealed class NotRegularException(string reason) : Exception(reason)
{
    // Projects are checked in parallel, so several can fail at once.
    public static NotRegularException? From(Exception exception) => exception switch
    {
        NotRegularException reason => reason,
        AggregateException all when all.Flatten().InnerExceptions is var inner && inner.All(e => e is NotRegularException) => (NotRegularException)inner[0],
        _ => null
    };
}

internal sealed class Project(string name, string directory)
{
    public string Name { get; } = name;
    public string Directory { get; } = directory;
    public string File => Path.Combine(Directory, Name + ".csproj");
    public List<Project> References { get; } = [];
    public Project[] Closure { get; private set; } = [];
    public int Depth { get; private set; }
    // The project's own settings, ignoring its references.
    public int Kind { get; init; }
    // Its kind and the kinds it references directly. Decides how other projects' files describe it.
    public string Profile { get; private set; } = "";
    // Everything that decides its own files. Projects with the same shape share a stand-in.
    public int Shape { get; set; }

    // Requires references to be resolved first.
    public void Resolve()
    {
        HashSet<Project> all = [.. References];
        foreach (var reference in References)
        {
            all.UnionWith(reference.Closure);
            Depth = Math.Max(Depth, reference.Depth + 1);
        }
        Closure = [.. all];
        Profile = $"{Kind}:{string.Join(',', References.Select(r => r.Kind).Distinct().Order())}";
    }
}

internal static class ShapeBuild
{
    public static int Run(string sdk, string targets, string scratch, string entry)
    {
        string dotnet = Path.GetFullPath(Path.Combine(sdk, "..", "..", "dotnet"));
        var clock = Stopwatch.StartNew();
        List<string> phases = [];
        Project[] written = [];
        BuildLock? held = null;
        try
        {
            BuildLock.Recover(entry);
            // Building the stand-ins sets this property, so a value from outside would be lost.
            if (System.Environment.GetEnvironmentVariables().Keys.Cast<string>().Contains("CustomAfterMicrosoftCommonTargets", StringComparer.OrdinalIgnoreCase))
            {
                throw new NotRegularException("the environment sets CustomAfterMicrosoftCommonTargets");
            }
            var graph = ShapeGraph.Read(entry);
            Mark("graph");
            string roslyn = Path.Combine(sdk, "Roslyn", "bincore");
            var host = new CompilerServerHost(roslyn, null, EmptyCompilerServerLogger.Instance);
            var state = new WorkspaceState(roslyn, host.AnalyzerAssemblyLoader);
            string skeleton = Path.Combine(graph.Root, ".shapes");
            if (Directory.Exists(skeleton))
            {
                throw new NotRegularException($"{skeleton} already exists");
            }
            held = new BuildLock(graph);
            string capture = Path.Combine(scratch, "capture");
            var cache = ShapeCache.Open(System.Environment.GetEnvironmentVariable("SHAPES_CACHE"), graph, sdk, targets);
            try
            {
                ShapeTemplates templates;
                if (cache?.Find() is { } update)
                {
                    // These were verified before they were saved.
                    templates = ShapeTemplates.Load(graph, skeleton, cache.Files, cache.Capture, update);
                    Mark("reuse");
                }
                else
                {
                    ShapeTemplates.RunSdk(graph, dotnet, targets, skeleton, capture);
                    templates = ShapeTemplates.Load(graph, skeleton, skeleton, capture, text => text);
                    Mark("sdk");
                    templates.Verify();
                    cache?.Save(skeleton, capture);
                    Mark("verify");
                }
                written = graph.Projects;
                Parallel.ForEach(graph.Projects, templates.WriteInputs);
                Mark("derive");
                var compiled = CompiledCache.Open(System.Environment.GetEnvironmentVariable("SHAPES_CACHE"), sdk, cache?.Commit ?? "");
                int exit = Compile(graph, templates, state, compiled);
                Mark($"{(compiled == null ? "" : $"{compiled.Reused} projects reused, ")}compile");
                if (exit != 0)
                {
                    return exit;
                }
            }
            finally
            {
                foreach (string directory in new[] { skeleton, capture }.Where(Directory.Exists))
                {
                    Directory.Delete(directory, recursive: true);
                }
            }
            Mark("clean");
            Console.WriteLine($"shapes: {graph.Projects.Length} projects, {graph.Shapes.Length} shapes, {string.Join(", ", phases)}");
            return 0;
        }
        catch (Exception e)
        {
            string reason = NotRegularException.From(e)?.Message ?? $"of an internal error: {e}";
            // These directories didn't exist before this build.
            foreach (string directory in written.SelectMany(p => new[] { "bin", "obj" }.Select(d => Path.Combine(p.Directory, d))).Where(Directory.Exists))
            {
                Directory.Delete(directory, recursive: true);
            }
            held?.Dispose();
            Console.WriteLine($"shapes: using dotnet build because {reason}");
            var start = new ProcessStartInfo(dotnet, ["build", entry, "--tl:off", "-v:q", "-nr:false"]);
            start.WorkingDirectory = Path.GetDirectoryName(entry);
            Environment(start);
            using var process = Process.Start(start)!;
            process.WaitForExit();
            return process.ExitCode;
        }
        finally
        {
            held?.Dispose();
        }

        void Mark(string phase)
        {
            phases.Add($"{phase} {clock.ElapsedMilliseconds}");
            clock.Restart();
        }
    }

    // probe.sh sets these to load MSBuild in process; an ordinary build doesn't have them.
    public static void Environment(ProcessStartInfo start)
    {
        foreach (string name in new[] { "MSBUILD_EXE_PATH", "MSBuildSDKsPath", "MSBuildExtensionsPath" })
        {
            start.Environment.Remove(name);
        }
    }

    private static int Compile(ShapeGraph graph, ShapeTemplates templates, WorkspaceState state, CompiledCache? compiled)
    {
        int failed = 0;
        foreach (var wave in graph.Projects.GroupBy(p => p.Depth).OrderBy(g => g.Key).Select(g => g.ToArray()))
        {
            Parallel.ForEach(wave, new ParallelOptions { MaxDegreeOfParallelism = System.Environment.ProcessorCount }, project =>
            {
                var output = new StringWriter(CultureInfo.InvariantCulture);
                var unit = new Unit(project.Name, project.Directory, templates.Arguments(project));
                var inputs = compiled?.Read(unit);
                int exit = 0;
                if (inputs != null && compiled!.Restore(inputs) is { } messages)
                {
                    output.Write(messages);
                }
                else
                {
                    exit = new WorkspaceCompiler(state, unit, alone: wave.Length < System.Environment.ProcessorCount).Run(output);
                    if (exit == 0 && inputs != null)
                    {
                        compiled!.Save(unit, inputs, output.ToString());
                    }
                }
                if (output.GetStringBuilder().Length > 0)
                {
                    lock (graph)
                    {
                        Console.Write(output);
                    }
                }
                if (exit == 0)
                {
                    templates.WriteOutputs(project);
                }
                else
                {
                    Interlocked.Increment(ref failed);
                }
            });
            if (failed != 0)
            {
                return 1;
            }
        }
        return 0;
    }
}

// Marks a tree while its outputs are incomplete. The system releases the lock if this
// process dies, and the file that stays behind says what the next build must remove.
internal sealed class BuildLock : IDisposable
{
    private const string Name = ".shapes.lock";
    private readonly FileStream _file;

    public BuildLock(ShapeGraph graph)
    {
        _file = new(Path.Combine(graph.Root, Name), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        _file.Write(Encoding.UTF8.GetBytes(string.Join('\n', graph.Projects.Select(p => Path.GetRelativePath(graph.Root, p.File)))));
        _file.Flush();
    }

    public void Dispose()
    {
        if (_file.CanWrite)
        {
            File.Delete(_file.Name);
            _file.Dispose();
        }
    }

    // Waits for a build that is still running, and cleans up after one that didn't finish.
    public static void Recover(string entry)
    {
        for (string? root = Path.GetDirectoryName(entry); root != null; root = Path.GetDirectoryName(root))
        {
            string path = Path.Combine(root, Name);
            while (File.Exists(path))
            {
                try
                {
                    using var file = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                    foreach (string line in new StreamReader(file).ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries))
                    {
                        string project = Path.GetFullPath(line, root);
                        if (project.StartsWith(root + "/") && File.Exists(project))
                        {
                            Delete(Path.Combine(Path.GetDirectoryName(project)!, "bin"));
                            Delete(Path.Combine(Path.GetDirectoryName(project)!, "obj"));
                        }
                    }
                    Delete(Path.Combine(root, ".shapes"));
                    File.Delete(path);
                }
                catch (FileNotFoundException)
                {
                }
                catch (IOException)
                {
                    Thread.Sleep(50);
                }
            }
        }

        static void Delete(string directory)
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }
}

// Kind groups problems of the same sort, so a survey can count them.
internal delegate void Report(string kind, string message);

internal sealed class ShapeGraph
{
    // Identity can only reach shared build logic through these.
    private static readonly Regex s_identity = new(@"MSBuildProject|ProjectReference|AssemblyName|RootNamespace|ProjectName|ProjectDir|ProjectPath|ProjectFileName|TargetName|TargetPath|<\s*(Target|UsingTask|Import|Choose|Sdk)\b" +
        @"|CustomAfterMicrosoftCommon|" + StandInName, RegexOptions.IgnoreCase);
    public const string StandInName = @"Shape\d{3,}x";
    private static readonly HashSet<string> s_allowed = new([".cs", ".md", ".txt"], StringComparer.OrdinalIgnoreCase);

    public string Root { get; private init; } = "";
    public Project Entry { get; private init; } = null!;
    public Project[] Projects { get; private init; } = [];
    public (Project Representative, XElement Text)[] Shapes { get; private init; } = [];

    public static ShapeGraph Read(string entry) => Read(entry, (_, message) => throw new NotRegularException(message));

    // A build stops at the first problem. A survey records them all and ignores the graph.
    public static ShapeGraph Read(string entry, Report report)
    {
        Dictionary<string, Project> projects = [];
        Dictionary<string, int> kinds = [];
        List<XElement> texts = [];
        List<Project> ordered = [];
        HashSet<string> active = [];
        var first = Visit(entry);
        if (ordered.GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1) is { } duplicate)
        {
            report("two projects with one name", $"two projects are named {duplicate.Key}");
        }

        string root = Path.GetDirectoryName(first.Directory)!;
        while (!ordered.All(p => p.Directory.StartsWith(root + Path.DirectorySeparatorChar)))
        {
            root = Path.GetDirectoryName(root) ?? throw new NotRegularException("the projects have no common directory");
        }
        Parallel.ForEach(ordered, project => CheckDirectory(root, project, report));
        CheckShared(root, report);

        Dictionary<string, int> shapes = [];
        List<(Project, XElement)> representatives = [];
        foreach (var project in ordered)
        {
            // NuGet picks package versions by distance, so then the structure below matters too.
            bool packages = project.Closure.Append(project).Any(p => texts[p.Kind].Descendants("PackageReference").Any());
            string key = $"{project.Profile}|{string.Join(' ', packages ? project.References.Select(r => $"{r.Shape}").Distinct().Order() : project.Closure.Select(p => p.Profile).Distinct().Order())}";
            if (!shapes.TryGetValue(key, out int shape))
            {
                shapes[key] = shape = representatives.Count;
                representatives.Add((project, texts[project.Kind]));
            }
            project.Shape = shape;
        }
        return new() { Root = root, Entry = first, Projects = [.. ordered], Shapes = [.. representatives] };

        Project Visit(string file)
        {
            if (projects.TryGetValue(file, out var known))
            {
                return known;
            }
            if (!active.Add(file))
            {
                throw new NotRegularException($"{file} references itself");
            }
            string name = Path.GetFileNameWithoutExtension(file);
            var (text, references) = Parse(file, name, report);
            if (!kinds.TryGetValue(text.ToString(), out int kind))
            {
                kinds[text.ToString()] = kind = texts.Count;
                texts.Add(text);
            }
            var project = new Project(name, Path.GetDirectoryName(file)!) { Kind = kind };
            if (references.Select(r => Path.GetFullPath(r.Replace('\\', '/'), project.Directory)).Distinct().Count() != references.Count)
            {
                report("repeated reference", $"{file} references one project twice");
            }
            foreach (string reference in references)
            {
                project.References.Add(Visit(Path.GetFullPath(reference.Replace('\\', '/'), project.Directory)));
            }
            project.Resolve();
            projects[file] = project;
            ordered.Add(project);
            return project;
        }
    }

    // Accepts only literal properties, packages and project references.
    private static (XElement, List<string>) Parse(string file, string name, Report report)
    {
        if (!File.Exists(file) || Path.GetExtension(file) != ".csproj")
        {
            report("not a C# project", $"{file} isn't a C# project");
            return (new XElement("Project"), []);
        }
        var root = XDocument.Load(file).Root!;
        List<string> references = [];
        if (root.Name.LocalName != "Project" || root.Attributes().Any(a => a.Name != "Sdk") || (string?)root.Attribute("Sdk") != "Microsoft.NET.Sdk")
        {
            report($"Sdk {(string?)root.Attribute("Sdk") ?? "other"}", $"{file} doesn't use only Microsoft.NET.Sdk");
        }
        foreach (var group in root.Elements().ToArray())
        {
            bool items = group.Name == "ItemGroup";
            if (!items && group.Name != "PropertyGroup" || group.HasAttributes)
            {
                report(items || group.Name == "PropertyGroup" ? "conditional group" : $"<{group.Name.LocalName}>", $"{file} has a conditional group or custom logic");
                if (!items && group.Name != "PropertyGroup")
                {
                    continue;
                }
            }
            foreach (var element in group.Elements().ToArray())
            {
                if (element.HasElements || element.ToString().Contains("$(") || element.ToString().Contains("@(") || element.ToString().Contains(name, StringComparison.OrdinalIgnoreCase) && element.Name != "ProjectReference")
                {
                    report("computed value", $"{file} computes {element.Name}");
                }
                if (!items)
                {
                    if (element.HasAttributes || s_identity.IsMatch(element.ToString()) || element.Name.LocalName is "TargetFrameworks" || element.Name.LocalName.StartsWith("Generate"))
                    {
                        report($"property {element.Name.LocalName}", $"{file} sets {element.Name}");
                    }
                }
                else if (element.Name == "ProjectReference" && element.Attributes().All(a => a.Name == "Include") && !element.Attribute("Include")!.Value.AsSpan().ContainsAny("*?;%"))
                {
                    references.Add(element.Attribute("Include")!.Value);
                    element.Remove();
                }
                else if (element.Name != "PackageReference" || element.Attributes().Any(a => a.Name.LocalName is not ("Include" or "Version")))
                {
                    report($"item {element.Name.LocalName}", $"{file} has a {element.Name} that needs MSBuild");
                }
            }
            if (!group.HasElements)
            {
                group.Remove();
            }
        }
        return (root, references);
    }

    private static void CheckDirectory(string root, Project project, Report report)
    {
        if (!Regex.IsMatch(Path.GetRelativePath(root, project.File), "^[A-Za-z0-9._/-]+$"))
        {
            report("unusual path", $"{project.File} has unusual characters in its path");
        }
        if (Regex.IsMatch(project.File, StandInName, RegexOptions.IgnoreCase))
        {
            report("unusual path", $"{project.File} is named like a stand-in");
        }
        HashSet<string> sources = new(StringComparer.OrdinalIgnoreCase);
        foreach (string path in Directory.Exists(project.Directory) ? Directory.EnumerateFileSystemEntries(project.Directory) : [])
        {
            string name = Path.GetFileName(path);
            if (name.ToLowerInvariant() is "bin" or "obj")
            {
                report("built before", $"{project.Name} was built before");
                continue;
            }
            foreach (string file in Directory.Exists(path) ? Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories) : [path])
            {
                if (!s_allowed.Contains(Path.GetExtension(file)) && file != project.File)
                {
                    report($"file {(ShapeGraph.IsShared(file) ? Path.GetFileName(file) : Path.GetExtension(file).ToLowerInvariant())}", $"{file} might affect only this project");
                }
                // The SDK rejects sources whose names differ only by case, and the compiler task rejects quotes.
                if (IsSource(file) && (!sources.Add(file) || file.Any(c => c == '"' || char.IsControl(c))))
                {
                    report("unusual source name", $"{file} has a name the SDK doesn't accept");
                }
            }
        }
        if (sources.Count == 0)
        {
            report("no sources", $"{project.Name} has no sources");
        }
        // Settings between the root and the project would apply to some members only.
        for (string directory = Path.GetDirectoryName(project.Directory)!; directory != root; directory = Path.GetDirectoryName(directory)!)
        {
            if (Directory.EnumerateFiles(directory).FirstOrDefault(IsShared) is { } file)
            {
                report("nested shared file", $"{file} applies to only some projects");
            }
        }
    }

    // MSBuild ignores case here, even on Linux.
    public static bool IsSource(string file) => Path.GetExtension(file).Equals(".cs", StringComparison.OrdinalIgnoreCase);

    public static bool IsShared(string file) => Path.GetFileName(file).ToLowerInvariant() is var name &&
        (name.StartsWith("directory.") || name is ".editorconfig" or ".globalconfig" or "global.json" or "nuget.config" || name.EndsWith(".rsp"));

    // The stand-ins live under the same root, so the SDK applies these files itself.
    private static void CheckShared(string root, Report report)
    {
        for (string? directory = root; directory != null; directory = Path.GetDirectoryName(directory))
        {
            foreach (string file in Directory.EnumerateFiles(directory).Where(IsShared))
            {
                string text = File.ReadAllText(file);
                if (Path.GetExtension(file) is ".props" or ".targets" && s_identity.IsMatch(text))
                {
                    report("shared logic", $"{file} can treat projects differently");
                }
                if (Path.GetFileName(file) is ".editorconfig" or ".globalconfig" && text.Contains('/'))
                {
                    report("editorconfig paths", $"{file} may match only some paths");
                }
            }
        }
    }
}

// One file the SDK wrote, able to produce the same file for another project.
internal sealed class Template
{
    private readonly ShapeTemplates _owner;
    private readonly List<Node> _nodes;
    private readonly bool _json;
    private readonly bool _newline;

    // Children is null for a single line, or for a block that names no project.
    private sealed record Node(string Head, List<Node>? Children, string Tail, bool Fixed);

    public Template(ShapeTemplates owner, string text, bool json)
    {
        _owner = owner;
        _json = json;
        _newline = text.EndsWith('\n');
        string[] lines = (_newline ? text[..^1] : text).Split('\n');
        int next = 0;
        _nodes = json ? Read(lines, ref next) : [.. lines.Select(Line)];
    }

    private Node Line(string text) => new(text, null, "", !_owner.Mentions(text));

    // The JSON files are always indented, so each brace or bracket ends its line.
    private List<Node> Read(string[] lines, ref int next)
    {
        List<Node> nodes = [];
        while (next < lines.Length && lines[next].TrimStart() is not ['}' or ']', ..])
        {
            string head = lines[next++];
            if (head is not [.., '{' or '['])
            {
                nodes.Add(Line(head.TrimEnd(',')));
                continue;
            }
            var children = Read(lines, ref next);
            string tail = lines[next++].TrimEnd(',');
            // Large blocks that name no project are the same for everyone, so keep them as text.
            nodes.Add(children.All(c => c.Fixed) && !_owner.Mentions(head)
                ? new(string.Join('\n', children.Count == 0 ? [head, tail] : new[] { head, string.Join(",\n", children.Select(c => c.Head)), tail }), null, "", true)
                : new(head, children, tail, false));
        }
        return nodes;
    }

    public string Render(Project project)
    {
        var builder = new StringBuilder();
        Render(builder, _nodes, project, _owner.StandIn(project), project, "", "");
        if (_newline)
        {
            builder.Append('\n');
        }
        return builder.ToString();
    }

    // The subject is the project a block describes, which may be a reference of the one being
    // written. The template describes the stand-in in its place.
    private void Render(StringBuilder builder, List<Node> nodes, Project project, Project standIn, Project subject, string parent, string grandparent)
    {
        List<(string Head, Node Node, Project StandIn, Project Subject)> items = [];
        Dictionary<string, (Node Node, Project StandIn)> entries = [];
        // NuGet and the SDK list every transitive reference here, and only direct ones elsewhere.
        bool closure = !_json || parent is "projects" or "libraries" || grandparent == "targets";
        for (int i = 0; i < nodes.Count; i++)
        {
            var node = nodes[i];
            if (node.Fixed)
            {
                items.Add((node.Head, node, standIn, subject));
                continue;
            }
            if (_owner.Reference(node.Head, standIn) is not { } listed)
            {
                items.Add((ShapeTemplates.Substitute(node.Head, project, (standIn, subject)), node, standIn, subject));
                continue;
            }
            // A reference may be listed several times, as a .dll and a .pdb, but always next to its own kind.
            string kind = (closure ? listed.Profile : $"{listed.Kind}") + '|' + (_json ? "" : node.Head.Replace(listed.Directory, "").Replace(listed.Name, ""));
            if (!entries.TryAdd(kind, (node, listed)))
            {
                continue;
            }
            foreach (var member in closure ? subject.Closure : (IEnumerable<Project>)subject.References)
            {
                if (closure ? member.Profile == listed.Profile : member.Kind == listed.Kind)
                {
                    items.Add((ShapeTemplates.Substitute(node.Head, project, (standIn, subject), (listed, member)), node, listed, member));
                }
            }
        }
        if (entries.Count > 0 && _json)
        {
            // Stand-ins sort after their references, so one listed first was put there on purpose.
            bool packagesFirst = parent == "libraries" || grandparent == "targets";
            int pinned = !nodes[0].Fixed && _owner.Reference(nodes[0].Head, standIn) == null ? 1 : 0;
            var order = closure && !items[^1].Head.TrimStart(' ', '"').StartsWith('/') ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
            items = [.. items.Take(pinned), .. items.Skip(pinned).OrderBy(i => packagesFirst && !i.Node.Fixed).ThenBy(i => ShapeTemplates.SortKey(i.Head), order)];
        }
        else if (entries.Count > 0)
        {
            ShapeTemplates.SortReferences(items);
        }
        for (int i = 0; i < items.Count; i++)
        {
            var (head, node, innerStandIn, inner) = items[i];
            builder.Append(head);
            if (node.Children != null)
            {
                builder.Append('\n');
                Render(builder, node.Children, project, innerStandIn, inner, node.Head.Split('"') is [_, var key, ..] ? key : "", parent);
                builder.Append('\n').Append(node.Tail);
            }
            if (i + 1 < items.Count)
            {
                builder.Append(_json ? ",\n" : "\n");
            }
        }
    }
}

internal sealed class ShapeTemplates
{
    public static readonly StringComparer Order = StringComparer.OrdinalIgnoreCase;
    private const string Source = "ShapeSource.cs";
    // The SDK's own choice: every .cs file outside bin, obj and hidden folders.
    private static readonly Regex s_sources = new(@"^true\|true\|\.cs\|(;(bin|obj)/[\w./-]*/\*\*)+;\*\*/\*\.user;\*\*/\*\.\*proj;\*\*/\*\.sln;\*\*/\*\.slnx;\*\*/\*\.vssscc;\*\*/\.DS_Store\|;;\*\*/\.\*/\*\*$", RegexOptions.IgnoreCase);

    private readonly string _files;
    private readonly Func<string, string> _update;
    private readonly Project[] _standIns;
    private readonly Shape[] _shapes;
    private readonly ConcurrentDictionary<Project, string[]> _sources = [];

    private sealed record Shape(Dictionary<string, Template> Inputs, Dictionary<string, Template> Outputs, Dictionary<string, (byte[] Bytes, DateTime Written)> Copies,
        Template Arguments, Dictionary<string, Template> Hashed, string Intermediate, string Output, byte[]? AppHost);

    private ShapeTemplates(string files, Func<string, string> update, Project[] standIns)
    {
        _files = files;
        _update = update;
        _standIns = standIns;
        _shapes = new Shape[standIns.Length];
    }

    private static Project[] StandIns(ShapeGraph graph, string skeleton)
    {
        var standIns = new Project[graph.Shapes.Length];
        for (int i = 0; i < standIns.Length; i++)
        {
            var representative = graph.Shapes[i].Representative;
            string name = $"Shape{i:000}x";
            var standIn = standIns[i] = new Project(name, Path.Combine(skeleton, name)) { Kind = representative.Kind, Shape = i };
            // The representative came first in dependency order, so its references already have stand-ins.
            standIn.References.AddRange(representative.References.Select(r => r.Shape).Distinct().Order().Select(s => standIns[s]));
            standIn.Resolve();
        }
        return standIns;
    }

    public static void RunSdk(ShapeGraph graph, string dotnet, string targets, string skeleton, string capture)
    {
        var standIns = StandIns(graph, skeleton);
        foreach (var standIn in standIns)
        {
            var xml = new XElement(graph.Shapes[standIn.Shape].Text);
            xml.Add(new XElement("ItemGroup", standIn.References.Select(r => new XElement("ProjectReference", new XAttribute("Include", $"../{r.Name}/{r.Name}.csproj")))));
            Directory.CreateDirectory(standIn.Directory);
            File.WriteAllText(standIn.File, xml.ToString());
            File.WriteAllText(Path.Combine(standIn.Directory, Source), "internal static class ShapeSource { static void Main() { } }");
        }

        // The entry point's stand-in may not reach all the others. A solution would, but it
        // gives every project a configuration before its own settings are read.
        string all = Path.Combine(skeleton, "Shapes.proj"), files = string.Join(';', standIns.Select(s => s.File));
        File.WriteAllText(all, new XElement("Project", new XAttribute("DefaultTargets", "Build"),
            new XElement("PropertyGroup", new XElement("RestoreGraphProjectInput", files)),
            new XElement("Import", new XAttribute("Project", "$(MSBuildToolsPath)/NuGet.targets")),
            new XElement("Target", new XAttribute("Name", "Build"),
                new XElement("MSBuild", new XAttribute("Projects", files), new XAttribute("BuildInParallel", "true")))).ToString());
        var start = new ProcessStartInfo(dotnet, ["build", all, "--tl:off", "-v:q", "-nr:false",
            "-p:ProvideCommandLineArgs=true", $"-p:CustomAfterMicrosoftCommonTargets={targets}", $"-p:CaptureRoot={capture}",
            $"-logger:{nameof(EnvironmentReads)},{typeof(ShapeCache).Assembly.Location};{Path.Combine(capture, ShapeCache.EnvironmentFile)}"])
        {
            RedirectStandardOutput = true,
            // global.json is found from here.
            WorkingDirectory = graph.Root
        };
        ShapeBuild.Environment(start);
        start.Environment["DOTNET_TieredPGO"] = "0";
        Directory.CreateDirectory(capture);
        using var process = Process.Start(start)!;
        string output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0)
        {
            throw new NotRegularException($"the stand-in projects didn't build: {output}");
        }
        if (output.Contains(": warning "))
        {
            throw new NotRegularException($"the SDK has warnings to report: {output}");
        }

        // Only bin and obj are read back, so anything else would be lost.
        var known = standIns.SelectMany(s => new[] { s.File, Path.Combine(s.Directory, Source), Path.Combine(s.Directory, "bin"), Path.Combine(s.Directory, "obj") }).Append(all).ToHashSet();
        var written = standIns.SelectMany(s => Directory.EnumerateFileSystemEntries(s.Directory))
            .Concat(Directory.EnumerateFileSystemEntries(skeleton).Except(standIns.Select(s => s.Directory)));
        if (written.FirstOrDefault(f => !known.Contains(f)) is { } stray)
        {
            throw new NotRegularException($"the SDK wrote {Path.GetRelativePath(skeleton, stray)} outside bin and obj");
        }
    }

    // The stand-ins' files may have been saved elsewhere, but always describe the skeleton directory.
    public static ShapeTemplates Load(ShapeGraph graph, string skeleton, string files, string capture, Func<string, string> update)
    {
        var standIns = StandIns(graph, skeleton);
        var templates = new ShapeTemplates(files, update, standIns);
        Parallel.For(0, standIns.Length, i => templates._shapes[i] = templates.Load(standIns[i], capture));
        return templates;
    }

    private string Read(string path) => _update(Encoding.UTF8.GetString(File.ReadAllBytes(path)));

    private string FilesOf(Project standIn) => Path.Combine(_files, standIn.Name);

    private Shape Load(Project standIn, string capture)
    {
        string name = standIn.Name, files = FilesOf(standIn);
        string response = Path.Combine(capture, name + ".rsp");
        if (!File.Exists(response))
        {
            throw new NotRegularException($"{name} didn't compile");
        }
        Template arguments = new(this, Read(response), json: false);
        string output = Regex.Match(File.ReadAllText(response), "(?m)^/out:(.*)$").Groups[1].Value;
        string intermediate = Path.GetDirectoryName(output)!, bin = "";
        string[] options = File.ReadAllLines(response);
        foreach (string option in new[] { "/deterministic+", "/debug:portable", $"/refout:{intermediate}/refint/{name}.dll" })
        {
            if (!options.Contains(option))
            {
                throw new NotRegularException($"the compiler runs without {option.Replace(name, "...")}");
            }
        }
        // The SDK copies these from the stand-in, not from the project.
        if (options.FirstOrDefault(o => o.StartsWith("/doc:") || o.StartsWith("/errorlog:")) is { } extra)
        {
            throw new NotRegularException($"the compiler also writes {extra}");
        }
        string sources = File.ReadAllText(Path.Combine(capture, name + ".sources")).Trim();
        if (!s_sources.IsMatch(sources))
        {
            throw new NotRegularException($"sources are chosen by {sources}");
        }
        Dictionary<string, Template> inputs = [], outputs = [];
        Dictionary<string, (byte[], DateTime)> copies = [];
        byte[]? appHost = null;
        var hashed = Directory.EnumerateFiles(capture, name + ".*.cache").ToDictionary(f => Path.GetFileName(f), f => new Template(this, Read(f), json: false));
        if (!Directory.Exists(Path.Combine(files, "bin")) || !Directory.Exists(Path.Combine(files, "obj")))
        {
            throw new NotRegularException("outputs go outside the project directory");
        }
        foreach (string file in Directory.EnumerateFiles(Path.Combine(files, "bin"), name + ".dll", SearchOption.AllDirectories))
        {
            bin = bin == "" ? Path.GetDirectoryName(Path.GetRelativePath(files, file))! : throw new NotRegularException("a project has several outputs");
        }
        foreach (string path in new[] { "obj", "bin" }.SelectMany(d => Directory.EnumerateFiles(Path.Combine(files, d), "*", SearchOption.AllDirectories)))
        {
            string file = Path.GetRelativePath(files, path), leaf = Path.GetFileName(file);
            bool intoBin = file.StartsWith("bin");
            if (leaf == name + ".assets.cache" || leaf.EndsWith(".AssemblyReference.cache"))
            {
                // Binary caches. The SDK recreates them when it needs them.
                continue;
            }
            if (leaf is "apphost" || leaf == name)
            {
                appHost = File.ReadAllBytes(path);
                if (!appHost.AsSpan().StartsWith("\u007fELF"u8))
                {
                    throw new NotRegularException("only Linux executables are supported");
                }
                continue;
            }
            switch (Path.GetExtension(leaf))
            {
                case ".dll" or ".pdb" when Mentions(leaf):
                    break;
                case ".json":
                    (intoBin ? outputs : inputs)[file] = new(this, Read(path), json: true);
                    break;
                case ".txt" or ".Up2Date":
                    outputs[file] = new(this, Read(path), json: false);
                    break;
                case ".cs" or ".props" or ".targets" or ".editorconfig" or ".cache":
                    string text = Read(path);
                    if (Path.GetExtension(leaf) is ".props" or ".targets" && text.Contains("<Import "))
                    {
                        throw new NotRegularException("a package adds its own build logic");
                    }
                    if (Path.GetExtension(leaf) == ".cache" && leaf != "project.nuget.cache" && !hashed.ContainsKey(leaf))
                    {
                        // An unknown hash could depend on the project's name or path.
                        throw new NotRegularException($"{file} has unknown inputs");
                    }
                    inputs[file] = new(this, text, leaf == "project.nuget.cache");
                    break;
                case var _ when intoBin:
                    copies[file] = (File.ReadAllBytes(path), File.GetLastWriteTimeUtc(path));
                    break;
                default:
                    throw new NotRegularException($"the SDK wrote {file}, which has no rule");
            }
        }
        return new(inputs, outputs, copies, arguments, hashed, intermediate, bin, appHost);
    }

    public bool Mentions(string text) => _standIns.Any(s => text.Contains(s.Name));

    public Project StandIn(Project project) => _standIns[project.Shape];

    // The reference a line lists, or null when it only describes its subject.
    public Project? Reference(string text, Project subject)
    {
        Project? found = null;
        foreach (var standIn in _standIns)
        {
            if (standIn != subject && text.Contains(standIn.Name))
            {
                found = found == null ? standIn : throw new NotRegularException($"one line names several projects: {text}");
            }
        }
        return found;
    }

    public static string Substitute(string text, Project project, params ReadOnlySpan<(Project From, Project To)> replacements)
    {
        foreach (var (from, to) in replacements)
        {
            if (text.Contains(from.Name))
            {
                text = text.Replace(from.Directory + "/", to.Directory + "/")
                    .Replace($"../{from.Name}/", Path.GetRelativePath(project.Directory, to.Directory) + "/")
                    .Replace(from.Name + ".csproj.Up2Date", Marker(to.Name))
                    .Replace(from.Name, to.Name);
            }
        }
        return text;
    }

    // Entries are ordered by path, or by name without its version.
    public static string SortKey(string head)
    {
        string key = head.TrimStart(' ', '"');
        return key.StartsWith('/') ? key : key[..(key.IndexOfAny(['/', '"', ' ']) is var end and >= 0 ? end : key.Length)];
    }

    // Microsoft.Common shortens this file's name when the project file's name is longer than 17 characters.
    private static string Marker(string name)
    {
        string file = name + ".csproj";
        if (file.Length <= 17)
        {
            return file + ".Up2Date";
        }
        int first = (5381 << 16) + 5381, second = first;
        for (int i = 0; i < file.Length; i += 4)
        {
            first = ((first << 5) + first + (first >> 27)) ^ Pair(i);
            if (file.Length - i > 2)
            {
                second = ((second << 5) + second + (second >> 27)) ^ Pair(i + 2);
            }
        }
        return $"{file[..8]}.{first + (second * 1566083941):X8}.Up2Date";

        int Pair(int i) => file[i] | (i + 1 < file.Length ? file[i + 1] << 16 : 0);
    }

    // ResolveAssemblyReference orders references by file name, mixed with the framework's.
    public static void SortReferences<T>(List<(string Head, T Node, Project StandIn, Project Subject)> items)
    {
        for (int i = 0; i < items.Count; i++)
        {
            int start = i;
            while (i < items.Count && items[i].Head.EndsWith(".dll") && Path.IsPathRooted(items[i].Head.Replace("/reference:", "")))
            {
                i++;
            }
            if (i - start > 1)
            {
                var sorted = items[start..i].OrderBy(item => Path.GetFileName(item.Head), Order).ToArray();
                sorted.CopyTo(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(items)[start..]);
            }
        }
    }

    // The rules must reproduce the SDK's own files for the stand-ins before they apply to anyone else.
    public void Verify()
    {
        foreach (var standIn in _standIns)
        {
            var shape = _shapes[standIn.Shape];
            foreach (var (file, template) in shape.Inputs.Concat(shape.Outputs).Where(t => !IsHash(t.Key)))
            {
                Match(file, template.Render(standIn), Read(Path.Combine(FilesOf(standIn), file)));
            }
            foreach (string file in shape.Inputs.Keys.Where(IsHash))
            {
                Match(file, HashFile(file, standIn, f => Read(Path.Combine(FilesOf(standIn), f))), Read(Path.Combine(FilesOf(standIn), file)));
            }

            void Match(string file, string actual, string expected)
            {
                if (file.EndsWith(".FileListAbsolute.txt"))
                {
                    // Used as a set, in no particular order.
                    (actual, expected) = (Sorted(actual), Sorted(expected));
                }
                if (actual.TrimStart('\uFEFF') != expected.TrimStart('\uFEFF'))
                {
                    int at = actual.Zip(expected).TakeWhile(p => p.First == p.Second).Count();
                    throw new NotRegularException($"{file} doesn't follow the rules at {at}: {Around(actual, at)} instead of {Around(expected, at)}");
                }
            }

            static string Sorted(string text) => string.Join('\n', text.Split('\n').Order(StringComparer.Ordinal));
            static string Around(string text, int at) => text[Math.Max(0, at - 40)..Math.Min(text.Length, at + 40)].Replace("\n", "\\n");
        }
    }

    private static bool IsHash(string file) => file.EndsWith(".cache");

    private string HashFile(string file, Project project, Func<string, string> read)
    {
        var shape = _shapes[project.Shape];
        if (file.EndsWith("project.nuget.cache"))
        {
            string text = shape.Inputs[file].Render(project), hash = Convert.ToBase64String(BitConverter.GetBytes(Fnv(read($"obj/{project.Name}.csproj.nuget.dgspec.json"))));
            return Regex.Replace(text, "(\"dgSpecHash\": \")[^\"]*", m => m.Groups[1].Value + hash);
        }
        bool ignoreCase = file.EndsWith(".CoreCompileInputs.cache");
        // Same algorithm as MSBuild's Hash task.
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (string line in Lines(shape.Hashed[Path.GetFileName(file)], project))
        {
            sha.AppendData(Encoding.UTF8.GetBytes((ignoreCase ? line.ToUpperInvariant() : line) + '\u2028'));
        }
        return Convert.ToHexStringLower(sha.GetHashAndReset()) + "\n";
    }

    // NuGet hashes the compact form of the restore graph in 4 KB pieces.
    private static ulong Fnv(string json)
    {
        const ulong offset = 14695981039346656037, prime = 1099511628211;
        ulong total = 0, hash = offset;
        int count = 0;
        bool quoted = false, escaped = false, any = false;
        foreach (char value in json)
        {
            if (!quoted && value is (' ' or '\n'))
            {
                continue;
            }
            if (value > 127)
            {
                throw new NotRegularException("the restore graph has non-ASCII text");
            }
            if (value == '"' && !escaped)
            {
                quoted = !quoted;
            }
            escaped = value == '\\' && !escaped;
            hash = (hash ^ value) * prime;
            if (++count == 4096)
            {
                Flush();
            }
        }
        if (count > 0)
        {
            Flush();
        }
        return total;

        void Flush()
        {
            total = any ? (total ^ hash) * prime : hash;
            (hash, count, any) = (offset, 0, true);
        }
    }

    private IEnumerable<string> Lines(Template template, Project project) =>
        template.Render(project).TrimEnd('\n').Split('\n').SelectMany(line => line == Source ? Sources(project) : [line]);

    private string[] Sources(Project project) => _sources.GetOrAdd(project, p => p == _standIns.ElementAtOrDefault(p.Shape) ? [Source] :
        [.. Directory.EnumerateFiles(p.Directory, "*", SearchOption.AllDirectories).Where(ShapeGraph.IsSource).Select(f => Path.GetRelativePath(p.Directory, f))
            .Where(f => !Path.GetDirectoryName(f)!.Split('/').Any(d => d.StartsWith('.'))).Order(Order)]);

    public string[] Arguments(Project project) =>
        ["/noconfig", "/nologo", .. CommandLineParser.SplitCommandLineIntoArguments(string.Join('\n', _shapes[project.Shape].Arguments.Render(project).TrimEnd('\n').Split('\n')
            .SelectMany(line => line == Source ? Sources(project).Select(s => s.AsSpan().ContainsAny(' ', '\t') ? $"\"{s}\"" : s) : [line])), removeHashComments: false)];

    public void WriteInputs(Project project)
    {
        var shape = _shapes[project.Shape];
        Sources(project);
        Directory.CreateDirectory(Path.Combine(project.Directory, shape.Intermediate, "ref"));
        Directory.CreateDirectory(Path.Combine(project.Directory, shape.Intermediate, "refint"));
        Directory.CreateDirectory(Path.Combine(project.Directory, shape.Output));
        Dictionary<string, string> written = [];
        // Later builds compare timestamps: restore's files, then hashes, then the sources they guard.
        foreach (var (file, template) in shape.Inputs.OrderBy(t => IsHash(t.Key) ? 1 : t.Key.EndsWith(".cs") || t.Key.EndsWith(".editorconfig") ? 2 : 0))
        {
            string name = Substitute(file, project, (StandIn(project), project));
            string text = written[name] = IsHash(file) ? HashFile(file, project, f => written[f]) : template.Render(project);
            File.WriteAllText(Path.Combine(project.Directory, name), text);
        }
    }

    // Runs after the project compiles, so timestamps follow the order of an ordinary build.
    public void WriteOutputs(Project project)
    {
        var shape = _shapes[project.Shape];
        string intermediate = Path.Combine(project.Directory, shape.Intermediate), output = Path.Combine(project.Directory, shape.Output);
        File.Copy(Path.Combine(intermediate, "refint", project.Name + ".dll"), Path.Combine(intermediate, "ref", project.Name + ".dll"));
        foreach (var member in project.Closure.Append(project))
        {
            string from = Path.Combine(member.Directory, _shapes[member.Shape].Intermediate);
            File.Copy(Path.Combine(from, member.Name + ".dll"), Path.Combine(output, member.Name + ".dll"));
            File.Copy(Path.Combine(from, member.Name + ".pdb"), Path.Combine(output, member.Name + ".pdb"));
        }
        foreach (var (file, (bytes, written)) in shape.Copies)
        {
            // The next build compares timestamps to decide whether to copy these again.
            string path = Path.Combine(project.Directory, file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, bytes);
            File.SetLastWriteTimeUtc(path, written);
        }
        if (shape.AppHost != null)
        {
            WriteAppHost(shape.AppHost, _standIns[project.Shape].Name + ".dll", project.Name + ".dll", Path.Combine(intermediate, "apphost"));
            File.Copy(Path.Combine(intermediate, "apphost"), Path.Combine(output, project.Name));
        }
        foreach (var (file, template) in shape.Outputs.OrderBy(t => t.Key.EndsWith(".Up2Date")))
        {
            File.WriteAllText(Path.Combine(project.Directory, Substitute(file, project, (StandIn(project), project))), template.Render(project));
        }
    }

    // The launcher stores its application's name in a fixed, zero-filled slot.
    private static void WriteAppHost(byte[] source, string from, string to, string path)
    {
        byte[] bytes = [.. source], old = Encoding.UTF8.GetBytes(from), name = Encoding.UTF8.GetBytes(to);
        int at = bytes.AsSpan().IndexOf(old), length = Math.Max(old.Length, name.Length);
        if (at < 0 || bytes.AsSpan(at + old.Length, length - old.Length + 1).ContainsAnyExcept((byte)0))
        {
            throw new NotRegularException("the launcher has an unknown layout");
        }
        bytes.AsSpan(at, length).Clear();
        name.CopyTo(bytes, at);
        File.WriteAllBytes(path, bytes);
        File.SetUnixFileMode(path, (UnixFileMode)0b111_101_101);
    }
}
