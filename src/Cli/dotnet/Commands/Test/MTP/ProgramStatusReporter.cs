// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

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

    private const int NotStarted = 0;
    private const int Working = 1;
    private const int Completed = 2;

    private readonly Action<string>? _write;
    private int _state = NotStarted;
    private int _userCancelled;

    internal ProgramStatusReporter(Action<string>? write) => _write = write;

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

    internal static string FormatReport(ProgramStatusState state)
    {
        string value = state switch
        {
            ProgramStatusState.Working => "working",
            ProgramStatusState.Done => "done",
            ProgramStatusState.Error => "error",
            ProgramStatusState.Idle => "idle",
            _ => throw new ArgumentOutOfRangeException(nameof(state)),
        };

        // OSC 7501 ; state=<state>:app=<app> ST, where ST is ESC \.
        return $"\u001b]7501;state={value}:app={AppName}\u001b\\";
    }

    internal static ProgramStatusState GetFinalState(int exitCode, bool userCancelled)
        => userCancelled
            ? ProgramStatusState.Idle
            : exitCode == ExitCode.Success ? ProgramStatusState.Done : ProgramStatusState.Error;

    public void ReportWorking()
    {
        if (Interlocked.CompareExchange(ref _state, Working, NotStarted) == NotStarted)
        {
            Write(ProgramStatusState.Working);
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

        if (Interlocked.Exchange(ref _state, Completed) == Working)
        {
            Write(GetFinalState(exitCode, IsUserCancelled));
        }
    }

    /// <summary>
    /// Reports that the user interrupted the command immediately before a forced process exit.
    /// </summary>
    public void ReportForcedExit()
    {
        MarkUserCancelled();
        ReportCompleted(ExitCode.TestSessionAborted, userCancelled: true);
    }

    private void Write(ProgramStatusState state)
    {
        if (_write is null)
        {
            return;
        }

        try
        {
            _write(FormatReport(state));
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
