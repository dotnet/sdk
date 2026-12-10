// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.DotNet.Cli.Commands.Test;

// Disambiguate from Microsoft.NET.TestFramework.ExitCode which is brought in by the test
// framework's global usings.
using ExitCode = Microsoft.DotNet.Cli.Commands.Test.ExitCode;

namespace dotnet.Tests.CommandTests.Test;

[TestClass]
public class ProgramStatusReporterTests
{
    private const string Working = "\u001b]7501;state=working:app=dotnet-test\u001b\\";
    private const string Done = "\u001b]7501;state=done:app=dotnet-test\u001b\\";
    private const string Error = "\u001b]7501;state=error:app=dotnet-test\u001b\\";
    private const string Idle = "\u001b]7501;state=idle:app=dotnet-test\u001b\\";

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
}
