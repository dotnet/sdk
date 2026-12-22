// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.DotNet.Cli.Commands.Test;
using Microsoft.DotNet.Cli.Utils;

namespace Microsoft.DotNet.Cli.TestApp;

/// <summary>
/// Runs <see cref="MicrosoftTestingPlatformTestCommand.RunWithProgramStatus"/> under the real
/// <see cref="ProcessLifecycle"/>, so a test can end it with a real signal and read the reports it wrote.
/// </summary>
public static partial class ProgramStatusTestApp
{
    public const string Command = "program-status";

    /// <summary>
    /// The run ignores cooperative cancellation, so only a forced exit ends the process.
    /// </summary>
    public const string SignalDuringRun = "signal-during-run";

    /// <summary>
    /// The run returns, with a failure exit code, while the SIGTERM handler has not yet exited the process.
    /// </summary>
    public const string RunReturnsDuringSigTerm = "run-returns-during-sigterm";

    public static string GetReadyPath(string directory) => Path.Combine(directory, "ready");

    public static string GetReportsPath(string directory) => Path.Combine(directory, "reports.txt");

    public static string GetCtrlCRequestPath(string directory) => Path.Combine(directory, "ctrl-c");

    public static int Run(string[] args)
    {
        string mode = args[0];
        string directory = args[1];

        if (OperatingSystem.IsWindows())
        {
            RaiseCtrlCWhenRequested(GetCtrlCRequestPath(directory));
        }

        using IDisposable lifecycle = ProcessLifecycle.Initialize();

        // System.CommandLine passes the command a token linked to the lifecycle token.
        using var invocation = CancellationTokenSource.CreateLinkedTokenSource(ProcessLifecycle.CancellationToken);
        // Reopening the file for every report can fail or stall on a busy Windows agent (for example while a
        // scanner holds it), and a forced exit drops a final report that misses its deadline. Keep one handle
        // open, flush every report, and give the final report enough time to be written under load.
        var reports = new StreamWriter(new FileStream(GetReportsPath(directory), FileMode.Append, FileAccess.Write, FileShare.ReadWrite)) { AutoFlush = true };
        var programStatus = new ProgramStatusReporter(report => reports.Write(report + "\n"), shutdownReportTimeout: TimeSpan.FromSeconds(10));

        if (mode == SignalDuringRun)
        {
            MicrosoftTestingPlatformTestCommand.RunWithProgramStatus(
                programStatus,
                () =>
                {
                    File.WriteAllText(GetReadyPath(directory), string.Empty);
                    Thread.Sleep(Timeout.Infinite);
                    return ExitCode.Success;
                },
                invocation.Token);
        }
        else if (mode == RunReturnsDuringSigTerm)
        {
            // SIGTERM cancels the forceful token and then exits the process. Hold the handler until the run has
            // returned and reported its final state, which the process exit can no longer change.
            using var runReturned = new ManualResetEventSlim();
            using CancellationTokenRegistration holdExit = ProcessLifecycle.ForcefulCancellationToken.Register(() => runReturned.Wait());
            MicrosoftTestingPlatformTestCommand.RunWithProgramStatus(
                programStatus,
                () =>
                {
                    File.WriteAllText(GetReadyPath(directory), string.Empty);
                    ProcessLifecycle.ForcefulCancellationToken.WaitHandle.WaitOne();
                    return ExitCode.AtLeastOneTestFailed;
                },
                invocation.Token);
            runReturned.Set();
            Thread.Sleep(Timeout.Infinite);
        }

        throw new ArgumentException($"Unknown mode '{mode}'.", nameof(args));
    }

    private static void RaiseCtrlCWhenRequested(string requestPath)
    {
        // A private console keeps the simulated Ctrl+C away from the test host and other processes.
        if (!FreeConsole() || !AllocConsole())
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        }

        new Thread(() =>
        {
            while (!File.Exists(requestPath))
            {
                Thread.Sleep(10);
            }

            if (!GenerateConsoleCtrlEvent(0, 0))
            {
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            }
        }) { IsBackground = true }.Start();
    }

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
