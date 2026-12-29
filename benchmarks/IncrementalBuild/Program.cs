// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Text.Json;
using IncrementalBuild;

bool journal = args is [_, "--journal"];
if ((!journal && args.Length != 1) || !File.Exists(args[0]) || !args[0].EndsWith(".csproj", StringComparison.Ordinal))
{
    Console.Error.WriteLine("Usage: IncrementalBuild <entry.csproj> [--journal] (send build or quit on stdin)");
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
                (plan, result) = BuildPlan.Create(entry, journal);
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

        Console.WriteLine(JsonSerializer.Serialize(new
        {
            result.Mode, result.ExitCode, result.Compilers, result.Copies, Journal = plan?.UsingJournal ?? false,
            Milliseconds = watch.Elapsed.TotalMilliseconds
        }));
    }
}
finally
{
    plan?.Dispose();
}

return 0;
