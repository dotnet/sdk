// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;

namespace IncrementalBuild;

internal static class PairedBuilds
{
    public static int Run(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        int projects = 18, files = 800, rounds = 6;
        bool firstOnly = false, diagnostics = false, cold = false;
        string mode = "mt";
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
        if (cold)
        {
            Environment.SetEnvironmentVariable("MSBUILDUSESERVER", "0");
        }
        Console.WriteLine("projects,files,round,order,variant,mode,case,build_ms,through_run_ms,artifacts,sdk,engine_sha256,evaluations,requests,targets,tasks,csc");
        for (int round = 1; round <= rounds; round++)
        {
            DirectoryInfo root = Directory.CreateTempSubdirectory("paired-build-");
            try
            {
                var rows = new List<string>();
                Dictionary<string, string>? original = null, edited = null;
                string? version = null;
                for (int order = 1; order <= 2; order++)
                {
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
                    if (cold)
                    {
                        string pipe = "build-lab-" + Guid.NewGuid().ToString("N");
                        options = [.. options, "-nr:false", $"-p:SharedCompilationId={pipe}"];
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
                        app = Create();
                        app.Run(host, "restore", app.Entry, "--tl:off", "-v:q");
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
                        long start = Stopwatch.GetTimestamp();
                        string output = app.Sdk(build);
                        double elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                        app.Verify();
                        double throughRun = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                        var artifacts = app.Artifacts();
                        var expected = scenario == "body" ? (edited ??= artifacts) : (original ??= artifacts);
                        if (artifacts.Count == 0 || artifacts.Count != expected.Count ||
                            artifacts.Any(pair => expected.GetValueOrDefault(pair.Key) != pair.Value))
                        {
                            var diff = artifacts.Keys.Union(expected.Keys)
                                .Where(path => artifacts.GetValueOrDefault(path) != expected.GetValueOrDefault(path));
                            throw new InvalidDataException($"Output mismatch: round {round}, {variant}, {scenario}: {string.Join(", ", diff)}");
                        }
                        var p = diagnostics ? MSBuildDiagnostics.Parse(app, scenario, output, elapsed, compilers) : null;
                        rows.Add($"{projects},{files},{round},{order},{variant},{mode},{scenario},{elapsed:F3},{throughRun:F3}," +
                            $"{artifacts.Count},{version},{hash},{p?.ProjectEvaluations.Calls},{p?.Projects.Calls}," +
                            $"{p?.Targets.Calls},{p?.Tasks.Calls},{p?.Csc.Calls}");
                    }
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
}
