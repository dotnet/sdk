// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.DotNet.Cli.Commands.Test;
using Microsoft.DotNet.Cli.TestApp;

// Disambiguate from Microsoft.NET.TestFramework.ExitCode which is brought in by the test
// framework's global usings.
using ExitCode = Microsoft.DotNet.Cli.Commands.Test.ExitCode;

namespace dotnet.Tests.CommandTests.Test;

[TestClass]
public class ProgramStatusReporterTests : SdkTest
{
    private const string Working = "\u001b]7501;state=working:app=dotnet-test\u001b\\";
    private const string Done = "\u001b]7501;state=done:app=dotnet-test\u001b\\";
    private const string Error = "\u001b]7501;state=error:app=dotnet-test\u001b\\";
    private const string Idle = "\u001b]7501;state=idle:app=dotnet-test\u001b\\";

    private static readonly TimeSpan s_timeout = TimeSpan.FromSeconds(30);

    [TestMethod]
    public void FormatReport_ProducesRootRecordWithAppAndStringTerminator()
    {
        ProgramStatusReporter.FormatReport(ProgramStatusState.Working).Should().Be(Working);
        ProgramStatusReporter.FormatReport(ProgramStatusState.Done).Should().Be(Done);
        ProgramStatusReporter.FormatReport(ProgramStatusState.Error).Should().Be(Error);
        ProgramStatusReporter.FormatReport(ProgramStatusState.Idle).Should().Be(Idle);
    }

    [TestMethod]
    [DataRow(false, false, false, false, false, false, false, true)]
    [DataRow(true, false, false, false, false, false, false, false)]
    [DataRow(false, true, false, false, false, false, false, false)]
    [DataRow(false, false, true, false, false, false, false, false)]
    [DataRow(false, false, false, true, false, false, false, false)]
    [DataRow(false, false, false, false, true, false, false, false)]
    [DataRow(false, false, false, false, false, true, false, false)]
    [DataRow(false, false, false, false, false, false, true, false)]
    public void ShouldEnable_RequiresInteractiveHumanTerminalAndAllowsAnsiAndProgress(
        bool isHelp, bool noAnsi, bool noProgress, bool isJsonDiscovery, bool isOutputRedirected, bool isCI, bool isLLM, bool expected)
        => ProgramStatusReporter.ShouldEnable(isHelp, noAnsi, noProgress, isJsonDiscovery, isOutputRedirected, isCI, isLLM).Should().Be(expected);

    [TestMethod]
    [DataRow(ExitCode.Success, false, Done)]
    [DataRow(ExitCode.AtLeastOneTestFailed, false, Error)]
    [DataRow(ExitCode.GenericFailure, false, Error)]
    [DataRow(ExitCode.TestSessionAborted, false, Error)]
    [DataRow(ExitCode.TestSessionAborted, true, Idle)]
    [DataRow(ExitCode.Success, true, Idle)]
    public void RunWithProgramStatus_ReportsWorkingThenFinalStateFromAuthoritativeExitCode(int exitCode, bool userCancelled, string expectedFinal)
    {
        var reports = new List<string>();
        using var cts = new CancellationTokenSource();
        if (userCancelled)
        {
            cts.Cancel();
        }

        int result = MicrosoftTestingPlatformTestCommand.RunWithProgramStatus(new ProgramStatusReporter(reports.Add), () => exitCode, cts.Token);

        result.Should().Be(exitCode);
        reports.Should().Equal(Working, expectedFinal);
    }

    [TestMethod]
    public void RunWithProgramStatus_FinalStateIsWrittenOnlyAfterRunReturns()
    {
        var reports = new List<string>();
        MicrosoftTestingPlatformTestCommand.RunWithProgramStatus(
            new ProgramStatusReporter(reports.Add),
            () =>
            {
                reports.Should().Equal(Working);
                return ExitCode.Success;
            },
            CancellationToken.None);

        reports.Should().Equal(Working, Done);
    }

    [TestMethod]
    public void RunWithProgramStatus_SetupFailureExceptionReportsError()
    {
        var reports = new List<string>();
        Action act = () => MicrosoftTestingPlatformTestCommand.RunWithProgramStatus(
            new ProgramStatusReporter(reports.Add),
            () => throw new InvalidOperationException("build failed"),
            CancellationToken.None);

        act.Should().Throw<InvalidOperationException>();
        reports.Should().Equal(Working, Error);
    }

    [TestMethod]
    public void RunWithProgramStatus_UserCancellationDuringRunReportsIdleEvenWithFailureExitCode()
    {
        var reports = new List<string>();
        var reporter = new ProgramStatusReporter(reports.Add);
        MicrosoftTestingPlatformTestCommand.RunWithProgramStatus(
            reporter,
            () =>
            {
                reporter.MarkUserCancelled();
                return ExitCode.TestSessionAborted;
            },
            CancellationToken.None);

        reports.Should().Equal(Working, Idle);
    }

    [TestMethod]
    public void RunWithProgramStatus_CancelledExceptionReportsIdle()
    {
        var reports = new List<string>();
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Action act = () => MicrosoftTestingPlatformTestCommand.RunWithProgramStatus(
            new ProgramStatusReporter(reports.Add),
            () => throw new OperationCanceledException(cts.Token),
            cts.Token);

        act.Should().Throw<OperationCanceledException>();
        reports.Should().Equal(Working, Idle);
    }

    [TestMethod]
    public void ForcedExit_ReportsIdleOnceAndSuppressesLaterFinalReports()
    {
        var reports = new List<string>();
        var reporter = new ProgramStatusReporter(reports.Add);
        reporter.ReportWorking();

        reporter.ReportForcedExit();
        reporter.ReportCompleted(ExitCode.Success, userCancelled: false);
        reporter.ReportWorking();

        reports.Should().Equal(Working, Idle);
    }

    [TestMethod]
    public void RunWithProgramStatus_SignalTerminationWithAnUncancelledTokenReportsIdle()
    {
        // SIGTERM cancels only the forceful token, so the run can return before the process exits.
        var reports = new List<string>();
        int result = MicrosoftTestingPlatformTestCommand.RunWithProgramStatus(
            new ProgramStatusReporter(reports.Add),
            () => ExitCode.AtLeastOneTestFailed,
            CancellationToken.None,
            isSignalTerminationRequested: () => true);

        result.Should().Be(ExitCode.AtLeastOneTestFailed);
        reports.Should().Equal(Working, Idle);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ForcedExit_DoesNotWaitForABlockedTerminal(bool earlierWriteBlocks)
    {
        CancellationToken cancellationToken = TestContext.CancellationToken;
        using var writeBlocked = new ManualResetEventSlim();
        using var terminalAccepts = new ManualResetEventSlim();
        string blockedReport = earlierWriteBlocks ? Progress(10) : Idle;
        var reports = new ConcurrentQueue<string>();
        var reporter = new ProgramStatusReporter(report =>
        {
            if (report == blockedReport)
            {
                writeBlocked.Set();
                terminalAccepts.Wait(cancellationToken);
            }

            reports.Enqueue(report);
        });
        reporter.ReportWorking();
        Task earlierWrite = earlierWriteBlocks ? Task.Run(() => reporter.ReportProgress(10), cancellationToken) : Task.CompletedTask;
        try
        {
            if (earlierWriteBlocks)
            {
                writeBlocked.Wait(s_timeout, cancellationToken).Should().BeTrue();
            }

            Task.Run(reporter.ReportForcedExit, cancellationToken).Wait(s_timeout, cancellationToken).Should().BeTrue("an unavailable terminal must not keep the process alive");
            writeBlocked.Wait(s_timeout, cancellationToken).Should().BeTrue();
        }
        finally
        {
            terminalAccepts.Set();
        }

        // The abandoned report is still written once the terminal accepts output again.
        earlierWrite.Wait(s_timeout, cancellationToken).Should().BeTrue();
        SpinWait.SpinUntil(() => reports.Contains(Idle), s_timeout).Should().BeTrue();
        string[] expected = earlierWriteBlocks ? [Working, Progress(10), Idle] : [Working, Idle];
        reports.Should().Equal(expected);
    }

    [TestMethod]
    public void ProcessExit_ForcedExitAfterTheSoftCancellationTimeoutReportsIdle()
        => VerifyForcedExitReportsIdle(ProgramStatusTestApp.SignalDuringRun, PosixSignal.SIGINT, expectedExitCode: 130);

    [TestMethod]
    [OSCondition(ConditionMode.Exclude, OperatingSystems.Windows)]
    public void ProcessExit_SigTermDuringTheRunReportsIdle()
        => VerifyForcedExitReportsIdle(ProgramStatusTestApp.SignalDuringRun, PosixSignal.SIGTERM, expectedExitCode: 143);

    [TestMethod]
    [OSCondition(ConditionMode.Exclude, OperatingSystems.Windows)]
    public void RunWithProgramStatus_SigTermThatLetsTheRunReturnBeforeTheProcessExitsReportsIdle()
        => VerifyForcedExitReportsIdle(ProgramStatusTestApp.RunReturnsDuringSigTerm, PosixSignal.SIGTERM, expectedExitCode: 143);

    [TestMethod]
    public void FinalReport_IsNotWrittenWhenWorkingWasNeverReported()
    {
        var reports = new List<string>();
        new ProgramStatusReporter(reports.Add).ReportCompleted(ExitCode.Success, userCancelled: false);

        reports.Should().BeEmpty();
    }

    [TestMethod]
    public void WriteFailures_DoNotChangeCommandResult()
    {
        int result = MicrosoftTestingPlatformTestCommand.RunWithProgramStatus(
            new ProgramStatusReporter(_ => throw new IOException("terminal closed")),
            () => ExitCode.AtLeastOneTestFailed,
            CancellationToken.None);

        result.Should().Be(ExitCode.AtLeastOneTestFailed);
    }

    [TestMethod]
    public void DisabledReporter_WritesNothing()
    {
        int result = MicrosoftTestingPlatformTestCommand.RunWithProgramStatus(
            ProgramStatusReporter.Disabled,
            () => ExitCode.Success,
            CancellationToken.None);

        result.Should().Be(ExitCode.Success);
        ProgramStatusReporter.Disabled.IsEnabled.Should().BeFalse();
    }

    [TestMethod]
    public void FormatReport_WorkingCarriesProgressBeforeAppAndNoOtherStateDoes()
    {
        ProgramStatusReporter.FormatReport(ProgramStatusState.Working, progress: 42)
            .Should().Be("\u001b]7501;state=working:progress=42:app=dotnet-test\u001b\\");
        ProgramStatusReporter.FormatReport(ProgramStatusState.Working, progress: 250)
            .Should().Be("\u001b]7501;state=working:progress=99:app=dotnet-test\u001b\\");
        ProgramStatusReporter.FormatReport(ProgramStatusState.Done, progress: 42).Should().Be(Done);
    }

    [TestMethod]
    public void ReportProgress_WritesOnlyIncreasingIntegersAndNeverHundred()
    {
        var reports = new List<string>();
        var reporter = new ProgramStatusReporter(reports.Add);
        reporter.ReportWorking();

        reporter.ReportProgress(0);
        reporter.ReportProgress(0);
        reporter.ReportProgress(40);
        reporter.ReportProgress(25);
        reporter.ReportProgress(100);

        reports.Should().Equal(
            Working,
            Progress(0),
            Progress(40),
            Progress(99));
    }

    [TestMethod]
    public void ReportProgress_ClearsOnceWhenProgressBecomesUnknownAndNeverResumes()
    {
        var reports = new List<string>();
        var reporter = new ProgramStatusReporter(reports.Add);
        reporter.ReportWorking();
        reporter.ReportProgress(10);

        reporter.ReportProgress(null);
        reporter.ReportProgress(null);
        reporter.ReportProgress(60);

        reports.Should().Equal(Working, Progress(10), Working);
    }

    [TestMethod]
    public void ReportProgress_UnknownBeforeAnyValueWasWrittenStillEndsProgressWithoutWritingAClear()
    {
        // The tracker publishes its callbacks outside its lock, so a delayed numeric value can reach the
        // reporter after the permanent loss of the run-wide percentage was already reported.
        var reports = new List<string>();
        var reporter = new ProgramStatusReporter(reports.Add);
        reporter.ReportWorking();

        reporter.ReportProgress(null);
        reporter.ReportProgress(0);
        reporter.ReportProgress(40);
        reporter.ReportCompleted(ExitCode.Success, userCancelled: false);

        reports.Should().Equal(Working, Done);
    }

    [TestMethod]
    public void ReportProgress_IsIgnoredBeforeWorkingAfterCancellationAndAfterTheFinalState()
    {
        var reports = new List<string>();
        var reporter = new ProgramStatusReporter(reports.Add);
        reporter.ReportProgress(5);
        reporter.ReportWorking();
        reporter.ReportProgress(10);
        reporter.MarkUserCancelled();
        reporter.ReportProgress(50);
        reporter.ReportCompleted(ExitCode.TestSessionAborted, userCancelled: true);
        reporter.ReportProgress(90);

        reports.Should().Equal(Working, Progress(10), Idle);
    }

    [TestMethod]
    public void FinalState_ReplacesProgressAndComesFromTheEffectiveExitCode()
    {
        var reports = new List<string>();
        var reporter = new ProgramStatusReporter(reports.Add);
        reporter.ReportWorking();
        reporter.ReportProgress(99);

        reporter.ReportCompleted(ExitCode.AtLeastOneTestFailed, userCancelled: false);

        reports.Should().Equal(Working, Progress(99), Error);
    }

    private static string Progress(int percent)
        => $"\u001b]7501;state=working:progress={percent}:app=dotnet-test\u001b\\";

    /// <summary>
    /// Forces the exit of a child process that runs the program status under the real process lifecycle, so the
    /// final state can only come from its process-exit handler or its classification of the signal.
    /// </summary>
    private void VerifyForcedExitReportsIdle(string mode, PosixSignal signal, int expectedExitCode, [CallerMemberName] string testName = "")
    {
        string directory = TestAssetsManager.CreateTestDirectory(testName).Path;
        string assemblyPath = typeof(ProgramStatusReporterTests).Assembly.Location;
        ProcessStartInfo startInfo = new(SdkTestContext.Current.ToolsetUnderTest.DotNetHostPath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        string traceFile = Path.Combine(directory, "trace.log");
        startInfo.Environment[CliConstants.TestTraceLoggingEnvVar] = traceFile;
        startInfo.ArgumentList.Add("exec");
        startInfo.ArgumentList.Add("--runtimeconfig");
        startInfo.ArgumentList.Add(Path.ChangeExtension(assemblyPath, ".runtimeconfig.json"));
        startInfo.ArgumentList.Add("--depsfile");
        startInfo.ArgumentList.Add(Path.ChangeExtension(assemblyPath, ".deps.json"));
        startInfo.ArgumentList.Add(typeof(ProgramStatusTestApp).Assembly.Location);
        startInfo.ArgumentList.Add(ProgramStatusTestApp.Command);
        startInfo.ArgumentList.Add(mode);
        startInfo.ArgumentList.Add(directory);

        using Process child = Process.Start(startInfo)!;
        Task<string> standardOutput = child.StandardOutput.ReadToEndAsync(TestContext.CancellationToken);
        Task<string> standardError = child.StandardError.ReadToEndAsync(TestContext.CancellationToken);
        try
        {
            SpinWait.SpinUntil(() => child.HasExited || File.Exists(ProgramStatusTestApp.GetReadyPath(directory)), s_timeout)
                .Should().BeTrue("the child should start its run");
            child.HasExited.Should().BeFalse("only a signal should end the run");

            if (OperatingSystem.IsWindows())
            {
                File.WriteAllText(ProgramStatusTestApp.GetCtrlCRequestPath(directory), string.Empty);
            }
            else
            {
                child.SafeHandle.Signal(signal).Should().BeTrue();
            }

            child.WaitForExit(s_timeout).Should().BeTrue();
        }
        finally
        {
            if (!child.HasExited)
            {
                child.Kill(entireProcessTree: true);
                child.WaitForExit();
            }
        }

        string trace = File.Exists(traceFile) ? File.ReadAllText(traceFile) : "<none>";
        string output = $"stdout: {standardOutput.GetAwaiter().GetResult()}{Environment.NewLine}stderr: {standardError.GetAwaiter().GetResult()}{Environment.NewLine}trace: {trace}";
        child.ExitCode.Should().Be(expectedExitCode, "{0}", output);
        string[] reports = File.ReadAllLines(ProgramStatusTestApp.GetReportsPath(directory));
        reports.Should().Equal(
            new[] { Working, Idle },
            "reports: {0}{1}{2}",
            string.Join(" | ", reports.Select(report => report.Replace("\u001b", "\\e"))),
            Environment.NewLine,
            output);
    }
}
