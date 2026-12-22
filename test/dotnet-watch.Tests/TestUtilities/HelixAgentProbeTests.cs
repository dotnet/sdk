// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#nullable disable

using System.Diagnostics;
using System.Runtime.Versioning;
using Microsoft.NET.TestFramework.Commands;

namespace Microsoft.DotNet.Watch.UnitTests;

/// <summary>
/// TEMPORARY investigation of https://github.com/dotnet/sdk/issues/40074: measures how Helix agents treat freshly built
/// executables. The probes only report measurements and never fail. Reports are uploaded as watch-agent-probe-*.txt.
/// </summary>
[TestClass]
public class HelixAgentProbeTests : DotNetWatchTestBase
{
    [TestMethod]
    [OSCondition(OperatingSystems.Windows)]
    [SupportedOSPlatform("windows")]
    public void FreshExecutableLaunchAndOverwrite()
    {
        var report = new StringBuilder();
        var dir = TestAssets.CreateTestDirectory().Path;

        report.AppendLine($"Machine: {Environment.MachineName}, OS: {Environment.OSVersion}, processors: {Environment.ProcessorCount}");
        report.AppendLine($"Elevated: {IsElevated()}");
        report.AppendLine(WatchDiagnostics.Capture("Agent profile", dir, lockedFile: null, probeLockedFile: false));

        report.AppendLine();
        report.AppendLine("Fresh executables: each is a copy of PING.EXE with random bytes appended, so its hash is new.");
        var random = new byte[4096];
        var startTimes = new List<long>();
        var blockedTimes = new List<long>();

        for (var i = 0; i < 30; i++)
        {
            var exe = Path.Combine(dir, $"fresh{i}.exe");
            File.Copy(Path.Combine(Environment.SystemDirectory, "PING.EXE"), exe);
            Random.Shared.NextBytes(random);
            using (var stream = new FileStream(exe, FileMode.Append))
            {
                stream.Write(random);
            }

            var stopwatch = Stopwatch.StartNew();
            using var process = Process.Start(new ProcessStartInfo(exe, "-n 1 127.0.0.1")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
            });
            var startMs = stopwatch.ElapsedMilliseconds;
            process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            var exitMs = stopwatch.ElapsedMilliseconds;

            var (blockedMs, owners) = MeasureOverwriteBlock(exe, Path.Combine(Environment.SystemDirectory, "PING.EXE"));
            startTimes.Add(startMs);
            blockedTimes.Add(blockedMs);
            report.AppendLine($"  #{i}: Process.Start {startMs} ms, exited at {exitMs} ms, overwrite blocked {blockedMs} ms after exit{(owners != null ? $", owners while blocked: {owners}" : "")}");
        }

        report.AppendLine($"Process.Start ms: max {startTimes.Max()}, median {Median(startTimes)}. Overwrite blocked ms: max {blockedTimes.Max()}, median {Median(blockedTimes)}, blocked count {blockedTimes.Count(t => t > 0)}/30.");
        Publish(report);
    }

    [TestMethod]
    [OSCondition(OperatingSystems.Windows)]
    [SupportedOSPlatform("windows")]
    public void KillDotnetRunDuringLaunchThenRebuild()
    {
        var report = new StringBuilder();
        report.AppendLine("Reproduces ChangeFileInAotProject_PriorNet11 (PublishAot): build, kill only 'dotnet run' at the given point, rebuild immediately.");

        var cases = new[] { "before-start", "before-start", "before-start", "before-start", "before-start", "after-start", "after-start" };
        for (var i = 0; i < cases.Length; i++)
        {
            try
            {
                RunKillAndRebuild(i, cases[i], report);
            }
            catch (Exception e)
            {
                report.AppendLine($"  #{i} {cases[i]}: probe error: {e}");
            }
        }

        Publish(report);
    }

    [SupportedOSPlatform("windows")]
    private void RunKillAndRebuild(int iteration, string killPoint, StringBuilder report)
    {
        var testAsset = TestAssets.CopyTestAsset("WatchHotReloadApp", identifier: $"{iteration}")
            .WithSource()
            .WithTargetFramework("net9.0")
            .WithProjectChanges(project => project.Root.Descendants()
                .First(e => e.Name.LocalName == "PropertyGroup")
                .Add(XElement.Parse("<PublishAot>True</PublishAot>")));

        var buildStopwatch = Stopwatch.StartNew();
        new DotnetBuildCommand(Logger, testAsset.Path).Execute().Should().Pass();
        var firstBuildMs = buildStopwatch.ElapsedMilliseconds;

        var exe = Path.Combine(testAsset.Path, "bin", "Debug", "net9.0", "WatchHotReloadApp.exe");
        var startInfo = new ProcessStartInfo(SdkTestContext.Current.ToolsetUnderTest.DotNetHostPath)
        {
            WorkingDirectory = testAsset.Path,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        startInfo.ArgumentList.Add("run");
        startInfo.ArgumentList.Add("--no-build");
        startInfo.Environment["DOTNET_CLI_CONTEXT_VERBOSE"] = "true";
        SdkTestContext.Current.AddTestEnvironmentVariables(startInfo.Environment);

        var stopwatch = Stopwatch.StartNew();
        long launchLineMs = -1, processIdLineMs = -1, startedLineMs = -1;
        var killNow = new ManualResetEventSlim();

        using var dotnetRun = new Process { StartInfo = startInfo };
        void OnLine(string line)
        {
            if (line == null)
            {
                return;
            }

            if (launchLineMs < 0 && line.StartsWith("> ", StringComparison.Ordinal) && line.TrimEnd().EndsWith("WatchHotReloadApp.exe", StringComparison.OrdinalIgnoreCase))
            {
                launchLineMs = stopwatch.ElapsedMilliseconds;
                if (killPoint == "before-start")
                {
                    killNow.Set();
                }
            }
            else if (processIdLineMs < 0 && launchLineMs >= 0 && line.StartsWith("Process ID:", StringComparison.Ordinal))
            {
                processIdLineMs = stopwatch.ElapsedMilliseconds;
            }
            else if (startedLineMs < 0 && line == "Started")
            {
                startedLineMs = stopwatch.ElapsedMilliseconds;
                if (killPoint == "after-start")
                {
                    killNow.Set();
                }
            }
        }

        dotnetRun.OutputDataReceived += (_, e) => OnLine(e.Data);
        dotnetRun.ErrorDataReceived += (_, e) => OnLine(e.Data);
        dotnetRun.Start();
        dotnetRun.BeginOutputReadLine();
        dotnetRun.BeginErrorReadLine();

        var signaled = killNow.Wait(TimeSpan.FromMinutes(2));
        var killMs = stopwatch.ElapsedMilliseconds;

        // Same as dotnet watch's forced termination on Windows: kill only 'dotnet run'.
        dotnetRun.Kill();
        dotnetRun.WaitForExit();
        var runExitMs = stopwatch.ElapsedMilliseconds;

        var orphans = Process.GetProcessesByName("WatchHotReloadApp")
            .Where(p => { try { return string.Equals(p.MainModule?.FileName, exe, StringComparison.OrdinalIgnoreCase); } catch { return true; } })
            .ToList();
        var orphanText = orphans.Count == 0 ? "none" : string.Join(", ", orphans.Select(p => p.Id));
        var ownersAfterKill = WatchDiagnostics.GetLockOwners(exe);

        // Touch the source so that the rebuild recompiles and copies the apphost, as after the edit in the original test.
        var programPath = Path.Combine(testAsset.Path, "Program.cs");
        File.AppendAllText(programPath, Environment.NewLine + "// probe edit" + Environment.NewLine);

        var rebuildStopwatch = Stopwatch.StartNew();
        var rebuild = new DotnetBuildCommand(Logger, testAsset.Path).Execute();
        var rebuildMs = rebuildStopwatch.ElapsedMilliseconds;
        var lockLines = rebuild.StdOut.Split('\n').Where(l => l.Contains("MSB3026") || l.Contains("MSB3027") || l.Contains("MSB3021")).ToList();
        var ownersAfterRebuild = WatchDiagnostics.GetLockOwners(exe);

        report.AppendLine($"  #{iteration} kill {killPoint}: first build {firstBuildMs} ms; '> exe' at {launchLineMs} ms; 'Process ID' at {processIdLineMs} ms (Process.Start took {(processIdLineMs >= 0 && launchLineMs >= 0 ? processIdLineMs - launchLineMs : -1)} ms); 'Started' at {startedLineMs} ms; kill at {killMs} ms{(signaled ? "" : " (kill point never reached)")}, dotnet run exited at {runExitMs} ms");
        report.AppendLine($"     app processes after kill: {orphanText}; lock owners after kill: {(ownersAfterKill.Length == 0 ? "<none>" : ownersAfterKill)}");
        report.AppendLine($"     rebuild exit {rebuild.ExitCode} in {rebuildMs} ms, copy retries {lockLines.Count}; lock owners after rebuild: {(ownersAfterRebuild.Length == 0 ? "<none>" : ownersAfterRebuild)}");
        foreach (var line in lockLines.Take(3))
        {
            report.AppendLine($"     {line.Trim()}");
        }

        if (lockLines.Count > 0)
        {
            report.AppendLine(WatchDiagnostics.Capture($"Rebuild hit a locked file in iteration {iteration}", testAsset.Path, exe, probeLockedFile: true));
        }

        foreach (var orphan in orphans)
        {
            try
            {
                orphan.Kill();
                orphan.WaitForExit();
            }
            catch
            {
            }

            orphan.Dispose();
        }
    }

    [SupportedOSPlatform("windows")]
    private static (long BlockedMs, string Owners) MeasureOverwriteBlock(string path, string source)
    {
        var stopwatch = Stopwatch.StartNew();
        string owners = null;
        while (true)
        {
            try
            {
                File.Copy(source, path, overwrite: true);
                return (stopwatch.ElapsedMilliseconds, owners);
            }
            catch (IOException)
            {
                owners ??= WatchDiagnostics.GetLockOwners(path);
                if (stopwatch.Elapsed > TimeSpan.FromMinutes(2))
                {
                    return (stopwatch.ElapsedMilliseconds, owners + " (still blocked after 2 minutes)");
                }

                Thread.Sleep(20);
            }
        }
    }

    [SupportedOSPlatform("windows")]
    private static bool IsElevated()
    {
        using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
        return new System.Security.Principal.WindowsPrincipal(identity).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
    }

    private static long Median(List<long> values)
    {
        var sorted = values.OrderBy(v => v).ToList();
        return sorted[sorted.Count / 2];
    }

    private void Publish(StringBuilder report, [System.Runtime.CompilerServices.CallerMemberName] string name = null)
    {
        Logger.WriteLine(report.ToString());

        if (Environment.GetEnvironmentVariable("HELIX_WORKITEM_UPLOAD_ROOT") is { Length: > 0 } uploadRoot)
        {
            File.WriteAllText(Path.Combine(uploadRoot, $"watch-agent-probe-{name}-{Environment.MachineName}.txt"), report.ToString());
        }
    }
}
