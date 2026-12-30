// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Text.Json;
using IncrementalBuild;

const string Help = """
    FastBuild | experimental .NET build session
    Usage:
      dotnet fastbuild dev [app.csproj] [--watch] [--run] [--scan] [--packages | --common-output] [--parallel]
      dotnet fastbuild group <app.csproj> <new directory> <group count>
      dotnet fastbuild apps [--rounds N] [--baseline] [--packages] [--graph shared|component|constant]
      dotnet fastbuild paired <control-dotnet> <candidate-dotnet> [--projects N] [--files N] [--rounds N]
                              [--mode default|mt|graph|static-restore] [--first-only|--cold] [--diagnostics] [--profile <file.jsonl>]
      dotnet fastbuild measure --feedback [--baseline watch] [--projects N] [--files N] [--rounds N]
      dotnet fastbuild measure [--projects N] [--files N] [--groups N] [--rounds N] [--edit body|library|api|constant]
                               [--journal] [--hosted] [--common-output] [--parallel] [--check]
                               [--baseline default|mt|restore|fresh] [--profile <directory> [--collect <list>]]
      dotnet fastbuild report <results.csv> [more.csv ...]
      dotnet fastbuild <app.csproj> [--journal] [--hosted] [--packages | --common-output] [--parallel]

    dev builds immediately. Press Enter to rebuild or q to quit. --watch rebuilds on save.
    --run starts the app after a successful build. --scan forces content checks.
    --packages permits managed packages and reviewed SDK template dependencies with an immutable NuGet cache.
    --common-output changes the output layout. --parallel tries two independent compiler tasks.
    group creates a separate source tree and changes assembly identities. Review before adopting.
    The bare project form accepts build, profile and quit on stdin and emits JSON.
    Use a trusted, isolated, single-writer workspace. This is not a general replacement for MSBuild.
    """;

if (args is [] or ["--help"] or ["-h"])
{
    Console.WriteLine(Help);
    return 0;
}
if (args is ["measure", ..])
{
    return BenchmarkGuard.Run(() => Benchmark.Run(args[1..]));
}
if (args is ["paired", ..])
{
    return BenchmarkGuard.Run(() => PairedBuilds.Run(args[1..]));
}
if (args is ["apps", ..])
{
    return BenchmarkGuard.Run(() => AppMatrix.Run(args[1..]));
}
if (args is ["report", ..])
{
    return Comparison.Run(args[1..]);
}
if (args is ["group", string project, string destination, string count] && int.TryParse(count, out int groups))
{
    try
    {
        Console.WriteLine(GroupProjects.Migrate(Path.GetFullPath(project), Path.GetFullPath(destination), groups));
        return 0;
    }
    catch (Exception e) when (e is IOException or InvalidDataException or InvalidOperationException or
        ArgumentException or NotSupportedException or UnauthorizedAccessException or System.Xml.XmlException)
    {
        Console.Error.WriteLine(e.Message);
        return 1;
    }
}

bool dev = args[0] == "dev";
if (dev)
{
    args = args[1..];
    if (args.Length == 0 || args[0].StartsWith("--", StringComparison.Ordinal))
    {
        string[] candidates = Directory.GetFiles(Environment.CurrentDirectory, "*.csproj");
        if (candidates.Length != 1)
        {
            Console.Error.WriteLine("Specify an entry .csproj; the current directory must otherwise contain exactly one.");
            return 2;
        }
        args = [candidates[0], .. args];
    }
}
bool journal = dev ? OperatingSystem.IsLinux() && !args.Contains("--scan") : args.Contains("--journal");
bool hosted = dev || args.Contains("--hosted");
bool commonOutput = args.Contains("--common-output");
bool packages = args.Contains("--packages");
bool parallel = args.Contains("--parallel");
if (args.Skip(1).Any(a => a is not ("--common-output" or "--parallel") &&
    (dev ? a is not ("--watch" or "--run" or "--scan" or "--packages") : a is not ("--journal" or "--hosted" or "--packages"))) ||
    (parallel && !hosted) || (packages && commonOutput) ||
    !File.Exists(args[0]) || !args[0].EndsWith(".csproj", StringComparison.Ordinal))
{
    Console.Error.WriteLine(Help);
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
    if (dev)
    {
        return DeveloperLoop.Run(entry, args.Contains("--watch"), args.Contains("--run"), () => Build(false));
    }
    while (Console.ReadLine() is { } request && request != "quit")
    {
        if (request is not ("build" or "profile"))
        {
            Console.Error.WriteLine("Expected build, profile or quit.");
            return 2;
        }

        Console.WriteLine(JsonSerializer.Serialize(Build(request == "profile")));
    }
}
finally
{
    plan?.Dispose();
}

return 0;

BuildResult Build(bool profile)
{
    var watch = Stopwatch.StartNew();
    PhaseLog? log = profile ? new() : null;
    BuildResult result;
    try
    {
        result = plan?.Execute(log) ?? new("plan");
        if (result.Mode == "plan")
        {
            plan?.Dispose();
            plan = null;
            (plan, result) = BuildPlan.Create(entry, journal, hosted, commonOutput, parallel, packages, log);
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

    return result with
    {
        Journal = plan?.UsingJournal ?? false, Hosted = plan?.Hosted ?? false, Target = plan?.Target,
        Milliseconds = watch.Elapsed.TotalMilliseconds, Phases = log?.Phases
    };
}
