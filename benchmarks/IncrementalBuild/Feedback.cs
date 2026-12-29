// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;

namespace IncrementalBuild;

internal static class Feedback
{
    public static int Measure(Workload app, int rounds, bool sdk)
    {
        if (!OperatingSystem.IsLinux())
        {
            Console.Error.WriteLine("The watch benchmark uses Linux signal handling.");
            return 2;
        }

        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = app.Root,
            RedirectStandardOutput = true,
            RedirectStandardInput = true
        };
        string[] arguments = sdk
            ? ["watch", "--project", app.Entry, "--no-hot-reload", "run"]
            : [typeof(Feedback).Assembly.Location, "dev", app.Entry, "--watch", "--run"];
        foreach (string arg in arguments)
        {
            start.ArgumentList.Add(arg);
        }
        start.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en-US";
        start.Environment["DOTNET_WATCH_SUPPRESS_EMOJIS"] = "1";
        start.Environment["DOTNET_USE_POLLING_FILE_WATCHER"] = "0";

        var times = new List<double>();
        long begin = Stopwatch.GetTimestamp();
        using var child = Process.Start(start)!;
        try
        {
            for (int i = -1; i <= rounds; i++)
            {
                if (i >= 0)
                {
                    // Let the previous console process exit and the watcher re-arm outside the timer.
                    Thread.Sleep(200);
                    begin = Stopwatch.GetTimestamp();
                    app.Edit(100 + i, atomic: true);
                }
                using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
                while (true)
                {
                    string line = child.StandardOutput.ReadLineAsync(timeout.Token).AsTask().GetAwaiter().GetResult()
                        ?? throw new EndOfStreamException("Watcher exited before the app answered.");
                    if (int.TryParse(line, out _))
                    {
                        if (line != app.Expected)
                        {
                            throw new InvalidDataException($"Expected {app.Expected}, got {line}.");
                        }
                        times.Add(Stopwatch.GetElapsedTime(begin).TotalMilliseconds);
                        break;
                    }
                    Console.Error.WriteLine(line);
                }
            }
        }
        finally
        {
            if (sdk && !child.HasExited)
            {
                // The CLI can launch dotnet-watch as a separate process. Stopping
                // only the wrapper leaves a watcher on the temporary workspace.
                child.Kill(entireProcessTree: true);
                child.WaitForExit();
            }
            else if (!child.HasExited)
            {
                using var signal = Process.Start("kill", $"-TERM {child.Id}")!;
                signal.WaitForExit();
                if (!child.WaitForExit(10000))
                {
                    child.Kill(entireProcessTree: true);
                    child.WaitForExit();
                    throw new TimeoutException("Watcher did not stop on SIGTERM.");
                }
            }
        }
        app.Parity();
        Console.WriteLine("projects,files,sdk,watcher,round,answer_ms");
        for (int i = 0; i < times.Count; i++)
        {
            Console.WriteLine($"{app.Projects},{app.Files},{app.SdkVersion},{(sdk ? "sdk" : "dev")},{i - 1},{times[i]:F3}");
        }
        double[] warm = [.. times.Skip(2).Order()];
        double median = (warm[(rounds - 1) / 2] + warm[rounds / 2]) / 2;
        Console.Error.WriteLine($"Save to answer: n={rounds} median={median:F2} ms p95={warm[(int)Math.Ceiling(rounds * .95) - 1]:F2} ms");
        return 0;
    }
}
