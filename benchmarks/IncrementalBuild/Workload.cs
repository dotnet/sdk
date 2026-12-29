// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Security.Cryptography;

namespace IncrementalBuild;

internal sealed class Workload
{
    private readonly string _framework;
    private readonly string _dotnet;
    private readonly int _factor;
    private int _expected;
    private int _localDelta;

    public string Root { get; }
    public string Entry { get; }
    public string Source { get; }
    public string Output { get; }
    public int Projects { get; }
    public int OriginalProjects { get; }
    public double MigrationMilliseconds { get; }
    public int Files { get; }
    public string SdkVersion { get; }
    public bool CommonOutput { get; }
    public string Expected => (_expected * _factor + _localDelta).ToString();

    public Workload(string workspace, int projects, int files, bool commonOutput, int groups, bool libraryEntry = false,
        string dotnet = "dotnet")
    {
        _dotnet = dotnet;
        Root = groups == 0 ? workspace : Directory.CreateDirectory(Path.Combine(workspace, "original")).FullName;
        OriginalProjects = projects;
        Projects = groups == 0 ? projects : groups + 2;
        Files = files;
        CommonOutput = commonOutput;
        SdkVersion = Run(_dotnet, ["--version"]).Trim();
        _framework = $"net{SdkVersion.Split('.')[0]}.0";
        string[] libraries = [.. Enumerable.Range(0, Math.Max(0, projects - 2)).Select(i => $"Library{i}")];
        if (libraries.Length > 0)
        {
            Project("Shared", []);
            foreach (string library in libraries)
            {
                Project(library, ["Shared"]);
            }
        }
        Entry = Project("App", libraries, executable: !libraryEntry);
        Source = Path.Combine(Root, projects == 1 ? "App" : "Shared", "Value.cs");
        Edit(1);
        for (int i = 0; i < files; i++)
        {
            string folder = projects == 1 ? "App" : libraries[i % libraries.Length];
            File.WriteAllText(Path.Combine(Root, folder, $"C{i}.cs"),
                $"public static class C{i} {{ public static int F() => Value.Read() + Value.K; }}");
        }
        _factor = Math.Max(1, libraries.Length);
        string calls = string.Join("+", Enumerable.Range(0, _factor).Select(i => $"C{i}.F()"));
        File.WriteAllText(Path.Combine(Root, "App", "Program.cs"), libraryEntry
            ? $"public static class Totals {{ public static int Read() => {calls}; }}"
            : $"System.Console.WriteLine({calls});");
        if (groups > 0)
        {
            long start = Stopwatch.GetTimestamp();
            Root = Path.Combine(workspace, "grouped");
            Entry = GroupProjects.Migrate(Entry, Root, groups);
            Source = Path.Combine(Root, "Shared", "Value.cs");
            MigrationMilliseconds = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            Console.Error.WriteLine($"Migrated {projects} projects to {Projects} in {MigrationMilliseconds:F1} ms.");
        }
        Output = commonOutput ? Deployment.SharedDirectory(Entry) : Path.Combine(Root, "App", "bin", "Debug", _framework);
    }

    private string Project(string name, string[] references, bool executable = false)
    {
        string folder = Directory.CreateDirectory(Path.Combine(Root, name)).FullName;
        string path = Path.Combine(folder, name + ".csproj");
        string items = string.Concat(references.Select(p => $"<ProjectReference Include=\"../{p}/{p}.csproj\" />"));
        string output = executable ? "<OutputType>Exe</OutputType>" : "";
        File.WriteAllText(path, $"""
            <Project Sdk="Microsoft.NET.Sdk"><PropertyGroup>{output}<TargetFramework>{_framework}</TargetFramework></PropertyGroup><ItemGroup>{items}</ItemGroup></Project>
            """);
        return path;
    }

    public void Edit(int value, int constant = 10, string extra = "", bool atomic = false)
    {
        _expected = value + constant;
        string path = atomic ? Path.ChangeExtension(Source, ".tmp") : Source;
        File.WriteAllText(path, $"public static class Value {{ public const int K = {constant}; " +
            $"public static int Read() => {value}; {extra} }}\n");
        if (atomic)
        {
            File.Move(path, Source, overwrite: true);
        }
    }

    public void EditLibrary(int delta)
    {
        string path = Projects == 1 ? Path.Combine(Root, "App", "C0.cs") :
            Path.Combine(Root, OriginalProjects == Projects ? "" : "Group0", "Library0", "C0.cs");
        if (!File.Exists(path))
        {
            throw new FileNotFoundException("Expected the first library source.", path);
        }
        File.WriteAllText(path, $"public static class C0 {{ public static int F() => Value.Read() + Value.K + {delta}; }}");
        _localDelta = delta;
    }

    public void Verify()
    {
        string actual = Run(_dotnet, [Path.Combine(Output, "App.dll")]).Trim();
        if (actual != Expected)
        {
            throw new InvalidDataException($"Expected {Expected}, got {actual}");
        }
    }

    public void Parity()
    {
        var before = Artifacts();
        Sdk("-t:Rebuild");
        Verify();
        var after = Artifacts();
        var diff = before.Keys.Union(after.Keys).Where(p => before.GetValueOrDefault(p) != after.GetValueOrDefault(p));
        if (after.Count == 0 || diff.Any())
        {
            throw new InvalidDataException($"Artifact mismatch: {string.Join(", ", diff)}");
        }
        Console.Error.WriteLine($"Matched {after.Count} artifacts against SDK Rebuild.");
    }

    internal Dictionary<string, string> Artifacts()
    {
        var folders = Directory.GetDirectories(Root);
        IEnumerable<string> outputs = CommonOutput ? [Output] : folders.Select(f => Path.Combine(f, "bin", "Debug"));
        var references = folders.SelectMany(f => Directory.EnumerateFiles(Path.Combine(f, "obj", "Debug", _framework, "ref"), "*.dll"));
        return outputs.SelectMany(f => Directory.EnumerateFiles(f, "*", SearchOption.AllDirectories))
            .Concat(references).ToDictionary(p => p, p => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(p))));
    }

    private string[] BuildArguments(string[] options) =>
        ["build", Entry, "--tl:off", "-v:q", .. Deployment.LayoutOptions(Entry, CommonOutput), .. options];

    public string Sdk(params string[] options) => Run(_dotnet, BuildArguments(options));

    public void TraceSdk(string prefix, bool inProcess = false)
    {
        string trace = prefix + ".nettrace";
        var start = new ProcessStartInfo("dotnet-trace");
        if (inProcess)
        {
            // Otherwise the trace may only show the CLI waiting for the MSBuild server.
            start.Environment["MSBUILDUSESERVER"] = "0";
        }
        string output = Run(start, ["collect", "--profile", Diagnostics.TraceProfile,
            "-o", trace, "--", "dotnet", .. BuildArguments(["-mt", "--no-restore"])]);
        File.WriteAllText(prefix + ".log", output);
        if (new FileInfo(trace).Length == 0)
        {
            throw new InvalidDataException("Empty SDK trace.");
        }
        Verify();
    }

    public string Run(string tool, params string[] args) => Run(new ProcessStartInfo(tool), args);

    private string Run(ProcessStartInfo start, string[] args)
    {
        start.WorkingDirectory = Root;
        start.RedirectStandardOutput = true;
        foreach (string arg in args)
        {
            start.ArgumentList.Add(arg);
        }
        using var process = Process.Start(start)!;
        string output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"{start.FileName} {string.Join(' ', args)} exited {process.ExitCode}: {output}");
        }
        return output;
    }
}
