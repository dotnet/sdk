// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Globalization;
using System.Text.Json;

namespace IncrementalBuild;

internal static class Benchmark
{
    public static int Run(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        int projects = 18, files = 800, rounds = 25, groups = 0;
        string edit = "body";
        string? profile = null;
        string[]? collectors = null;
        bool check = false, feedback = false;
        List<string> switches = [];
        string? baseline = null;
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--projects" when i + 1 < args.Length && int.TryParse(args[i + 1], out projects): i++; break;
                case "--files" when i + 1 < args.Length && int.TryParse(args[i + 1], out files): i++; break;
                case "--rounds" when i + 1 < args.Length && int.TryParse(args[i + 1], out rounds): i++; break;
                case "--groups" when i + 1 < args.Length && int.TryParse(args[i + 1], out groups) && groups > 0: i++; break;
                case "--check": check = true; break;
                case "--feedback": feedback = true; break;
                case "--profile" when i + 1 < args.Length: profile = Path.GetFullPath(args[++i]); break;
                case "--collect" when i + 1 < args.Length: collectors = args[++i].Split(','); break;
                case "--edit" when i + 1 < args.Length && args[i + 1] is "body" or "library" or "api" or "constant":
                    edit = args[++i];
                    break;
                case "--hosted" or "--journal" or "--common-output" or "--parallel": switches.Add(args[i]); break;
                case "--baseline" when i + 1 < args.Length && args[i + 1] is "default" or "mt" or "restore" or "fresh" or "watch":
                    baseline = args[++i];
                    break;
                default:
                    Console.Error.WriteLine($"Invalid benchmark argument: {args[i]}");
                    return 2;
            }
        }
        bool commonOutput = switches.Contains("--common-output");
        if (rounds < 1 || files < 1 || (projects != 1 && (projects < 3 || projects - 2 > files)) ||
            (groups != 0 && groups >= projects - 2) || (check && projects == 1) ||
            (feedback && (check || profile != null || edit != "body" || groups != 0 || switches.Count > 0 ||
                baseline is not (null or "watch"))) || (!feedback && baseline == "watch") ||
            (switches.Contains("--parallel") && !switches.Contains("--hosted")) ||
            (baseline != null && (check || switches.Any(s => s != "--common-output"))) ||
            (profile == null && collectors != null) || (profile != null && (check || baseline != null || edit != "body")))
        {
            Console.Error.WriteLine("Choose positive counts, 1 or 3+ projects with a file per library, " +
                "fewer groups than libraries, and a multi-project session for --check. Baselines cannot use session options. " +
                "--parallel requires --hosted. --feedback measures default dev settings or --baseline watch. " +
                "--collect requires --profile; profiling requires a body-edit session without --check.");
            return 2;
        }

        Environment.SetEnvironmentVariable("DOTNET_ADD_GLOBAL_TOOLS_TO_PATH", "0");
        Environment.SetEnvironmentVariable("DOTNET_CLI_TELEMETRY_OPTOUT", "1");
        Environment.SetEnvironmentVariable("DOTNET_NOLOGO", "1");
        var root = Directory.CreateTempSubdirectory("build-lab-");
        try
        {
            var app = new Workload(root.FullName, projects, files, commonOutput, groups);
            if (feedback)
            {
                return Feedback.Measure(app, rounds, baseline == "watch");
            }
            if (profile != null)
            {
                return Diagnostics.Collect(app, switches, rounds, profile, collectors);
            }
            if (baseline != null)
            {
                if (baseline != "fresh")
                {
                    app.Sdk();
                }
                Measure(app, null, baseline, rounds, edit);
            }
            else
            {
                using var session = new Session(app, switches);
                if (check)
                {
                    Check(app, session);
                }
                else
                {
                    Measure(app, session, null, rounds, edit);
                }
            }
            return 0;
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    private static void Measure(Workload app, Session? session, string? baseline, int rounds, string edit)
    {
        Console.WriteLine(Comparison.CurrentHeader);
        string layout = app.CommonOutput ? "common" : "default";
        string variant = baseline ?? session!.Variant;
        string metadata = $"{app.Files},{layout},{variant},{rounds},{app.SdkVersion},{app.OriginalProjects},{app.MigrationMilliseconds:F3}";
        Dictionary<string, List<double>> samples = new() { ["noop"] = [], [edit] = [], ["through_run"] = [] };
        Record(-1, "initial", "planned", null);
        for (int i = 0; i <= rounds; i++)
        {
            Record(i, "noop", "noop", 0);
            switch (edit)
            {
                case "body": app.Edit(100 + i); break;
                case "library": app.EditLibrary(100 + i); break;
                case "api": app.Edit(1, extra: $"public static int Unused{i}() => 0;"); break;
                case "constant": app.Edit(1, constant: 100 + i); break;
            }
            Record(i, edit, "compile", edit is "body" or "library" ? 1 : app.Projects);
        }
        foreach (var (name, values) in samples)
        {
            values.Sort();
            double median = (values[(rounds - 1) / 2] + values[rounds / 2]) / 2;
            double p95 = values[(int)Math.Ceiling(.95 * rounds) - 1];
            Console.Error.WriteLine($"{name}: n={rounds} median={median:F2} ms p95={p95:F2} ms");
        }
        void Record(int index, string name, string mode, int? compilers)
        {
            BenchmarkGuard.CheckSpace();
            long start = Stopwatch.GetTimestamp();
            BuildResult? result = null;
            if (session != null)
            {
                result = session.Request(mode, compilers);
                if (name is "body" or "library" &&
                    result.Copies != Comparison.ExpectedCopies(name, app.Projects, app.CommonOutput))
                {
                    throw new InvalidDataException($"Unexpected deployment count: {result.Copies}.");
                }
            }
            else
            {
                app.Sdk(baseline switch
                {
                    "default" => ["--no-restore"],
                    "restore" => ["-mt"],
                    "fresh" when index == -1 => ["-mt"],
                    "mt" or "fresh" => ["-mt", "--no-restore"],
                    _ => throw new InvalidOperationException("Unknown CLI baseline.")
                });
            }
            double migration = index == -1 ? app.MigrationMilliseconds : 0;
            double elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds + migration;
            app.Verify();
            double throughRun = Stopwatch.GetElapsedTime(start).TotalMilliseconds + migration;
            // An interrupted or parity-failing series must not look complete to the report.
            if (index == rounds && name == edit)
            {
                BenchmarkGuard.CheckSpace();
                app.Parity();
            }
            Console.WriteLine($"{app.Projects},{index},{name},{elapsed:F3},{result?.Milliseconds},{result?.Compilers},{result?.Copies},{throughRun:F3},{metadata}");
            if (index > 0)
            {
                samples[name].Add(elapsed);
                if (name == edit)
                {
                    samples["through_run"].Add(throughRun);
                }
            }
        }
    }

    private static void Check(Workload app, Session session)
    {
        session.Request("planned");
        app.Verify();
        session.Request("noop", 0);
        DateTime stamp = File.GetLastWriteTimeUtc(app.Source);
        app.Edit(2);
        File.SetLastWriteTimeUtc(app.Source, stamp);
        session.Request("compile", 1);
        app.Verify();
        File.SetLastWriteTimeUtc(app.Source, DateTime.UtcNow);
        session.Request("noop", 0);
        const string extra = "public static int Unused() => 0;";
        app.Edit(2, extra: extra);
        session.Request("compile", app.Projects);
        app.Verify();
        app.Edit(2, 11, extra);
        session.Request("compile", app.Projects);
        app.Verify();
        app.Edit(3, 11, extra, atomic: true);
        session.Request("compile", 1);
        app.Verify();
        if (app.Projects >= 4 && session.Variant.EndsWith("-parallel", StringComparison.Ordinal))
        {
            string consumer = Directory.GetFiles(app.Root, "C0.cs", SearchOption.AllDirectories).Single();
            string original = File.ReadAllText(consumer);
            File.WriteAllText(consumer, "#error broken consumer");
            app.Edit(3, 12, extra);
            var failure = session.Request("compile", app.Projects - 1, success: false);
            if (failure.Copies != (app.CommonOutput ? 2 : 2 * app.Projects))
            {
                throw new InvalidDataException("Failed consumer batch deployed outputs.");
            }
            File.WriteAllText(consumer, original);
            session.Request("planned");
            app.Verify();
        }
        app.Parity();
        File.Delete(Path.Combine(app.Output, "Shared.dll"));
        session.Request("planned");
        app.Verify();
        File.WriteAllText(app.Source, "not valid C#");
        session.Request("compile", 1, success: false);
        app.Edit(3);
        session.Request("planned");
        app.Verify();
        string added = Path.Combine(Path.GetDirectoryName(app.Entry)!, "New File.cs");
        File.WriteAllText(added, "class Added {}");
        session.Request("planned");
        File.WriteAllText(added, "class Modified {}");
        session.Request("compile", 1);
        app.Edit(4);
        session.Request("compile", 1);
        app.Verify();
        File.Delete(added);
        session.Request("planned");
        File.WriteAllText(app.Entry, File.ReadAllText(app.Entry).Replace("<PropertyGroup>", "<PropertyGroup><Optimize>true</Optimize>"));
        session.Request("planned");
        app.Edit(5);
        session.Request("compile", 1);
        app.Verify();
        app.Parity();
        string nested = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(app.Entry)!, "Subfolder")).FullName;
        File.WriteAllText(Path.Combine(nested, "Other.cs"), "public class Other {}");
        session.Request("planned");
        File.WriteAllText(Path.Combine(nested, "Other.cs"), "public class SomethingElse {}");
        session.Request("compile", 1);
        app.Verify();
        if (app.CommonOutput)
        {
            File.WriteAllText(Path.ChangeExtension(app.Entry, ".csproj.user"), "<Project />");
            session.Request("unsupported", success: false);
            Console.Error.WriteLine("Common output correctness scenarios passed.");
            return;
        }
        EligibilityChecks.Run(app, session);
        EligibilityChecks.CheckCentralVersions(app);
        string props = Path.Combine(app.Root, "Directory.Build.props");
        File.WriteAllText(props, "<Project><PropertyGroup><Optimize>false</Optimize></PropertyGroup></Project>");
        session.Request("planned");
        app.Edit(6);
        session.Request("compile", 1);
        app.Verify();
        File.WriteAllText(props, "<Project><Target Name=\"CustomProps\" AfterTargets=\"Build\" /></Project>");
        session.Request("fallback");
        File.Delete(props);
        File.WriteAllText(app.Entry, File.ReadAllText(app.Entry).Replace("</Project>", """
            <Target Name="Custom" AfterTargets="Build"><WriteLinesToFile File="executed.txt" Lines="executed" /></Target></Project>
            """));
        session.Request("fallback");
        session.Request("fallback");
        if (!File.ReadAllLines(Path.Combine(Path.GetDirectoryName(app.Entry)!, "executed.txt")).SequenceEqual(["executed", "executed"]))
        {
            throw new InvalidDataException("Custom target did not run twice.");
        }
        Console.Error.WriteLine("Correctness scenarios passed.");
    }
}

internal sealed class Session(Workload app, List<string> switches, string? threadTag = null, string? compilerPipe = null) : IDisposable
{
    private Process? _process;
    public int Id => (_process ?? throw new InvalidOperationException("Start the session first.")).Id;
    public string Variant => (switches.Contains("--journal") ? "journal" : "scan") +
        (switches.Contains("--hosted") ? "-hosted" : "-external") + (switches.Contains("--parallel") ? "-parallel" : "");

    public BuildResult Request(string mode, int? compilers = null, bool success = true, bool profile = false)
    {
        if (_process == null)
        {
            var start = new ProcessStartInfo("dotnet")
            {
                WorkingDirectory = app.Root,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                ArgumentList = { typeof(Session).Assembly.Location, app.Entry }
            };
            foreach (string option in switches)
            {
                start.ArgumentList.Add(option);
            }
            if (threadTag != null)
            {
                start.Environment["BUILD_LAB_THREAD"] = threadTag;
            }
            if (compilerPipe != null)
            {
                start.Environment["BUILD_LAB_COMPILER_PIPE"] = compilerPipe;
            }
            _process = Process.Start(start)!;
        }
        _process.StandardInput.WriteLine(profile ? "profile" : "build");
        _process.StandardInput.Flush();
        string line = _process.StandardOutput.ReadLine() ?? throw new EndOfStreamException("Build session terminated.");
        var result = JsonSerializer.Deserialize<BuildResult>(line) ?? throw new InvalidDataException(line);
        if (result.Mode != mode || (result.ExitCode == 0) != success ||
            (compilers != null && result.Compilers != compilers) ||
            (success && mode == "compile" && app.CommonOutput && result.Copies != 2 * result.Compilers) ||
            (success && mode is not "fallback" &&
                (switches.Contains("--journal") != result.Journal || switches.Contains("--hosted") != result.Hosted)))
        {
            throw new InvalidDataException($"Expected {mode} with {compilers} compilers, success={success}. Got {line}");
        }
        return result;
    }

    public void Dispose()
    {
        if (_process != null)
        {
            using var process = _process;
            _process = null;
            process.StandardInput.Close();
            if (!process.WaitForExit(15000))
            {
                process.Kill();
                throw new TimeoutException("Build session did not stop.");
            }
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException($"Session exited {process.ExitCode}.");
            }
        }
    }
}
