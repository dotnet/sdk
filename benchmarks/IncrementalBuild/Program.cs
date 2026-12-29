// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Text.Json;
using IncrementalBuild;

if (args is ["measure", ..])
{
    return Benchmark.Run(args[1..]);
}

bool journal = args.Contains("--journal");
bool hosted = args.Contains("--hosted");
if (args.Length == 0 || args.Skip(1).Any(a => a is not ("--journal" or "--hosted")) ||
    !File.Exists(args[0]) || !args[0].EndsWith(".csproj", StringComparison.Ordinal))
{
    Console.Error.WriteLine("Usage: IncrementalBuild <entry.csproj> [--journal] [--hosted] (send build or quit on stdin)");
    return 2;
}

string entry = Path.GetFullPath(args[0]);
Environment.CurrentDirectory = Path.GetDirectoryName(entry)!;
BuildPlan? plan = null;
try
{
    while (Console.ReadLine() is { } request && request != "quit")
    {
        if (request != "build")
        {
            Console.Error.WriteLine("Expected build or quit.");
            return 2;
        }

        var watch = Stopwatch.StartNew();
        BuildResult result;
        try
        {
            result = plan?.Execute() ?? new("plan");
            if (result.Mode == "plan")
            {
                plan?.Dispose();
                plan = null;
                (plan, result) = BuildPlan.Create(entry, journal, hosted);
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
            Milliseconds = watch.Elapsed.TotalMilliseconds
        }));
    }
}
finally
{
    plan?.Dispose();
}

return 0;
