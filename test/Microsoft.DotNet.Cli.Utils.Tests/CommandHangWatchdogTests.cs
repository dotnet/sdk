// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.DotNet.Cli.Utils.TestApp;

namespace Microsoft.DotNet.Cli.Utils.Tests;

// Covers the TestCommand hang watchdog added for https://github.com/dotnet/sdk/issues/57241.
[TestClass]
public class CommandHangWatchdogTests : SdkTest
{
    private static readonly TimeSpan s_waitTimeout = TimeSpan.FromSeconds(30);

    [TestMethod]
    public void CommandThatDoesNotExitIsKilledAndFailsWithDiagnostics()
    {
        var testDirectory = TestAssetsManager.CreateTestDirectory();
        int? childProcessId = null;

        // The helper never exits in this mode, so the watchdog always fires; the short limit only bounds test time.
        // The report goes to the default location, so on Helix this also proves it is uploaded with the work item.
        TestCommand command = new RunExeCommand(
            Log,
            SdkTestContext.Current.ToolsetUnderTest.DotNetHostPath,
            "exec",
            typeof(ProcessLifecycleTestApp).Assembly.Location)
        {
            CommandTimeout = TimeSpan.FromSeconds(2),
            CollectHangDump = false,
            ProcessStartedHandler = process => childProcessId = process.Id,
        }
        .WithEnvironmentVariable("PROCESS_LIFECYCLE_TEST_FAKE_MSBUILD", "1")
        .WithEnvironmentVariable("TEST_MARKER_PATH", Path.Combine(testDirectory.Path, "marker"));

        TimeoutException exception = Assert.ThrowsExactly<TimeoutException>(() => command.Execute());

        exception.Message.Should().Contain("did not exit within 00:00:02 and was terminated");
        childProcessId.Should().NotBeNull();
        HasProcessExited(childProcessId!.Value).Should().BeTrue("the watchdog kills the command's process");

        string reportPath = exception.Message.Substring(exception.Message.IndexOf("Hang diagnostics: ", StringComparison.Ordinal) + "Hang diagnostics: ".Length);
        string expectedDirectory = Environment.GetEnvironmentVariable("HELIX_WORKITEM_UPLOAD_ROOT")
            ?? Path.Combine(Path.GetTempPath(), "dotnet-sdk-test-command-hangs");
        Path.GetDirectoryName(reportPath).Should().Be(Path.TrimEndingDirectorySeparator(expectedDirectory));
        string report = File.ReadAllText(reportPath);
        report.Should().Contain($"Child process ID: {childProcessId}");
        report.Should().Contain("Child state: running");
        report.Should().Contain("Termination: ");
    }

    [TestMethod]
    public void TimeoutWritesDumpOfManagedChild()
    {
        var testDirectory = TestAssetsManager.CreateTestDirectory();
        string markerPath = Path.Combine(testDirectory.Path, "marker");
        string diagnosticsDirectory = Path.Combine(testDirectory.Path, "diagnostics");

        ProcessStartInfo startInfo = new(SdkTestContext.Current.ToolsetUnderTest.DotNetHostPath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        startInfo.ArgumentList.Add("exec");
        startInfo.ArgumentList.Add(typeof(ProcessLifecycleTestApp).Assembly.Location);
        var testEnvironment = new Dictionary<string, string?>();
        SdkTestContext.Current.AddTestEnvironmentVariables(testEnvironment);
        foreach ((string name, string? value) in testEnvironment)
        {
            startInfo.Environment[name] = value;
        }

        startInfo.Environment["PROCESS_LIFECYCLE_TEST_FAKE_MSBUILD"] = "1";
        startInfo.Environment["TEST_MARKER_PATH"] = markerPath;

        using Process child = Process.Start(startInfo)!;
        try
        {
            // The marker is written once the runtime, and so its diagnostics server, is up.
            SpinWait.SpinUntil(() => File.Exists(markerPath), s_waitTimeout)
                .Should().BeTrue("the helper process should start");

            using var watchdog = new CommandHangWatchdog("helper", Timeout.InfiniteTimeSpan, diagnosticsDirectory, collectDump: true, Log);
            watchdog.OnProcessStarted(child);
            watchdog.TriggerTimeout();

            string report = File.ReadAllText(watchdog.ReportPath!);
            string dumpLine = report.Split('\n').Single(line => line.StartsWith("Child dump: ", StringComparison.Ordinal)).Trim();
            string dumpPath = dumpLine.Substring("Child dump: ".Length);
            dumpPath.Should().StartWith(diagnosticsDirectory, $"the dump should be written; report:{Environment.NewLine}{report}");
            new FileInfo(dumpPath).Length.Should().BeGreaterThan(0);

            child.WaitForExit(s_waitTimeout).Should().BeTrue("the watchdog kills the process after dumping it");
        }
        finally
        {
            if (!child.HasExited)
            {
                child.Kill(entireProcessTree: true);
                child.WaitForExit(s_waitTimeout);
            }

            // Dumps are large; don't leave them in the test directory.
            foreach (string dump in Directory.Exists(diagnosticsDirectory) ? Directory.GetFiles(diagnosticsDirectory, "*.dmp") : [])
            {
                File.Delete(dump);
            }
        }
    }

    [TestMethod]
    [OSCondition(ConditionMode.Exclude, OperatingSystems.Windows)]
    public void ChildThatExitedWithoutBeingReapedIsReportedAsUnobservedExit()
    {
        // The runtime reaps only the children it started, so a child spawned natively stays a zombie after it
        // exits, which is the state the watchdog must recognize when the test host misses a child's exit.
        int pid = NativeSpawn.Start("/bin/sh", "-c", "exit 0");
        try
        {
            string state = string.Empty;
            SpinWait.SpinUntil(
                () => (state = CommandHangWatchdog.DescribeChildState(pid)).Contains("EXITED BUT NOT REAPED"),
                s_waitTimeout);

            state.Should().StartWith("EXITED BUT NOT REAPED (zombie)");
        }
        finally
        {
            NativeSpawn.Reap(pid);
        }

        CommandHangWatchdog.DescribeChildState(pid).Should().Be("already reaped, or not a child of the test host");
    }

    private static bool HasProcessExited(int processId)
    {
        try
        {
            using Process process = Process.GetProcessById(processId);
            return process.HasExited;
        }
        catch (ArgumentException)
        {
            return true;
        }
    }

    private static class NativeSpawn
    {
        public static int Start(string path, params string[] arguments)
        {
            string[] argv = [path, .. arguments];
            IntPtr[] argvPointers = new IntPtr[argv.Length + 1];
            try
            {
                for (int i = 0; i < argv.Length; i++)
                {
                    argvPointers[i] = Marshal.StringToHGlobalAnsi(argv[i]);
                }

                IntPtr[] environment = [IntPtr.Zero];
                int result = OperatingSystem.IsMacOS()
                    ? PosixSpawnMac(out int pid, path, IntPtr.Zero, IntPtr.Zero, argvPointers, environment)
                    : PosixSpawnLinux(out pid, path, IntPtr.Zero, IntPtr.Zero, argvPointers, environment);
                result.Should().Be(0, "posix_spawn should start the child");
                return pid;
            }
            finally
            {
                foreach (IntPtr pointer in argvPointers)
                {
                    Marshal.FreeHGlobal(pointer);
                }
            }
        }

        public static void Reap(int pid)
        {
            int result = OperatingSystem.IsMacOS() ? WaitPidMac(pid, out _, 0) : WaitPidLinux(pid, out _, 0);
            result.Should().Be(pid);
        }

        [DllImport("libc", EntryPoint = "posix_spawn")]
        private static extern int PosixSpawnLinux(out int pid, string path, IntPtr fileActions, IntPtr attributes, IntPtr[] argv, IntPtr[] envp);

        [DllImport("libSystem.dylib", EntryPoint = "posix_spawn")]
        private static extern int PosixSpawnMac(out int pid, string path, IntPtr fileActions, IntPtr attributes, IntPtr[] argv, IntPtr[] envp);

        [DllImport("libc", EntryPoint = "waitpid", SetLastError = true)]
        private static extern int WaitPidLinux(int pid, out int status, int options);

        [DllImport("libSystem.dylib", EntryPoint = "waitpid", SetLastError = true)]
        private static extern int WaitPidMac(int pid, out int status, int options);
    }
}
