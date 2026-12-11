// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.DotNet.Cli.Utils;

namespace Microsoft.DotNet.Cli.Utils.TestApp;

public static partial class ProcessLifecycleTestApp
{
    public static int Main(string[] args)
    {
        string childMode = args[0];
        string markerPath = args[1];

        if (childMode is "command-sigint-parent" or "command-sigterm-parent" or "command-completion-parent")
        {
            return RunCommandParent(args, markerPath, childMode);
        }

        if (childMode == "command-completion-child")
        {
            WriteMarker(markerPath, "grandchild-ready");
            WaitForFile(markerPath + ".finish-child");
            return int.Parse(File.ReadAllText(markerPath + ".finish-child"), System.Globalization.CultureInfo.InvariantCulture);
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
        using CancellationTokenRegistration registration = childMode is "uncooperative" or "repeated"
            ? cancellationToken.Register(() => WriteMarker(markerPath, "signal-cancelled"))
            : default;
        // Cooperative cancellation tests must not race the automatic shutdown deadline on busy workers.
        using IDisposable? cooperativeTimeout = childMode == "cooperative"
            ? ProcessLifecycle.OverrideSoftCancellationTimeout(Timeout.InfiniteTimeSpan)
            : null;

        WriteMarker(markerPath, "ready");

        if (childMode == "repeated")
        {
            using IDisposable softCancellationTimeout =
                ProcessLifecycle.OverrideSoftCancellationTimeout(Timeout.InfiniteTimeSpan);
            Thread.Sleep(Timeout.Infinite);
        }

        if (childMode == "uncooperative")
        {
            Thread.Sleep(Timeout.Infinite);
        }

        if (childMode == "forceful-cooperative")
        {
            ProcessLifecycle.ForcefulCancellationToken.WaitHandle.WaitOne();
            WriteMarker(markerPath, "forceful-cancelled");
            return GetSignalExitCode(cancellationToken);
        }

        if (childMode == "extended-grace")
        {
            cancellationToken.WaitHandle.WaitOne();
            using IDisposable softCancellationTimeout =
                ProcessLifecycle.OverrideSoftCancellationTimeout(Timeout.InfiniteTimeSpan);
            WriteMarker(markerPath, "signal-cancelled");
            Thread.Sleep(TimeSpan.FromMilliseconds(750));
            WriteMarker(markerPath, "override-completed");
            return GetSignalExitCode(cancellationToken);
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

    private static int RunCommandParent(string[] args, string markerPath, string mode)
    {
        using IDisposable lifecycle = ProcessLifecycle.Initialize();
        CancellationToken token = ProcessLifecycle.CancellationToken;
        using CancellationTokenRegistration registration = token.Register(() => WriteMarker(markerPath + ".soft", "acknowledged"));
        using Process child = CreateChildProcess(args, mode switch
        {
            "command-sigint-parent" => "ignoring-signal-child",
            "command-sigterm-parent" => "signal-child",
            _ => "command-completion-child",
        });

        void HoldProcessExit(object? sender, EventArgs e)
        {
            WriteMarker(markerPath + ".exit-handler", "running");
            WaitForFile(markerPath + ".release");
        }

        if (mode == "command-sigterm-parent")
        {
            // Hold ProcessExit before the reaper so Command has to forward SIGTERM itself.
            AppDomain.CurrentDomain.ProcessExit += HoldProcessExit;
        }

        try
        {
            int exitCode = new Command(child).Execute(processStarted: process =>
            {
                WaitForMarker(markerPath, "grandchild-ready");
                if (mode == "command-sigint-parent")
                {
                    AppDomain.CurrentDomain.ProcessExit += HoldProcessExit;
                }

                WriteMarker(markerPath, "command-ready");
                if (mode == "command-sigint-parent")
                {
                    // Let the reaper kill the child before Command checks the wait result.
                    process.WaitForExit();
                    WaitForFile(markerPath + ".exit-handler");
                }
            }, token).ExitCode;

            ProcessLifecycle.CommandCompleted();
            WriteMarker(markerPath + ".result", $"returned {exitCode}");
            if (mode == "command-completion-parent")
            {
                WaitForFile(markerPath + ".release");
            }

            return exitCode;
        }
        catch (OperationCanceledException) when (ProcessLifecycle.TryGetSignalExitCode(token, out int exitCode))
        {
            WriteMarker(markerPath + ".result", "cancelled");
            return exitCode;
        }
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
