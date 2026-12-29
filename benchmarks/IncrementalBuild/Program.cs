// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Text.Json;
using IncrementalBuild;

if (args is ["measure", ..])
{
    return Benchmark.Run(args[1..]);
}
if (args is ["report", ..])
{
    return Comparison.Run(args[1..]);
}

bool journal = args.Contains("--journal");
bool hosted = args.Contains("--hosted");
bool commonOutput = args.Contains("--common-output");
if (args.Length == 0 || args.Skip(1).Any(a => a is not ("--journal" or "--hosted" or "--common-output")) ||
    !File.Exists(args[0]) || !args[0].EndsWith(".csproj", StringComparison.Ordinal))
{
    Console.Error.WriteLine("Usage: IncrementalBuild <entry.csproj> [--journal] [--hosted] [--common-output] (send build or quit on stdin)");
    return 2;
}

string entry = Path.GetFullPath(args[0]);
Environment.CurrentDirectory = Path.GetDirectoryName(entry)!;
if (OperatingSystem.IsLinux() && Environment.GetEnvironmentVariable("BUILD_LAB_THREAD") is string tag)
{
    File.WriteAllText("/proc/thread-self/comm", tag);
}
BuildPlan? plan = null;
try
{
    while (Console.ReadLine() is { } request && request != "quit")
    {
        if (request is not ("build" or "profile"))
        {
            Console.Error.WriteLine("Expected build or quit.");
            return 2;
        }

        var watch = Stopwatch.StartNew();
        PhaseLog? log = request == "profile" ? new() : null;
        BuildResult result;
        try
        {
            result = plan?.Execute(log) ?? new("plan");
            if (result.Mode == "plan")
            {
                plan?.Dispose();
                plan = null;
                (plan, result) = BuildPlan.Create(entry, journal, hosted, commonOutput, log);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Xml.XmlException)
        {
            Console.Error.WriteLine(e.Message);
            result = new("error", 1);
        }

        if (result.ExitCode != 0)
        {
            plan?.Dispose();
            plan = null;
        }

        Console.WriteLine(JsonSerializer.Serialize(result with
        {
            Journal = plan?.UsingJournal ?? false, Hosted = plan?.Hosted ?? false,
            Milliseconds = watch.Elapsed.TotalMilliseconds, Phases = log?.Phases
        }));
    }
}
finally
{
    plan?.Dispose();
}

return 0;
