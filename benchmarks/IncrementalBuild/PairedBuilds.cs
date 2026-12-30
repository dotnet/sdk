// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace IncrementalBuild;

internal static class PairedBuilds
{
    internal sealed record Sample(string Variant, int Order, string EngineSha256, string Scenario, int Artifacts,
        double? BuildChildCpuMs, double RunWallMs, double? RunChildCpuMs, MSBuildDiagnostics.Profile Build);

    public static int Run(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        int projects = 18, files = 800, rounds = 6;
        bool firstOnly = false, diagnostics = false, cold = false;
        string mode = "mt";
        string? profile = null;
        if (args.Length < 2 || !File.Exists(args[0]) || !File.Exists(args[1]))
        {
            Console.Error.WriteLine("Specify paths to the control and candidate dotnet executables.");
            return 2;
        }
        for (int i = 2; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--projects" when i + 1 < args.Length && int.TryParse(args[i + 1], out projects): i++; break;
                case "--files" when i + 1 < args.Length && int.TryParse(args[i + 1], out files): i++; break;
                case "--rounds" when i + 1 < args.Length && int.TryParse(args[i + 1], out rounds): i++; break;
                case "--mode" when i + 1 < args.Length && args[i + 1] is "default" or "mt" or "graph" or "static-restore":
                    mode = args[++i];
                    break;
                case "--diagnostics": diagnostics = true; break;
                case "--profile" when i + 1 < args.Length:
                    profile = args[++i];
                    diagnostics = true;
                    break;
                case "--first-only": firstOnly = true; break;
                case "--cold": cold = true; firstOnly = true; break;
                default:
                    Console.Error.WriteLine($"Invalid paired build argument: {args[i]}");
                    return 2;
            }
        }
        if (rounds < 1 || files < 1 || (projects != 1 && (projects < 3 || projects - 2 > files)))
        {
            Console.Error.WriteLine("Choose positive counts, 1 or 3+ projects and at least one file per library.");
            return 2;
        }

        Environment.SetEnvironmentVariable("DOTNET_ADD_GLOBAL_TOOLS_TO_PATH", "0");
        Environment.SetEnvironmentVariable("DOTNET_CLI_TELEMETRY_OPTOUT", "1");
        Environment.SetEnvironmentVariable("DOTNET_NOLOGO", "1");
        Environment.SetEnvironmentVariable("DOTNET_CLI_UI_LANGUAGE", "en-US");
        using var profiles = profile == null ? null :
            new StreamWriter(File.Open(profile, FileMode.CreateNew, FileAccess.Write, FileShare.Read));
        if (cold || profiles != null)
        {
            Environment.SetEnvironmentVariable("MSBUILDUSESERVER", "0");
        }
        Console.WriteLine("projects,files,round,order,variant,mode,case,build_ms,through_run_ms,artifacts,sdk,engine_sha256,evaluations,requests,targets,tasks,csc");
        for (int round = 1; round <= rounds; round++)
        {
            BenchmarkGuard.CheckSpace();
            DirectoryInfo root = Directory.CreateTempSubdirectory("paired-build-");
            try
            {
                var rows = new List<string>();
                List<Sample> samples = [];
                Dictionary<string, string>? original = null, edited = null;
                string? version = null;
                for (int order = 1; order <= 2; order++)
                {
                    BenchmarkGuard.CheckSpace();
                    bool control = (round + order) % 2 == 0;
                    string variant = control ? "control" : "candidate";
                    var muxer = new FileInfo(args[control ? 0 : 1]);
                    string host = muxer.ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? muxer.FullName;
                    string workspace = Path.Combine(root.FullName, "src");
                    Workload app = Create();
                    version ??= app.SdkVersion;
                    if (version != app.SdkVersion)
                    {
                        throw new InvalidDataException("Paired builds require matching SDK versions.");
                    }
                    string bin = Path.Combine(Path.GetDirectoryName(host)!, "sdk", version);
                    string hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(bin, "Microsoft.Build.dll"))));
                    string[] options = mode == "default" ? [] : ["-mt"];
                    if (!control && mode == "graph")
                    {
                        options = [.. options, "-graphBuild"];
                    }
                    if (!control && mode == "static-restore")
                    {
                        options = [.. options, "-p:RestoreUseStaticGraphEvaluation=true"];
                    }
                    if (cold || profiles != null)
                    {
                        options = [.. options, "-nr:false"];
                    }
                    if (cold)
                    {
                        string pipe = "build-lab-" + Guid.NewGuid().ToString("N");
                        options = [.. options, $"-p:SharedCompilationId={pipe}"];
                        try
                        {
                            Measure("cold", projects, restore: true);
                        }
                        finally
                        {
                            app.Run(host, Path.Combine(bin, "Roslyn", "bincore", "VBCSCompiler.dll"),
                                $"-pipename:{pipe}", "-shutdown");
                        }
                    }
                    else
                    {
                        Measure("fresh", projects, restore: true);
                    }
                    Directory.Delete(workspace, recursive: true);
                    if (!firstOnly)
                    {
                        BenchmarkGuard.CheckSpace();
                        app = Create();
                        BenchmarkGuard.CheckSpace();
                        string[] restore = ["restore", app.Entry, "--tl:off", "-v:q"];
                        app.Run(host, profiles == null ? restore : [.. restore, "-nr:false"]);
                        Measure("restored", projects);
                        Measure("noop-restore", 0, restore: true);
                        Measure("noop", 0);
                        app.Edit(100 + round);
                        Measure("body", 1);
                        Directory.Delete(workspace, recursive: true);
                    }

                    Workload Create() => new(Directory.CreateDirectory(workspace).FullName, projects, files,
                        commonOutput: false, groups: 0, dotnet: host);

                    void Measure(string scenario, int compilers, bool restore = false)
                    {
                        string[] build = restore ? options : [.. options, "--no-restore"];
                        if (diagnostics)
                        {
                            build = [.. build, "-clp:PerformanceSummary"];
                        }
                        BenchmarkGuard.CheckSpace();
                        double? cpuStart = profiles == null ? null : ChildCpu.Milliseconds();
                        long start = Stopwatch.GetTimestamp();
                        string output = app.Sdk(build);
                        double elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                        double? cpuBuilt = profiles == null ? null : ChildCpu.Milliseconds();
                        long runStart = Stopwatch.GetTimestamp();
                        app.Verify();
                        long end = Stopwatch.GetTimestamp();
                        double throughRun = Stopwatch.GetElapsedTime(start, end).TotalMilliseconds;
                        double? cpuEnd = profiles == null ? null : ChildCpu.Milliseconds();
                        var artifacts = app.Artifacts();
                        var expected = scenario == "body" ? (edited ??= artifacts) : (original ??= artifacts);
                        if (artifacts.Count == 0 || artifacts.Count != expected.Count ||
                            artifacts.Any(pair => expected.GetValueOrDefault(pair.Key) != pair.Value))
                        {
                            var diff = artifacts.Keys.Union(expected.Keys)
                                .Where(path => artifacts.GetValueOrDefault(path) != expected.GetValueOrDefault(path));
                            throw new InvalidDataException($"Output mismatch: round {round}, {variant}, {scenario}: {string.Join(", ", diff)}");
                        }
                        var p = diagnostics ? MSBuildDiagnostics.Parse(app.Projects, scenario, output, elapsed, compilers) : null;
                        if (profiles != null && p != null)
                        {
                            samples.Add(new(variant, order, hash, scenario, artifacts.Count, cpuBuilt - cpuStart,
                                Stopwatch.GetElapsedTime(runStart, end).TotalMilliseconds, cpuEnd - cpuBuilt, p));
                        }
                        rows.Add($"{projects},{files},{round},{order},{variant},{mode},{scenario},{elapsed:F3},{throughRun:F3}," +
                            $"{artifacts.Count},{version},{hash},{p?.ProjectEvaluations.Calls},{p?.Projects.Calls}," +
                            $"{p?.Targets.Calls},{p?.Tasks.Calls},{p?.Csc.Calls}");
                    }
                }
                if (profiles != null)
                {
                    WriteProfile(profiles, projects, files, round, mode, version!, samples);
                }
                foreach (string row in rows)
                {
                    Console.WriteLine(row);
                }
            }
            finally
            {
                root.Delete(recursive: true);
            }
        }
        return 0;
    }

    internal static void WriteProfile(TextWriter writer, int projects, int files, int round, string mode,
        string sdk, List<Sample> samples)
    {
        writer.WriteLine(JsonSerializer.Serialize(new { projects, files, round, mode, sdk, samples }));
        writer.Flush();
        foreach (var pair in samples.GroupBy(s => s.Scenario))
        {
            Sample a = pair.Single(s => s.Variant == "control");
            Sample b = pair.Single(s => s.Variant == "candidate");
            string cpu = a.BuildChildCpuMs != null && b.BuildChildCpuMs != null
                ? $"child CPU {a.BuildChildCpuMs:F1} -> {b.BuildChildCpuMs:F1} ms, "
                : "";
            Console.Error.WriteLine($"Round {round} {pair.Key} (control -> candidate): " +
                $"build {a.Build.CliWallMs:F1} -> {b.Build.CliWallMs:F1} ms, {cpu}" +
                $"app {a.RunWallMs:F1} -> {b.RunWallMs:F1} ms, tasks {a.Build.Tasks.Calls} -> {b.Build.Tasks.Calls}");
            ReportChanges("target", a.Build.TargetRows, b.Build.TargetRows);
            ReportChanges("task", a.Build.TaskRows, b.Build.TaskRows);
        }
    }

    private static void ReportChanges(string kind, List<MSBuildDiagnostics.Row> control, List<MSBuildDiagnostics.Row> candidate)
    {
        var changes = control.Select(r => new MSBuildDiagnostics.Row(r.Name, -r.Calls, -r.InclusiveMs))
            .Concat(candidate)
            .GroupBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .Select(g => new MSBuildDiagnostics.Row(g.Key, g.Sum(r => r.Calls), g.Sum(r => r.InclusiveMs)))
            .Where(r => r.InclusiveMs != 0 || r.Calls != 0)
            .OrderByDescending(r => Math.Abs(r.InclusiveMs))
            .ThenByDescending(r => Math.Abs(r.Calls))
            .Take(3);
        foreach (var change in changes)
        {
            Console.Error.WriteLine($"  {kind} {change.Name}: {change.InclusiveMs:+0;-0;0} ms inclusive, {change.Calls:+0;-0;0} calls");
        }
    }
}
