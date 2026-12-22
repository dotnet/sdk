// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;

namespace Microsoft.DotNet.Watch.UnitTests;

[TestClass]
public class AwaitableProcessTests : SdkTest
{
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task WaitsForOutputDeliveredAfterProcessExit(bool standardError)
    {
        string marker = standardError ? $"missing-{Guid.NewGuid():N}.dll" : "Microsoft.NETCore.App";
        var startInfo = CreateStartInfo();
        if (standardError)
        {
            startInfo.ArgumentList.Add("exec");
            startInfo.ArgumentList.Add(Path.Combine(Path.GetTempPath(), marker));
        }
        else
        {
            startInfo.ArgumentList.Add("--list-runtimes");
        }

        var outputBlocked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var releaseOutput = new ManualResetEventSlim();
        var logger = new DebugTestOutputLogger(Log);
        int blocked = 0;
        logger.OnMessage += message =>
        {
            if (message.Contains(marker, StringComparison.Ordinal) && Interlocked.Exchange(ref blocked, 1) == 0)
            {
                outputBlocked.SetResult();
                releaseOutput.Wait(TimeSpan.FromSeconds(30), CancellationToken.None);
            }
        };

        await using var process = new AwaitableProcess(startInfo, logger);
        try
        {
            await outputBlocked.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.CancellationToken);
            Assert.IsTrue(process.Process.WaitForExit(30_000));
            await process.WaitForProcessExitAsync();

            var output = process.GetOutputLineAsync(line => line.Contains(marker, StringComparison.Ordinal));
            Assert.IsFalse(output.IsCompleted, "Process exit must not complete output reads before the stream callbacks finish.");

            releaseOutput.Set();
            var line = await output.WaitAsync(TimeSpan.FromSeconds(30), TestContext.CancellationToken);
            Assert.IsNotNull(line);
            line.Should().Contain(marker);
        }
        finally
        {
            releaseOutput.Set();
        }
    }

    [TestMethod]
    public async Task DrainsBufferedOutputWithoutAddingEndOfStreamLines()
    {
        var startInfo = CreateStartInfo();
        startInfo.ArgumentList.Add("--list-runtimes");
        await using var process = new AwaitableProcess(startInfo, new DebugTestOutputLogger(Log));

        Assert.IsTrue(process.Process.WaitForExit(30_000));
        await process.WaitForProcessExitAsync();

        var lines = new List<string>();
        while (await process.GetOutputLineAsync(_ => true) is { } line)
        {
            lines.Add(line);
        }

        lines.Should().NotBeEmpty().And.NotContain(string.Empty);
        lines.Should().Contain(line => line.StartsWith("Microsoft.NETCore.App ", StringComparison.Ordinal));
        Assert.IsNull(await process.GetOutputLineAsync(_ => true));
    }

    [TestMethod]
    public void RecognizesLockedFileInCopyFailure()
    {
        // Line from https://github.com/dotnet/sdk/issues/40074, where the rebuild after a restart failed.
        const string line = """dotnet watch ❌ C:\sdk\Microsoft.Common.CurrentVersion.targets(5490,5): warning MSB3026: Could not copy "C:\t\App\obj\Debug\net9.0\apphost.exe" to "bin\Debug\net9.0\App.exe". Beginning retry 1 in 1000ms. The process cannot access the file 'C:\t\App\bin\Debug\net9.0\App.exe' because it is being used by another process. The file is locked by: "System (4)" [C:\t\App\App.csproj]""";

        Assert.AreEqual(@"C:\t\App\bin\Debug\net9.0\App.exe", WatchDiagnostics.TryGetLockedFilePath(line));
        Assert.IsNull(WatchDiagnostics.TryGetLockedFilePath("dotnet watch 🔨 Build succeeded"));

        Assert.IsTrue(WatchDiagnostics.IsForcedTermination("dotnet watch ⌚ [WatchHotReloadApp (net9.0)] Terminating process 2776 (Kill)."));
        Assert.IsFalse(WatchDiagnostics.IsForcedTermination("dotnet watch ⌚ [WatchHotReloadApp (net9.0)] Terminating process 2776 (Ctrl+Break)."));
    }

    [TestMethod]
    [OSCondition(OperatingSystems.Windows)]
    public async Task DiagnosticsReportProcessesHoldingLockedFile()
    {
        var dir = TestAssetsManager.CreateTestDirectory().Path;
        var exe = Path.Combine(dir, "LockedApp.exe");
        File.Copy(Path.Combine(Environment.SystemDirectory, "PING.EXE"), exe);

        using var process = Process.Start(new ProcessStartInfo(exe, "-n 600 127.0.0.1")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
        })!;

        try
        {
            var report = await Task.Run(() => WatchDiagnostics.Capture("test", dir, exe, probeLockedFile: true), TestContext.CancellationToken);
            Log.WriteLine(report);

            report.Should().Contain($"PID {process.Id}, parent {Environment.ProcessId},");
            report.Should().Contain("Restart Manager lock owners: ");
            report.Should().Contain($"({process.Id})");
            report.Should().Contain("Locked file is still not writable");
            report.Should().Contain("Microsoft Defender:");
        }
        finally
        {
            process.Kill();
            await process.WaitForExitAsync(CancellationToken.None);
        }
    }

    private static ProcessStartInfo CreateStartInfo() => new()
    {
        FileName = SdkTestContext.Current.ToolsetUnderTest.DotNetHostPath,
        UseShellExecute = false,
    };
}
