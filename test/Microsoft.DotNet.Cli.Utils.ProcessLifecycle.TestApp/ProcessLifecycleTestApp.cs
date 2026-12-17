// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.DotNet.Cli;
using Microsoft.DotNet.Cli.Commands.MSBuild;
using Microsoft.DotNet.Cli.Commands.Test;
using Microsoft.DotNet.Cli.Utils;

namespace Microsoft.DotNet.Cli.Utils.TestApp;

public static partial class ProcessLifecycleTestApp
{
    public static int Main(string[] args)
    {
        if (Environment.GetEnvironmentVariable("PROCESS_LIFECYCLE_TEST_FAKE_MSBUILD") == "1")
        {
            File.WriteAllText(Environment.GetEnvironmentVariable("TEST_MARKER_PATH")!, "ready");
            Thread.Sleep(Timeout.Infinite);
            return 0;
        }

        string childMode = args[0];
        string markerPath = args[1];

        if (childMode == "cooperative-app")
        {
            WaitForFile(markerPath + ".cancelled");
            return 3;
        }

        if (childMode == "lifecycle-reaper-parent")
        {
            using IDisposable lifecycle = ProcessLifecycle.Initialize();
            RunReaperParent(args, markerPath, childMode);
            return 0;
        }

        if (childMode is "reaper-parent" or "uncooperative-reaper-parent")
        {
            RunReaperParent(args, markerPath, childMode);
            return 0;
        }

        if (childMode == "signal-child")
        {
            RunSignalChild(markerPath);
            return 0;
        }

        if (childMode == "ignoring-signal-child")
        {
            RunIgnoringSignalChild(markerPath);
            return 0;
        }

        if (childMode == "ignoring-cancellation-child")
        {
            RunIgnoringCancellationChild(markerPath);
            return 0;
        }

        if (OperatingSystem.IsWindows())
        {
            // A private console prevents test signals from reaching MTP or other processes.
            if (!FreeConsole() || !AllocConsole())
            {
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            }

            new Thread(() =>
            {
                for (int signal = 1; ; signal++)
                {
                    WaitForFile(markerPath + $".signal-{signal}");
                    if (!GenerateConsoleCtrlEvent(0, 0))
                    {
                        throw new Win32Exception(Marshal.GetLastPInvokeError());
                    }
                }
            }) { IsBackground = true }.Start();
        }

        using IDisposable processLifecycle = ProcessLifecycle.Initialize();
        CancellationToken cancellationToken = ProcessLifecycle.CancellationToken;
        if (childMode is "mtp-lifecycle" or "mtp-sigterm-lifecycle")
        {
            using IDisposable cancellationTimeout =
                ProcessLifecycle.OverrideSoftCancellationTimeout(Timeout.InfiniteTimeSpan);
            using var ctrlC = new CtrlCCancellationManager(
                onFirstCtrlC: () => WriteMarker(markerPath, "signal-cancelled"),
                subscribeToConsole: false,
                cooperativeCancellationToken: cancellationToken,
                forcefulCancellationToken: ProcessLifecycle.ForcefulCancellationToken);
            using Process testApplication = CreateChildProcess(
                args,
                childMode == "mtp-sigterm-lifecycle"
                    ? "signal-child"
                    : "ignoring-cancellation-child");
            if (ctrlC.StartAndRegister(() =>
            {
                testApplication.Start();
                return testApplication;
            }) is null)
            {
                return ExitCode.TestSessionAborted;
            }

            WaitForMarker(markerPath, "grandchild-ready");
            File.WriteAllText(markerPath + ".pid", testApplication.Id.ToString());
            WriteMarker(markerPath, "ready");
            Thread.Sleep(Timeout.Infinite);
        }

        if (childMode == "msbuild-external")
        {
            var forwardingApp = new MSBuildForwardingApp([], args[6], CommandServices.CreateDefault());
            forwardingApp.EnvironmentVariable("TEST_MARKER_PATH", markerPath);
            forwardingApp.EnvironmentVariable("PROCESS_LIFECYCLE_TEST_FAKE_MSBUILD", "1");
            try
            {
                return forwardingApp.Execute(cancellationToken);
            }
            catch (OperationCanceledException) when (
                ProcessLifecycle.TryGetSignalExitCode(cancellationToken, out int exitCode))
            {
                return exitCode;
            }
        }

        using IDisposable softCancellationTimeout =
            childMode is "repeated" or "extended-grace"
                ? ProcessLifecycle.OverrideSoftCancellationTimeout(Timeout.InfiniteTimeSpan)
                : null!;
        using CancellationTokenRegistration registration =
            childMode is "cooperative" or "uncooperative" or "repeated" or "extended-grace"
            ? cancellationToken.Register(() => WriteMarker(markerPath, "signal-cancelled"))
            : default;
        // Cooperative cancellation tests must not race the automatic shutdown deadline on busy workers.
        using IDisposable? cooperativeTimeout = childMode == "cooperative"
            ? ProcessLifecycle.OverrideSoftCancellationTimeout(Timeout.InfiniteTimeSpan)
            : null;

        // Register before publishing readiness, and wait for the callback rather than the token's
        // wait handle, which is signaled before callbacks run.
        using ManualResetEventSlim forcefulCancelled = new();
        using CancellationTokenRegistration forcefulRegistration =
            childMode == "forceful-cooperative"
                ? ProcessLifecycle.ForcefulCancellationToken.Register(() =>
                {
                    try
                    {
                        WriteMarker(markerPath, "forceful-cancelled");
                    }
                    finally
                    {
                        forcefulCancelled.Set();
                    }
                })
                : default;

        if (childMode is not ("signal-owning-child" or "blocked-before-app-start"))
        {
            WriteMarker(markerPath, "ready");
        }

        if (childMode == "repeated")
        {
            Thread.Sleep(Timeout.Infinite);
        }

        if (childMode == "uncooperative")
        {
            Thread.Sleep(Timeout.Infinite);
        }

        if (childMode == "forceful-cooperative")
        {
            forcefulCancelled.Wait();
            return GetSignalExitCode(cancellationToken);
        }

        if (childMode == "extended-grace")
        {
            cancellationToken.WaitHandle.WaitOne();
            Thread.Sleep(TimeSpan.FromMilliseconds(750));
            WriteMarker(markerPath, "override-completed");
            return GetSignalExitCode(cancellationToken);
        }

        if (childMode == "blocked-before-app-start")
        {
            CommandLoggingContext.SetVerbose(true);
            Reporter.SetVerbose(new BlockingReporter(markerPath));
            using Process app = CreateChildProcess(args, "cooperative-app");
            return new Command(app).ExecuteSignalOwningChildProcess(cancellationToken).ExitCode;
        }

        if (childMode == "signal-owning-child")
        {
            using Process app = CreateChildProcess(args, "cooperative-app");
            using CancellationTokenRegistration appCancellation =
                cancellationToken.Register(() => File.WriteAllText(markerPath + ".cancelled", ""));
            var result = new Command(app).ExecuteSignalOwningChildProcess(
                cancellationToken,
                _ => WriteMarker(markerPath, "signal-owning-child-ready"));

            // Simulate CLI shutdown work that outlasts the automatic forceful deadline.
            Thread.Sleep(TimeSpan.FromMilliseconds(1500));
            WriteMarker(markerPath, result.HandledCooperativeSignal ? "shutdown-completed" : "signal-not-handled");
            return result.ExitCode;
        }

        cancellationToken.WaitHandle.WaitOne();
        WriteMarker(
            markerPath,
            ProcessLifecycle.IsSignalTerminationRequested ? "signal-cancelled" : "cancelled");
        return GetSignalExitCode(cancellationToken);
    }

    private static void WriteMarker(string path, string value)
    {
        using FileStream stream = new(path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
        using StreamWriter writer = new(stream);
        writer.Write(value);
        writer.Flush();
        using FileStream sentinel = new(path + "." + value, FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
    }

    private sealed class BlockingReporter(string markerPath) : IReporter
    {
        public void Write(string message)
        {
            WriteMarker(markerPath, "blocked-before-app-start");
            Thread.Sleep(Timeout.Infinite);
        }

        public void WriteLine(string message) => Write(message);

        public void WriteLine() => Write("");

        public void WriteLine(string format, params object?[] args) => Write(format);
    }

    private static void RunReaperParent(string[] args, string markerPath, string childMode)
    {
        using Process signalChild = CreateChildProcess(
            args,
            childMode is "reaper-parent" or "lifecycle-reaper-parent"
                ? "signal-child"
                : "ignoring-signal-child");
        using ProcessReaper reaper = ProcessReaper.Create(signalChild);

        signalChild.Start();
        reaper.NotifyProcessStarted();
        WaitForMarker(markerPath, "grandchild-ready");
        File.WriteAllText(markerPath, "reaper-ready");
        Thread.Sleep(Timeout.Infinite);
    }

    private static Process CreateChildProcess(string[] args, string childMode)
    {
        ProcessStartInfo startInfo = new(args[2])
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        startInfo.ArgumentList.Add("exec");
        startInfo.ArgumentList.Add("--runtimeconfig");
        startInfo.ArgumentList.Add(args[4]);
        startInfo.ArgumentList.Add("--depsfile");
        startInfo.ArgumentList.Add(args[5]);
        startInfo.ArgumentList.Add(args[3]);
        startInfo.ArgumentList.Add(childMode);
        startInfo.ArgumentList.Add(args[1]);
        startInfo.ArgumentList.Add(args[2]);
        startInfo.ArgumentList.Add(args[3]);
        startInfo.ArgumentList.Add(args[4]);
        startInfo.ArgumentList.Add(args[5]);

        return new Process { StartInfo = startInfo };
    }

    private static void RunIgnoringSignalChild(string markerPath)
    {
        using PosixSignalRegistration registration = PosixSignalRegistration.Create(
            PosixSignal.SIGTERM,
            context => context.Cancel = true);

        File.WriteAllText(markerPath, "grandchild-ready");
        Thread.Sleep(Timeout.Infinite);
    }

    private static void RunIgnoringCancellationChild(string markerPath)
    {
        Console.CancelKeyPress += (_, eventArgs) => eventArgs.Cancel = true;
        WriteMarker(markerPath, "grandchild-ready");
        Thread.Sleep(Timeout.Infinite);
    }

    private static void RunSignalChild(string markerPath)
    {
        using PosixSignalRegistration registration = PosixSignalRegistration.Create(
            PosixSignal.SIGTERM,
            context =>
            {
                context.Cancel = true;
                WriteMarker(markerPath, "forwarded");
                Environment.Exit(43);
            });

        WriteMarker(markerPath, "grandchild-ready");
        Thread.Sleep(Timeout.Infinite);
    }

    private static void WaitForMarker(string markerPath, string expectedValue)
    {
        if (!SpinWait.SpinUntil(
                () => ReadMarker(markerPath) == expectedValue,
                TimeSpan.FromSeconds(30)))
        {
            throw new TimeoutException($"Timed out waiting for marker '{expectedValue}'.");
        }
    }

    private static string? ReadMarker(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            using StreamReader reader = new(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
            return reader.ReadToEnd();
        }
        catch (IOException)
        {
            return null;
        }
    }

    private static void WaitForFile(string path)
    {
        if (!SpinWait.SpinUntil(() => File.Exists(path), TimeSpan.FromSeconds(30)))
        {
            throw new TimeoutException($"Timed out waiting for '{path}'.");
        }
    }

    private static int GetSignalExitCode(CancellationToken cancellationToken)
        => ProcessLifecycle.TryGetSignalExitCode(cancellationToken, out int exitCode)
            ? exitCode
            : 0;

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AllocConsole();

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool FreeConsole();

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GenerateConsoleCtrlEvent(uint ctrlEvent, uint processGroupId);
}
