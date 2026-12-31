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

        ProcessLifecycleTestMode childMode = Enum.Parse<ProcessLifecycleTestMode>(args[0]);
        string markerPath = args[1];

        if (childMode == ProcessLifecycleTestMode.CooperativeApp)
        {
            WaitForFile(markerPath + ".cancelled");
            return 3;
        }

        if (childMode == ProcessLifecycleTestMode.LifecycleReaperParent)
        {
            using IDisposable lifecycle = ProcessLifecycle.Initialize();
            RunReaperParent(args, markerPath, childMode);
            return 0;
        }

        if (childMode == ProcessLifecycleTestMode.LifecycleCommandParent)
        {
            using IDisposable lifecycle = ProcessLifecycle.Initialize();
            return RunCommandParent(args, markerPath);
        }

        if (childMode == ProcessLifecycleTestMode.ForcefullyKilledCommandParent)
        {
            using IDisposable lifecycle = ProcessLifecycle.Initialize();
            return RunForcefullyKilledCommandParent(args, markerPath);
        }

        if (childMode == ProcessLifecycleTestMode.ReturnsDuringSignalExit)
        {
            using IDisposable lifecycle = ProcessLifecycle.Initialize();
            return ReturnDuringSignalExit(markerPath);
        }

        if (childMode is ProcessLifecycleTestMode.ReaperParent or ProcessLifecycleTestMode.UncooperativeReaperParent)
        {
            RunReaperParent(args, markerPath, childMode);
            return 0;
        }

        if (childMode is ProcessLifecycleTestMode.SignalChild or ProcessLifecycleTestMode.DelayedSignalChild)
        {
            // A delay longer than Command's termination polling interval exposes any premature kill.
            RunSignalChild(
                markerPath,
                childMode == ProcessLifecycleTestMode.DelayedSignalChild ? TimeSpan.FromMilliseconds(250) : TimeSpan.Zero);
            return 0;
        }

        if (childMode == ProcessLifecycleTestMode.IgnoringSignalChild)
        {
            RunIgnoringSignalChild(markerPath);
            return 0;
        }

        if (childMode == ProcessLifecycleTestMode.IgnoringCancellationChild)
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

        if (childMode == ProcessLifecycleTestMode.ReturnsAfterForcefulTimeout)
        {
            return ReturnAfterForcefulTimeout(markerPath);
        }

        using IDisposable processLifecycle = ProcessLifecycle.Initialize();
        CancellationToken cancellationToken = ProcessLifecycle.CancellationToken;
        if (childMode is ProcessLifecycleTestMode.MtpLifecycle or ProcessLifecycleTestMode.MtpSigTermLifecycle)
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
                childMode == ProcessLifecycleTestMode.MtpSigTermLifecycle
                    ? ProcessLifecycleTestMode.SignalChild
                    : ProcessLifecycleTestMode.IgnoringCancellationChild);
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

        if (childMode == ProcessLifecycleTestMode.MSBuildExternal)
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

        using CancellationTokenRegistration registration =
            childMode is ProcessLifecycleTestMode.Uncooperative or ProcessLifecycleTestMode.Repeated
                ? cancellationToken.Register(() => WriteMarker(markerPath, "signal-cancelled"))
                : default;
        // Cooperative cancellation tests must not race the automatic shutdown deadline on busy workers.
        using IDisposable? cooperativeTimeout = childMode == ProcessLifecycleTestMode.Cooperative
            ? ProcessLifecycle.OverrideSoftCancellationTimeout(Timeout.InfiniteTimeSpan)
            : null;

        if (childMode is not (ProcessLifecycleTestMode.SignalOwningChild or ProcessLifecycleTestMode.BlockedBeforeAppStart))
        {
            WriteMarker(markerPath, "ready");
        }

        if (childMode == ProcessLifecycleTestMode.Repeated)
        {
            using IDisposable softCancellationTimeout =
                ProcessLifecycle.OverrideSoftCancellationTimeout(Timeout.InfiniteTimeSpan);
            Thread.Sleep(Timeout.Infinite);
        }

        if (childMode == ProcessLifecycleTestMode.Uncooperative)
        {
            Thread.Sleep(Timeout.Infinite);
        }

        if (childMode == ProcessLifecycleTestMode.ForcefulCooperative)
        {
            ProcessLifecycle.ForcefulCancellationToken.WaitHandle.WaitOne();
            WriteMarker(markerPath, "forceful-cancelled");
            return GetSignalExitCode(cancellationToken);
        }

        if (childMode == ProcessLifecycleTestMode.ExtendedGrace)
        {
            cancellationToken.WaitHandle.WaitOne();
            using IDisposable softCancellationTimeout =
                ProcessLifecycle.OverrideSoftCancellationTimeout(Timeout.InfiniteTimeSpan);
            WriteMarker(markerPath, "signal-cancelled");
            Thread.Sleep(TimeSpan.FromMilliseconds(750));
            WriteMarker(markerPath, "override-completed");
            return GetSignalExitCode(cancellationToken);
        }

        if (childMode == ProcessLifecycleTestMode.BlockedBeforeAppStart)
        {
            CommandLoggingContext.SetVerbose(true);
            Reporter.SetVerbose(new BlockingReporter(markerPath));
            using Process app = CreateChildProcess(args, ProcessLifecycleTestMode.CooperativeApp);
            return new Command(app).ExecuteSignalOwningChildProcess(cancellationToken).ExitCode;
        }

        if (childMode == ProcessLifecycleTestMode.SignalOwningChild)
        {
            using Process app = CreateChildProcess(args, ProcessLifecycleTestMode.CooperativeApp);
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

    private static void RunReaperParent(string[] args, string markerPath, ProcessLifecycleTestMode childMode)
    {
        using Process signalChild = CreateChildProcess(
            args,
            childMode is ProcessLifecycleTestMode.ReaperParent or ProcessLifecycleTestMode.LifecycleReaperParent
                ? ProcessLifecycleTestMode.SignalChild
                : ProcessLifecycleTestMode.IgnoringSignalChild);
        using ProcessReaper reaper = ProcessReaper.Create(signalChild);

        signalChild.Start();
        reaper.NotifyProcessStarted();
        WaitForMarker(markerPath, "grandchild-ready");
        File.WriteAllText(markerPath, "reaper-ready");
        Thread.Sleep(Timeout.Infinite);
    }

    private static int RunCommandParent(string[] args, string markerPath)
    {
        using Process signalChild = CreateChildProcess(args, ProcessLifecycleTestMode.DelayedSignalChild);
        try
        {
            return new Command(signalChild).Execute(
                _ =>
                {
                    WaitForMarker(markerPath, "grandchild-ready");
                    File.WriteAllText(markerPath, "reaper-ready");
                },
                ProcessLifecycle.CancellationToken).ExitCode;
        }
        catch (OperationCanceledException) when (
            ProcessLifecycle.TryGetSignalExitCode(ProcessLifecycle.CancellationToken, out int exitCode))
        {
            return exitCode;
        }
    }

    private static int RunForcefullyKilledCommandParent(string[] args, string markerPath)
    {
        using Process child = CreateChildProcess(args, ProcessLifecycleTestMode.IgnoringCancellationChild);

        // Hold the signal's process exit open until Command reports its result.
        AppDomain.CurrentDomain.ProcessExit += (_, _) => SpinWait.SpinUntil(
            () => ReadMarker(markerPath)?.StartsWith("command-", StringComparison.Ordinal) == true,
            TimeSpan.FromSeconds(30));
        using CancellationTokenRegistration cancelled =
            ProcessLifecycle.CancellationToken.Register(() => WriteMarker(markerPath, "signal-cancelled"));

        // Simulate shutdown cleanup that kills the child while Command is blocked waiting for it.
        using CancellationTokenRegistration killChild = ProcessLifecycle.ForcefulCancellationToken.Register(() =>
        {
            child.Kill();
            child.WaitForExit();
        });

        try
        {
            int exitCode = new Command(child).Execute(
                _ =>
                {
                    WaitForMarker(markerPath, "grandchild-ready");
                    WriteMarker(markerPath, "ready");
                },
                ProcessLifecycle.CancellationToken).ExitCode;
            WriteMarker(markerPath, $"command-exited-{exitCode}");
            return exitCode;
        }
        catch (OperationCanceledException) when (
            ProcessLifecycle.TryGetSignalExitCode(ProcessLifecycle.CancellationToken, out int exitCode))
        {
            WriteMarker(markerPath, "command-canceled");
            return exitCode;
        }
    }

    private static int ReturnDuringSignalExit(string markerPath)
    {
        int processExitHandlerEntered = 0;
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            // Only the signal-initiated exit waits; a host exit started by returning from Main must not.
            if (Interlocked.Exchange(ref processExitHandlerEntered, 1) != 0)
            {
                return;
            }

            WriteMarker(markerPath, "exiting");
            WaitForMarker(markerPath, "returning");

            // Give a competing return from Main time to exit the process first.
            Thread.Sleep(TimeSpan.FromSeconds(1));
        };

        WriteMarker(markerPath, "ready");
        WaitForMarker(markerPath, "exiting");
        WriteMarker(markerPath, "returning");
        return 42;
    }

    private static int ReturnAfterForcefulTimeout(string markerPath)
    {
        IDisposable lifecycle = ProcessLifecycle.Initialize();
        WriteMarker(markerPath, "ready");

        // The first signal's soft-cancellation deadline requests forceful cancellation and arms the exit fallback.
        ProcessLifecycle.ForcefulCancellationToken.WaitHandle.WaitOne();
        lifecycle.Dispose();

        // Outlive the fallback so it would replace this result if disposal left it armed.
        Thread.Sleep(TimeSpan.FromMilliseconds(1500));
        WriteMarker(markerPath, "returning");
        return 42;
    }

    private static Process CreateChildProcess(string[] args, ProcessLifecycleTestMode childMode)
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
        startInfo.ArgumentList.Add(childMode.ToString());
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

    private static void RunSignalChild(string markerPath, TimeSpan handlerDelay)
    {
        using PosixSignalRegistration registration = PosixSignalRegistration.Create(
            PosixSignal.SIGTERM,
            context =>
            {
                context.Cancel = true;
                Thread.Sleep(handlerDelay);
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
