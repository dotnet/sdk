// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Text.Json;

namespace IncrementalBuild;

internal record Phase(string Name, string? Project, long Start, double Microseconds, long AllocatedBytes);

internal sealed class PhaseLog
{
    public List<Phase> Phases { get; } = [];
    private long _start = Stopwatch.GetTimestamp();
    private long _bytes = GC.GetTotalAllocatedBytes(precise: true);

    public void Mark(string name, string? project = null)
    {
        double elapsed = Stopwatch.GetElapsedTime(_start).TotalMicroseconds;
        long bytes = GC.GetTotalAllocatedBytes(precise: true);
        Phases.Add(new(name, project, _start, elapsed, bytes - _bytes));
        _bytes = GC.GetTotalAllocatedBytes(precise: true);
        _start = Stopwatch.GetTimestamp();
    }
}

internal static class Diagnostics
{
    internal const string TraceProfile = "dotnet-common,dotnet-sampled-thread-time";
    private static readonly string[] s_collectors =
        ["phases", "msbuild", "msbuild-trace", "trace", "counters", "heap", "stack", "perf", "strace", "ebpf"];
    private static readonly string[] s_compilerCollectors =
        ["compiler-trace", "compiler-counters", "compiler-heap", "compiler-stack", "compiler-perf"];

    public static int Collect(Workload app, List<string> switches, int rounds, string output, string[]? collectors)
    {
        string[] available = switches.Contains("--hosted") ? [.. s_collectors, .. s_compilerCollectors] : s_collectors;
        collectors ??= available;
        if (collectors.Except(available).Any() || collectors.Distinct().Count() != collectors.Length ||
            Path.Exists(output))
        {
            Console.Error.WriteLine($"Use a new output directory and distinct collectors from {string.Join(",", available)}.");
            return 2;
        }
        if (OperatingSystem.IsLinux())
        {
            Directory.CreateDirectory(output, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        else
        {
            Directory.CreateDirectory(output);
        }
        Environment.SetEnvironmentVariable("DOTNET_CLI_UI_LANGUAGE", "en-US");
        var status = new Dictionary<string, string>();
        foreach (string name in collectors)
        {
            BenchmarkGuard.CheckSpace();
            Console.Error.WriteLine($"Collecting {name}...");
            string directory = Directory.CreateDirectory(Path.Combine(output, name)).FullName;
            try
            {
                if (name == "msbuild")
                {
                    MSBuildDiagnostics.Collect(app, directory);
                }
                else if (name == "msbuild-trace")
                {
                    app.Edit(1);
                    app.Sdk("-mt");
                    app.Verify();
                    app.TraceSdk(Path.Combine(directory, "noop"));
                    app.Edit(2);
                    app.TraceSdk(Path.Combine(directory, "body"));
                    app.TraceSdk(Path.Combine(directory, "engine-noop"), inProcess: true);
                    app.Edit(3);
                    app.TraceSdk(Path.Combine(directory, "engine-body"), inProcess: true);
                }
                else
                {
                    ProfileSession(app, switches, rounds, directory, name);
                }
                status[name] = "collected";
            }
            catch (Exception e) when (e is IOException or InvalidDataException or System.ComponentModel.Win32Exception
                or InvalidOperationException or TimeoutException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"{name}: {e.Message}");
                File.WriteAllText(Path.Combine(directory, "error.log"), e.ToString());
                status[name] = "failed";
            }
            File.WriteAllText(Path.Combine(output, "manifest.json"), JsonSerializer.Serialize(new
            {
                app.OriginalProjects, app.Projects, app.MigrationMilliseconds, app.Files, app.SdkVersion, rounds, switches, collectors, status,
                Runtime = Environment.Version.ToString(), Environment.ProcessorCount,
                OS = Environment.OSVersion.ToString()
            }, new JsonSerializerOptions { WriteIndented = true }));
        }
        return status.Values.Contains("failed") ? 1 : 0;
    }

    private static void ProfileSession(Workload app, List<string> switches, int rounds, string directory, string name)
    {
        string tag = "lab" + Guid.NewGuid().ToString("N")[..12];
        using var server = name.StartsWith("compiler-", StringComparison.Ordinal) ? new ProfileCompiler(directory) : null;
        using var session = new Session(app, switches, name == "ebpf" ? tag : null, server?.Pipe);
        app.Edit(1);
        bool phases = name == "phases";
        List<object> events = [];
        using var rows = new StreamWriter(Path.Combine(directory, "requests.csv"));
        rows.WriteLine("round,case,driver_ms,compilers,copies");
        Request(-1, "planned", null);
        app.Verify();
        server?.Start();
        string probe = server == null ? name : name["compiler-".Length..];
        int target = server?.Id ?? session.Id;
        app.Edit(2);
        if (probe == "stack")
        {
            // Sample during the first edit. The snapshot can land after a short compile.
            var edit = Task.Run(() => Request(0, "compile", 1));
            try
            {
                string stacks = app.Run("dotnet-stack", "report", "-p", target.ToString());
                File.WriteAllText(Path.Combine(directory, "stacks.txt"), stacks);
                if (string.IsNullOrWhiteSpace(stacks))
                {
                    throw new InvalidDataException("Empty managed stack report.");
                }
            }
            finally
            {
                edit.GetAwaiter().GetResult();
            }
        }
        else
        {
            Request(0, "compile", 1);
        }
        app.Verify();

        if (probe == "heap")
        {
            CaptureHeap("warmup");
        }
        using var collector = probe is "phases" or "heap" or "stack" ? null : new Collector(probe, directory, target, tag);
        collector?.Attach();
        using var driver = Process.GetProcessById(session.Id);
        using var compiler = server == null ? null : Process.GetProcessById(server.Id);
        TimeSpan driverStart = driver.TotalProcessorTime;
        TimeSpan? compilerStart = compiler?.TotalProcessorTime;
        for (int i = 1; i <= rounds; i++)
        {
            BenchmarkGuard.CheckSpace();
            Request(i, "noop", 0);
            app.Edit(i + 100);
            Request(i, "compile", 1);
            app.Verify();
        }
        driver.Refresh();
        compiler?.Refresh();
        File.WriteAllText(Path.Combine(directory, "resources.json"), JsonSerializer.Serialize(new
        {
            DriverCpuMs = (driver.TotalProcessorTime - driverStart).TotalMilliseconds,
            DriverWorkingSetBytes = driver.WorkingSet64,
            CompilerCpuMs = (compiler?.TotalProcessorTime - compilerStart)?.TotalMilliseconds,
            CompilerWorkingSetBytes = compiler?.WorkingSet64
        }));
        if (probe == "heap")
        {
            CaptureHeap("final");
        }
        session.Dispose();
        server?.Shutdown(rounds + 1);
        collector?.Finish();
        if (phases)
        {
            File.WriteAllText(Path.Combine(directory, "timeline.json"), JsonSerializer.Serialize(new { traceEvents = events }));
        }

        void CaptureHeap(string stage)
        {
            string path = Path.Combine(directory, stage + ".gcdump");
            app.Run("dotnet-gcdump", "collect", "-p", target.ToString(), "-o", path);
            string report = app.Run("dotnet-gcdump", "report", path);
            File.WriteAllText(Path.Combine(directory, stage + ".txt"), report);
            if (new FileInfo(path).Length == 0 || string.IsNullOrWhiteSpace(report))
            {
                throw new InvalidDataException("Empty managed heap report.");
            }
        }

        void Request(int index, string mode, int? compilers)
        {
            long start = Stopwatch.GetTimestamp();
            var result = session.Request(mode, compilers, profile: phases);
            rows.WriteLine($"{index},{mode},{result.Milliseconds},{result.Compilers},{result.Copies}");
            if (!phases)
            {
                return;
            }
            double ts = start * (1e6 / Stopwatch.Frequency);
            events.Add(new { name = mode, ph = "X", pid = session.Id, tid = 1, ts,
                dur = Stopwatch.GetElapsedTime(start).TotalMicroseconds, args = new { index, compilers, result.Copies } });
            foreach (Phase phase in result.Phases!)
            {
                events.Add(new { name = phase.Name, ph = "X", pid = session.Id, tid = 2, ts = phase.Start * (1e6 / Stopwatch.Frequency),
                    dur = phase.Microseconds, args = new { index, phase.Project, phase.AllocatedBytes } });
            }
        }
    }
}

internal sealed class Collector(string name, string directory, int pid, string tag) : IDisposable
{
    private Process? _tool;
    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly StreamWriter _log = new(Path.Combine(directory, "tool.log")) { AutoFlush = true };

    public void Attach()
    {
        string id = pid.ToString();
        if (name == "ebpf" && File.ReadAllText($"/proc/{pid}/comm").TrimEnd() != tag)
        {
            throw new InvalidOperationException("Driver thread label not visible. Refusing unscoped tracing.");
        }
        string[] command = name switch
        {
            "trace" => ["dotnet-trace", "collect", "-p", id, "--profile", Diagnostics.TraceProfile, "-o", "process.nettrace"],
            "counters" => ["dotnet-counters", "collect", "-p", id, "--counters", "System.Runtime", "-o", "runtime.csv"],
            "strace" => ["strace", "-f", "-c", "-p", id, "-o", "syscalls.txt"],
            "perf" => ["perf", "stat", "-p", id, "-x,", "-e", "task-clock,context-switches,cpu-migrations,page-faults", "-o", "perf.csv"],
            "ebpf" => ["bpftrace", "-q", "-B", "none", "-p", id, "-e", Probes, tag],
            _ => throw new ArgumentException(name)
        };
        var start = new ProcessStartInfo(command[0])
        {
            WorkingDirectory = directory, RedirectStandardOutput = true, RedirectStandardError = true,
            Environment = { ["LC_ALL"] = "C" }
        };
        foreach (string arg in command.Skip(1))
        {
            start.ArgumentList.Add(arg);
        }
        _tool = Process.Start(start)!;
        _tool.OutputDataReceived += Log;
        _tool.ErrorDataReceived += Log;
        _tool.BeginOutputReadLine();
        _tool.BeginErrorReadLine();
        var wait = Stopwatch.StartNew();
        while (!_ready.Task.Wait(50))
        {
            if (_tool.HasExited || wait.Elapsed.TotalSeconds > 20)
            {
                throw new InvalidOperationException($"{name} did not attach; see {directory}/tool.log");
            }
            if (name == "perf" && Directory.EnumerateFiles($"/proc/{_tool.Id}/fd")
                .Any(path => new FileInfo(path).LinkTarget == "anon_inode:[perf_event]"))
            {
                break;
            }
        }
        if (name == "counters")
        {
            Thread.Sleep(1200); // Allow a first System.Runtime sample before the burst.
        }
    }

    private void Log(object sender, DataReceivedEventArgs e)
    {
        if (e.Data is not string line)
        {
            return;
        }
        lock (_log)
        {
            _log.WriteLine(line);
        }
        if (line.Contains("Output File") || line.Contains("Starting a counter session") ||
            line.Contains("attached") || line == "ready")
        {
            _ready.TrySetResult();
        }
    }

    public void Finish()
    {
        if (!_tool!.WaitForExit(30000))
        {
            throw new TimeoutException($"{name} did not exit.");
        }
        _tool.WaitForExit(); // Drain both redirected streams.
        bool hasData = name switch
        {
            "trace" => new FileInfo(Path.Combine(directory, "process.nettrace")).Length > 0,
            "counters" => File.ReadLines(Path.Combine(directory, "runtime.csv")).Skip(1).Any(),
            "strace" => File.ReadAllText(Path.Combine(directory, "syscalls.txt")).Contains("total"),
            "perf" => File.ReadLines(Path.Combine(directory, "perf.csv")).Any(l => l.Contains(",task-clock,") && char.IsDigit(l[0])),
            "ebpf" => File.ReadLines(Path.Combine(directory, "tool.log")).Any(l => l.StartsWith("@opens: ") &&
                long.TryParse(l.AsSpan(8), out long count) && count > 0),
            _ => false
        };
        if (_tool.ExitCode != 0 || !hasData)
        {
            throw new InvalidDataException($"{name} exited {_tool.ExitCode}; data present: {hasData}. See {directory}/tool.log");
        }
    }

    public void Dispose()
    {
        if (_tool != null)
        {
            if (!_tool.HasExited)
            {
                _tool.Kill();
            }
            _tool.WaitForExit();
            _tool.Dispose();
        }
        _log.Dispose();
    }

    // A random main-thread name works across PID namespaces. No paths or payloads.
    private const string Probes = """
        BEGIN { printf("ready\n"); }
        tracepoint:syscalls:sys_enter_openat /comm == str($1)/ { @opens = count(); }
        tracepoint:syscalls:sys_enter_rename* /comm == str($1)/ { @renames = count(); }
        tracepoint:syscalls:sys_enter_unlink* /comm == str($1)/ { @unlinks = count(); }
        tracepoint:syscalls:sys_enter_read /comm == str($1)/ { @reads = count(); }
        tracepoint:syscalls:sys_enter_write /comm == str($1)/ { @writes = count(); }
        """;
}
