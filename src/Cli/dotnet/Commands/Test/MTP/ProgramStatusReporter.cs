// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;
using Microsoft.DotNet.Cli.Commands.Test.Terminal;
using Microsoft.DotNet.Cli.Telemetry;

namespace Microsoft.DotNet.Cli.Commands.Test;

/// <summary>
/// Reports the command-level state of <c>dotnet test</c> to the terminal through the root record of the
/// Program Status Protocol (OSC 7501, revision 0.4): https://www.superlogical.com/rex/docs/build/program-status.
/// </summary>
/// <remarks>
/// The SDK command is the sole owner of the root record. Test applications run with redirected output and
/// never report on its behalf. Reports are write-only: the terminal is never queried and stdin is never read.
/// </remarks>
internal sealed class ProgramStatusReporter
{
    internal const string AppName = "dotnet-test";

    /// <summary>
    /// The longest a final report can delay a process that is about to exit.
    /// </summary>
    internal static readonly TimeSpan ShutdownReportTimeout = TimeSpan.FromMilliseconds(250);

    private const int NotStarted = 0;
    private const int Working = 1;
    private const int Completed = 2;
    private const int MaxProgress = 99;

    private readonly Action<string>? _write;
    private readonly TimeSpan _shutdownReportTimeout;
    private readonly Lock _writeLock = new();
    private int _state = NotStarted;
    private int _userCancelled;
    private int _shutdownReportStarted;
    private int? _lastProgress;
    private bool _progressEnded;

    internal ProgramStatusReporter(Action<string>? write, TimeSpan? shutdownReportTimeout = null)
    {
        _write = write;
        _shutdownReportTimeout = shutdownReportTimeout ?? ShutdownReportTimeout;
    }

    public static ProgramStatusReporter Disabled => new(write: null);

    public bool IsEnabled => _write is not null;

    public bool IsUserCancelled => Volatile.Read(ref _userCancelled) != 0;

    public static ProgramStatusReporter Create(bool isHelp, bool noAnsi, bool noProgress, bool isJsonDiscovery)
        => ShouldEnable(
            isHelp,
            noAnsi,
            noProgress,
            isJsonDiscovery,
            isOutputRedirected: Console.IsOutputRedirected,
            isCI: new CIEnvironmentDetectorForTelemetry().IsCIEnvironment(),
            isLLM: new LLMEnvironmentDetectorForTelemetry(environmentProvider: null).IsLLMEnvironment())
            ? new ProgramStatusReporter(WriteToTerminal)
            : Disabled;

    /// <summary>
    /// Automatic mode: report only to an interactive terminal that accepts escape sequences, and never when
    /// stdout is machine-readable, ANSI output or progress reporting was explicitly disabled, or the run is in CI or an LLM agent.
    /// </summary>
    internal static bool ShouldEnable(bool isHelp, bool noAnsi, bool noProgress, bool isJsonDiscovery, bool isOutputRedirected, bool isCI, bool isLLM)
        => !isHelp && !noAnsi && !noProgress && !isJsonDiscovery && !isOutputRedirected && !isCI && !isLLM;

    internal static string FormatReport(ProgramStatusState state, int? progress = null)
    {
        string value = state switch
        {
            ProgramStatusState.Working => "working",
            ProgramStatusState.Done => "done",
            ProgramStatusState.Error => "error",
            ProgramStatusState.Idle => "idle",
            _ => throw new ArgumentOutOfRangeException(nameof(state)),
        };

        // Only a working status carries progress; it is never 100 because the final state reports completion.
        string progressField = state == ProgramStatusState.Working && progress is { } percent
            ? $":progress={Math.Clamp(percent, 0, MaxProgress).ToString(CultureInfo.InvariantCulture)}"
            : string.Empty;

        // OSC 7501 ; state=<state>[:progress=<0-99>]:app=<app> ST, where ST is ESC \.
        return $"\u001b]7501;state={value}{progressField}:app={AppName}\u001b\\";
    }

    internal static ProgramStatusState GetFinalState(int exitCode, bool userCancelled)
        => userCancelled
            ? ProgramStatusState.Idle
            : exitCode == ExitCode.Success ? ProgramStatusState.Done : ProgramStatusState.Error;

    public void ReportWorking()
    {
        lock (_writeLock)
        {
            if (Interlocked.CompareExchange(ref _state, Working, NotStarted) == NotStarted)
            {
                Write(ProgramStatusState.Working);
            }
        }
    }

    /// <summary>
    /// Reports the run-wide progress of the command as a percentage while it is working. The percentage never
    /// decreases or reaches 100, and nothing is reported after the command was cancelled or completed. A
    /// <see langword="null"/> percentage means the run-wide progress is permanently unknown: it ends progress for the
    /// rest of the run, and clears a percentage that was already shown, once. The tracker never recovers after
    /// publishing <see langword="null"/>, but its callbacks are invoked outside its lock and can arrive out of order,
    /// so a <see langword="null"/> must also win over a numeric value that is delivered after it.
    /// </summary>
    public void ReportProgress(int? percent)
    {
        if (_write is null)
        {
            return;
        }

        lock (_writeLock)
        {
            if (Volatile.Read(ref _state) == Completed || _progressEnded)
            {
                return;
            }

            if (percent is not { } value)
            {
                bool hadProgress = _lastProgress is not null;
                _progressEnded = true;
                _lastProgress = null;
                if (hadProgress && Volatile.Read(ref _state) == Working && !IsUserCancelled)
                {
                    Write(ProgramStatusState.Working);
                }

                return;
            }

            if (Volatile.Read(ref _state) != Working || IsUserCancelled)
            {
                return;
            }

            value = Math.Clamp(value, 0, MaxProgress);
            if (_lastProgress is { } last && value <= last)
            {
                return;
            }

            _lastProgress = value;
            Write(ProgramStatusState.Working, value);
        }
    }

    public void MarkUserCancelled() => Volatile.Write(ref _userCancelled, 1);

    /// <summary>
    /// Reports the final state once the authoritative command exit code is known. Only the first final report is written.
    /// </summary>
    public void ReportCompleted(int exitCode, bool userCancelled)
    {
        if (userCancelled)
        {
            MarkUserCancelled();
        }

        lock (_writeLock)
        {
            if (Interlocked.Exchange(ref _state, Completed) == Working)
            {
                Write(GetFinalState(exitCode, IsUserCancelled));
            }
        }
    }

    /// <summary>
    /// Reports the final state on a path that terminates the process: a forced exit or a process-exit handler.
    /// The report is best effort and bounded: it runs on a background thread that is abandoned after
    /// <see cref="ShutdownReportTimeout"/> by default, so a console lock held by another writer or a blocked terminal write cannot
    /// keep the process alive. Only the first such report waits.
    /// </summary>
    public void ReportCompletedBeforeExit(int exitCode, bool userCancelled)
    {
        if (userCancelled)
        {
            MarkUserCancelled();
        }

        if (_write is null
            || Volatile.Read(ref _state) != Working
            || Interlocked.Exchange(ref _shutdownReportStarted, 1) != 0)
        {
            return;
        }

        try
        {
            var reporter = new Thread(() => ReportCompleted(exitCode, userCancelled))
            {
                IsBackground = true,
                Name = "dotnet test program status",
            };
            reporter.Start();
            if (!reporter.Join(_shutdownReportTimeout))
            {
                Logger.LogTrace($"Abandoned the final program status: the terminal did not accept it within {_shutdownReportTimeout.TotalMilliseconds} ms.");
            }
        }
        catch (Exception ex)
        {
            // Status reporting is advisory and must never delay or change the process exit.
            Logger.LogTrace($"Failed to report the final program status before exit:\n{ex}");
        }
    }

    /// <summary>
    /// Reports that the user interrupted the command immediately before a forced process exit.
    /// </summary>
    public void ReportForcedExit() => ReportCompletedBeforeExit(ExitCode.TestSessionAborted, userCancelled: true);

    private void Write(ProgramStatusState state, int? progress = null)
    {
        if (_write is null)
        {
            return;
        }

        try
        {
            _write(FormatReport(state, progress));
        }
        catch (Exception ex)
        {
            // Status reporting is advisory and must never change the command result.
            Logger.LogTrace($"Failed to write program status '{state}':\n{ex}");
        }
    }

    private static void WriteToTerminal(string report)
    {
        // Re-check at write time: the reporter may have restored the console mode, so VT processing is
        // enabled only for the duration of this write and then restored.
        (bool acceptsAnsiCodes, bool _, uint? originalConsoleMode) = NativeMethods.QueryIsScreenAndTryEnableAnsiColorCodes();
        try
        {
            if (!acceptsAnsiCodes)
            {
                return;
            }

            // Console.Out is synchronized on itself; the terminal reporter holds the same lock while it
            // writes a frame, so this sequence never lands inside another escape sequence.
            TextWriter output = Console.Out;
            lock (output)
            {
                output.Write(report);
                output.Flush();
            }
        }
        finally
        {
            NativeMethods.RestoreConsoleMode(originalConsoleMode);
        }
    }
}

internal enum ProgramStatusState
{
    Working,
    Done,
    Error,
    Idle,
}
