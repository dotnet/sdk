// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.DotNet.Cli.Commands;
using Microsoft.DotNet.Cli.Commands.Test;
using Microsoft.DotNet.Cli.Commands.Test.Terminal;
using Microsoft.Testing.Platform.OutputDevice.Terminal;
using Moq;
using TestExitCode = Microsoft.DotNet.Cli.Commands.Test.ExitCode;

namespace dotnet.Tests.CommandTests.Test;

[TestClass]
public class TerminalTestReporterTests
{
    [TestMethod]
    public void SlowTestProgress_UsesEachAssemblyThresholdWithoutSuppressingHeartbeat()
    {
        long elapsedTicks = 0;
        var console = new CapturingConsole();
        using var reporter = new TerminalTestReporter(console, new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.NoAnsi,
            ShowProgress = true,
            ShowActiveTests = true,
            ShowAssemblyStartAndComplete = false,
            HeartbeatSilenceThreshold = TimeSpan.FromSeconds(5),
            SlowTestThreshold = TimeSpan.FromSeconds(1),
        });
        var stopwatch = new Mock<IStopwatch>();
        stopwatch.SetupGet(clock => clock.Elapsed).Returns(() => TimeSpan.FromTicks(Interlocked.Read(ref elapsedTicks)));
        reporter.CreateStopwatch = () => stopwatch.Object;
        reporter.TestExecutionStarted(DateTimeOffset.UtcNow, 2, isDiscovery: false, isHelp: false, isRetry: false);

        StartModule("Enabled.dll", "enabled", "Enabled test", TimeSpan.FromSeconds(6));
        StartModule("Disabled.dll", "disabled", "Disabled test", TimeSpan.Zero);

        AdvanceTo(5);
        console.GetOutput().Should().Contain("running...").And.NotContain("[slow]");

        AdvanceTo(6);
        reporter.TestExecutionCompleted(DateTimeOffset.UtcNow, TestExitCode.Success);
        string output = console.GetOutput();
        output.Should().Contain("[slow] still running after 6s: Enabled test");
        output.Split(Environment.NewLine).Should().NotContain(line => line.Contains("[slow]") && line.Contains("Disabled test"));

        void StartModule(string assembly, string executionId, string test, TimeSpan threshold)
        {
            reporter.AssemblyRunStarted(assembly, "net11.0", "x64", executionId, "instance", attemptNumber: null,
                settings: TestApplicationSettings.Default with { SlowTestThreshold = threshold });
            reporter.TestInProgress(assembly, "net11.0", "x64", executionId, "instance", "test", test);
        }

        void AdvanceTo(int seconds)
        {
            Interlocked.Exchange(ref elapsedTicks, TimeSpan.FromSeconds(seconds).Ticks);
            reporter.RefreshProgress();
        }
    }

    [TestMethod]
    [DataRow(TestExitCode.Success, true, TestExitCode.TestSessionAborted)]
    [DataRow(TestExitCode.Success, false, TestExitCode.Success)]
    [DataRow(TestExitCode.GenericFailure, true, TestExitCode.GenericFailure)]
    public void GetExitCodeForReporting_UsesAbortedForCancelledSuccessfulRun(
        int exitCode,
        bool cancellationRequested,
        int expectedExitCode)
        => MicrosoftTestingPlatformTestCommand.GetExitCodeForReporting(exitCode, cancellationRequested)
            .Should().Be(expectedExitCode);

    [TestMethod]
    [DataRow("foot", true)]
    [DataRow("foot-extra", true)]
    [DataRow("wezterm", true)]
    [DataRow("wezterm-extra", true)]
    [DataRow("prefix-foot", false)]
    [DataRow("WEZTERM", false)]
    [DataRow("xterm-256color", true)]
    [DataRow("not-xterm", false)]
    [DataRow("rxvt-unicode", true)]
    [DataRow("screen-256color", true)]
    [DataRow("custom-tmux", true)]
    [DataRow("custom-alacritty", true)]
    [DataRow("eterm", true)]
    [DataRow("eterm-color", false)]
    [DataRow("eterm-color-ansi", true)]
    [DataRow("dumb", false)]
    [DataRow("", false)]
    [DataRow(null, false)]
    public void AnsiDetection_RecognizesSupportedTerminals(string? termType, bool expected)
    {
        Microsoft.DotNet.Cli.Commands.Test.Terminal.AnsiDetector.IsAnsiSupported(termType).Should().Be(expected);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void ModuleIdentity_AppendsNormalizedLabelAsOneString(bool trailingSpace)
    {
        var terminal = new Mock<ITerminal>();
        string path = new string('a', 200) + "\nTests.dll";

        TerminalTestReporter.AppendModuleIdentity(
            terminal.Object, path, "net9.0\t", "x64", null, static (assembly, _) => assembly, trailingSpace);

        terminal.Verify(t => t.Append($"[{new string('a', 200)}\u240aTests.dll net9.0\u2409|x64]"), Times.Once);
        terminal.Verify(t => t.Append(It.IsAny<string>()), Times.Once);
        terminal.Verify(t => t.Append(It.IsAny<char>()), trailingSpace ? Times.Once : Times.Never);
        terminal.Verify(t => t.Append(' '), trailingSpace ? Times.Once : Times.Never);
    }

    [TestMethod]
    public void ModuleIdentity_WithoutFramework_AppendsUnmodifiedLabelAsOneString()
    {
        var terminal = new Mock<ITerminal>();

        TerminalTestReporter.AppendModuleIdentity(terminal.Object, "Tests.dll", null, null, null, null, trailingSpace: false);

        terminal.Verify(t => t.Append("[Tests.dll]"), Times.Once);
        terminal.Verify(t => t.Append(It.IsAny<string>()), Times.Once);
        terminal.Verify(t => t.Append(It.IsAny<char>()), Times.Never);
    }

    [TestMethod]
    public void ContextualSummary_ClearsIncompleteModuleStateBetweenRuns()
    {
        var console = new CapturingConsole();
        using var reporter = new TerminalTestReporter(console, new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.NoAnsi,
            ContextualModuleOutput = true,
        });
        reporter.TestExecutionStarted(DateTimeOffset.UtcNow, 1, false, false, false);
        reporter.MarkModuleExecutionIncomplete();
        reporter.TestExecutionCompleted(DateTimeOffset.UtcNow, TestExitCode.GenericFailure);
        reporter.TestExecutionStarted(DateTimeOffset.UtcNow, 1, false, false, false);
        reporter.AssemblyRunStarted("Successful.dll", "net9.0", "x64", "success", "instance");
        reporter.AssemblyRunCompleted("success", 0, null, null);
        reporter.TestExecutionCompleted(DateTimeOffset.UtcNow, TestExitCode.Success);

        console.GetOutput().Should().Contain("##[group]Test run summary:" + Environment.NewLine)
            .And.Contain("##[group]Test run summary: 1 passed, 0 failed");
    }

    [TestMethod]
    [DataRow(40, false)]
    [DataRow(80, true)]
    [DataRow(120, true)]
    public void AnsiProgress_PrioritizesTargetAndArchitectureOverRuntime(int width, bool showsRuntime)
    {
        var console = new CapturingConsole();
        var terminal = new AnsiTerminal(console, baseDirectory: null);
        IStopwatch clock = Mock.Of<IStopwatch>(stopwatch => stopwatch.Elapsed == TimeSpan.FromSeconds(1));
        var progress = new TestProgressState(
            1, "Tests.exe", "net472", "x64", clock, false, runtimeFramework: "net481");
        var frame = new AnsiTerminalTestProgressFrame(width, 30);
        var line = new AnsiTerminalTestProgressFrame.RenderedProgressItem(1, 0);

        terminal.StartUpdate();
        frame.AppendTestWorkerProgress(progress, line, terminal);
        terminal.StopUpdate();

        string output = StripAnsi(console.GetOutput());
        output.Should().Contain(showsRuntime ? "(net472|x64, runtime: net481)" : "(net472|x64)");
        output.Length.Should().BeLessThanOrEqualTo(width);
        if (!showsRuntime)
        {
            output.Should().NotContain("runtime:");
        }

        Console.WriteLine($"Actual ANSI renderer, width={width}, visible length={output.Length}: {output}");
    }

    [TestMethod]
    public void AnsiProgress_TruncatesLongAssemblyNameBeforeDroppingPrimaryIdentity()
    {
        var console = new CapturingConsole();
        var terminal = new AnsiTerminal(console, baseDirectory: null);
        IStopwatch clock = Mock.Of<IStopwatch>(stopwatch => stopwatch.Elapsed == TimeSpan.FromSeconds(1));
        var progress = new TestProgressState(
            1, "Very.Long.Test.Assembly.Name.That.Must.Not.Hide.Target.exe", "net472", "x64",
            clock, false, runtimeFramework: "net481");
        var frame = new AnsiTerminalTestProgressFrame(40, 30);
        var line = new AnsiTerminalTestProgressFrame.RenderedProgressItem(1, 0);

        terminal.StartUpdate();
        frame.AppendTestWorkerProgress(progress, line, terminal);
        terminal.StopUpdate();

        string output = StripAnsi(console.GetOutput());
        output.Should().Contain("...").And.Contain("(net472|x64)").And.NotContain("runtime:");
        output.Length.Should().BeLessThanOrEqualTo(40);
        Console.WriteLine($"Actual ANSI renderer, width=40, long filename, visible length={output.Length}: {output}");
    }

    [TestMethod]
    public void SimpleProgress_PreservesTargetAndSeparateRuntime()
    {
        var console = new CapturingConsole();
        var terminal = new NonAnsiTerminal(console);
        var progress = new TestProgressState(
            1, "Tests.exe", "net472", "x64", Mock.Of<IStopwatch>(), false, runtimeFramework: "net481");

        terminal.RenderProgress([progress]);

        console.GetOutput().Should().Contain("Tests.exe (net472|x64, runtime: net481)");
    }

    [TestMethod]
    public void CompletionAndErrorRecap_PreserveRuntimeWithoutMixingMultiTargetedIdentities()
    {
        var console = new CapturingConsole();
        using var reporter = new TerminalTestReporter(console, new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.NoAnsi,
            ShowAssembly = true,
            ShowAssemblyStartAndComplete = true,
        });
        reporter.TestExecutionStarted(DateTimeOffset.UtcNow, 2, false, false, false);
        reporter.AssemblyRunStarted("Tests.exe", "net472", "x64", "net472", "first", attemptNumber: null, runtimeFramework: "net481");
        reporter.AssemblyRunCompleted("net472", 7, "crash context", null);
        reporter.AssemblyRunStarted("Tests.exe", "net481", "x86", "net481", "first", attemptNumber: null, runtimeFramework: "net481");
        reporter.AssemblyRunCompleted("net481", 0, null, null);

        reporter.TestExecutionCompleted(DateTimeOffset.UtcNow, 7);

        string output = console.GetOutput();
        GetAssemblySummaryLine(output, "Tests.exe").Should().Contain("(net472|x64, runtime: net481)");
        output.Should().Contain("Tests.exe (net481|x86)").And.NotContain("(net481|x86, runtime:");
        string recap = output[output.IndexOf("Errored assemblies:", StringComparison.Ordinal)..];
        recap.Should().Contain("Tests.exe (net472|x64, runtime: net481)").And.Contain("crash context");
    }

    [TestMethod]
    public void AssemblyRunStarted_PositionalDefaultStillBindsToLegacyAttemptOverload()
    {
        using var reporter = new TerminalTestReporter(new CapturingConsole(), new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.NoAnsi,
        });
        reporter.TestExecutionStarted(DateTimeOffset.UtcNow, 1, false, false, false);

        Assert.ThrowsExactly<ArgumentOutOfRangeException>(
            () => reporter.AssemblyRunStarted("Legacy.dll", "net9.0", "x64", "execution", "instance", default));
    }

    [TestMethod]
    [DataRow(0)]
    [DataRow(2)]
    [DataRow(8)]
    [DataRow(9)]
    [DataRow(15)]
    public void CreateRunSummary_UsesFinalPolicyAndLogicalLiveResults(int exitCode)
    {
        using var reporter = new TerminalTestReporter(new CapturingConsole(), new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.NoAnsi,
        });
        DateTimeOffset startTime = DateTimeOffset.UtcNow;
        reporter.TestExecutionStarted(startTime, 2, false, false, true);
        reporter.AssemblyRunStarted("Retry.dll", "net9.0", "x64", "retry", "first");
        ReportTest(reporter, "Retry.dll", "retry", "first", "flaky", TestOutcome.Fail, TimeSpan.FromSeconds(20));
        reporter.AssemblyRunStarted("Retry.dll", "net9.0", "x64", "retry", "second");
        ReportTest(reporter, "Retry.dll", "retry", "second", "flaky", TestOutcome.Passed, TimeSpan.FromSeconds(20));
        reporter.AssemblyRunCompleted("retry", 0, null, null);
        reporter.AssemblyRunStarted("Mixed.dll", "net9.0", "x64", "mixed", "instance");
        ReportTest(reporter, "Mixed.dll", "mixed", "instance", "failed", TestOutcome.Fail);
        ReportTest(reporter, "Mixed.dll", "mixed", "instance", "skipped", TestOutcome.Skipped);
        reporter.AssemblyRunCompleted("mixed", 2, null, null);

        ArtifactPostProcessingRunSummary summary = reporter.CreateRunSummary(
            startTime.AddSeconds(3), exitCode, testModuleCount: 3);

        summary.Should().Be(new ArtifactPostProcessingRunSummary(3, 1, 1, 1, TimeSpan.FromSeconds(3), exitCode, 3),
            "retries are logical results, duration is wall time, and absent fragments do not remove selected modules");
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void CompactSummary_PutsFailuresBeforeArtifactsWithoutRepeatingCompletedSuccesses(bool showCompletion)
    {
        var console = new CapturingConsole();
        using var reporter = new TerminalTestReporter(console, new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.NoAnsi,
            ShowAssembly = true,
            ShowAssemblyStartAndComplete = showCompletion,
        });
        reporter.TestExecutionStarted(DateTimeOffset.UtcNow, 2, false, false, false);
        reporter.AssemblyRunStarted("Successful.dll", "net9.0", "x64", "success", "instance");
        ReportTest(reporter, "Successful.dll", "success", "instance", "passed", TestOutcome.Passed);
        reporter.AssemblyRunCompleted("success", 0, null, null);
        reporter.AssemblyRunStarted("Crashed.dll", "net9.0", "x64", "crash", "instance");
        reporter.AssemblyRunCompleted("crash", 7, "host crash context", null);
        reporter.ArtifactAdded(false, "Successful.dll", "net9.0", "x64", "success", null, "original.trx");
        reporter.ArtifactAdded(false, "Successful.dll", "net9.0", "x64", "success", null, "coverage.cobertura");
        reporter.ArtifactAdded(true, "Crashed.dll", "net9.0", "x64", "crash", null, "crash.dmp");

        reporter.TestExecutionCompleted(DateTimeOffset.UtcNow, 7);

        string output = console.GetOutput();
        string summary = output[output.IndexOf("Test run summary:", StringComparison.Ordinal)..];
        summary.IndexOf("failed: 0", StringComparison.Ordinal).Should().BeLessThan(summary.IndexOf("original.trx", StringComparison.Ordinal));
        summary.IndexOf("Errored assemblies:", StringComparison.Ordinal).Should().BeLessThan(summary.IndexOf("original.trx", StringComparison.Ordinal));
        summary.Should().Contain("Crashed.dll").And.Contain("host crash context");
        summary.Should().Contain("In process file artifacts produced: 2")
            .And.Contain("Out of process file artifacts produced: 1");
        if (showCompletion)
        {
            summary.Should().NotContain("Successful.dll");
        }
        else
        {
            summary.Should().Contain("Successful.dll");
        }
    }

    [TestMethod]
    public void AnsiTerminal_StopUpdate_WritesStringBuilder()
    {
        var console = new Mock<IConsole>(MockBehavior.Strict);
        console.Setup(c => c.Write(It.IsAny<StringBuilder>()));
        var terminal = new AnsiTerminal(console.Object, baseDirectory: null);

        terminal.StartUpdate();
        terminal.Append("batched output");
        terminal.StopUpdate();

        console.Verify(c => c.Write(It.Is<StringBuilder>(builder => builder.ToString() == "batched output")), Times.Once);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void AssemblyRunNotSelected_WritesNeutralStatusWithoutCountingTests(bool showAssembly)
    {
        var console = new CapturingConsole();
        using var reporter = new TerminalTestReporter(console, new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.SimpleAnsi,
            ShowAssembly = showAssembly,
        });
        reporter.TestExecutionStarted(DateTimeOffset.UtcNow, workerCount: 1, isDiscovery: false, isHelp: false, isRetry: false);

        const string assembly = "Affected.Tests.dll";
        reporter.AssemblyRunNotSelected(assembly, targetFramework: "net9.0", architecture: "x64");

        string output = console.GetOutput();
        output.Should().Contain($"{AnsiCodes.CSI}{(int)TerminalColor.Default}{AnsiCodes.SetColor}");
        StripAnsi(output).Should().Contain(CliCommandStrings.NoAffectedTestsSelected);
        if (showAssembly)
        {
            StripAnsi(output).Should().Contain($"{assembly} (net9.0|x64)");
        }
        else
        {
            StripAnsi(output).Should().NotContain(assembly);
        }

        StripAnsi(output).Should().NotContain("passed").And.NotContain("skipped").And.NotContain("[+");
        reporter.TotalTests.Should().Be(0);
        reporter.SkippedTests.Should().Be(0);
        reporter.HasHandshakeFailure.Should().BeFalse();
    }

    [TestMethod]
    [DataRow(true, false, false)]
    [DataRow(false, true, false)]
    [DataRow(false, false, true)]
    public void AssemblyRunNotSelected_WhenHelpDiscoveryOrCancellation_WritesNothing(
        bool isHelp, bool isDiscovery, bool isCancelled)
    {
        var console = new CapturingConsole();
        using var reporter = new TerminalTestReporter(console, new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.SimpleAnsi,
            ShowAssembly = true,
        });
        reporter.TestExecutionStarted(DateTimeOffset.UtcNow, workerCount: 1, isDiscovery, isHelp, isRetry: false);
        if (isCancelled)
        {
            reporter.MarkCancelled();
        }

        reporter.AssemblyRunNotSelected("Affected.Tests.dll", targetFramework: "net9.0", architecture: "x64");

        console.GetOutput().Should().BeEmpty();
    }

    /// <summary>
    /// Regression test for https://github.com/dotnet/sdk/issues/51608: if a test host process exits
    /// before the test session was ever started (so the execution id is never registered with the
    /// reporter), AssemblyRunCompleted must not throw KeyNotFoundException — it must surface the
    /// exit as a handshake failure instead.
    ///
    /// This is a defensive unit test: under the current TestApplicationHandler routing this branch
    /// is unreachable, so it cannot be exercised end-to-end. End-to-end coverage of the recap
    /// behavior triggered when handshake failures are reported lives in
    /// <c>GivenDotnetTestRunsConsoleAppWithoutHandshake</c>.
    /// </summary>
    [TestMethod]
    public void AssemblyRunCompleted_WhenExecutionIdUnknown_DoesNotThrowAndReportsHandshakeFailure()
    {
        var console = new Mock<IConsole>(MockBehavior.Loose);
        console.SetupGet(c => c.IsOutputRedirected).Returns(true);
        console.SetupGet(c => c.BufferWidth).Returns(120);
        console.SetupGet(c => c.BufferHeight).Returns(30);
        console.Setup(c => c.GetForegroundColor()).Returns(ConsoleColor.Gray);
        console.Setup(c => c.GetBackgroundColor()).Returns(ConsoleColor.Black);

        var options = new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.SimpleAnsi,
            ShowProgress = false,
        };

        using var reporter = new TerminalTestReporter(console.Object, options);

        Action act = () => reporter.AssemblyRunCompleted(
            executionId: "never-registered",
            exitCode: 1,
            outputData: "stdout",
            errorData: "stderr");

        act.Should().NotThrow();
        reporter.HasHandshakeFailure.Should().BeTrue();
    }

    /// <summary>
    /// Regression test for https://github.com/dotnet/sdk/issues/52128: the mid-stream per-assembly
    /// summary printed when an assembly completes (ShowAssembly + ShowAssemblyStartAndComplete)
    /// must include the per-assembly counts in the same compact bracketed form used by the
    /// in-progress indicator. Tests use <see cref="AnsiMode.SimpleAnsi"/> which routes through
    /// <c>SimpleTerminal</c>, so the expected glyphs are the ASCII variants
    /// <c>[+P/xF/?S]</c> (mirroring <c>SimpleTerminal.RenderProgress</c>). The full-ANSI path
    /// uses <c>[✓P/xF/↓S]</c> and is exercised end-to-end by acceptance tests.
    /// </summary>
    [TestMethod]
    public void AssemblyRunCompleted_WithShowAssemblyStartAndComplete_PrintsPerAssemblyCounts()
    {
        var capturingConsole = new CapturingConsole();

        var options = new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.SimpleAnsi,
            ShowProgress = false,
            ShowAssembly = true,
            ShowAssemblyStartAndComplete = true,
        };

        using var reporter = new TerminalTestReporter(capturingConsole, options);

        reporter.TestExecutionStarted(DateTimeOffset.UtcNow, workerCount: 1, isDiscovery: false, isHelp: false, isRetry: false);

        const string assembly = "/repo/bin/Debug/net9.0/MyTests.dll";
        const string executionId = "exec-1";

        reporter.AssemblyRunStarted(assembly, targetFramework: "net9.0", architecture: "x64", executionId, instanceId: "inst-1");

        ReportTest(reporter, assembly, executionId, instanceId: "inst-1", testUid: "t-pass-1", TestOutcome.Passed);
        ReportTest(reporter, assembly, executionId, instanceId: "inst-1", testUid: "t-pass-2", TestOutcome.Passed);
        ReportTest(reporter, assembly, executionId, instanceId: "inst-1", testUid: "t-pass-3", TestOutcome.Passed);
        ReportTest(reporter, assembly, executionId, instanceId: "inst-1", testUid: "t-skip-1", TestOutcome.Skipped);

        reporter.AssemblyRunCompleted(executionId, exitCode: 0, outputData: null, errorData: null);

        string assemblyLine = GetAssemblySummaryLine(capturingConsole.GetOutput(), assembly);
        assemblyLine.Should().Contain("[+3/x0/?1]");
    }

    /// <summary>
    /// In the final test-run summary, when more than one assembly ran, each assembly entry
    /// must include its own per-assembly counts in the compact bracketed form
    /// (https://github.com/dotnet/sdk/issues/52128). See the note on
    /// <see cref="AssemblyRunCompleted_WithShowAssemblyStartAndComplete_PrintsPerAssemblyCounts"/>
    /// for why the SimpleAnsi (ASCII) variant is asserted here.
    /// </summary>
    [TestMethod]
    public void TestExecutionCompleted_WithMultipleAssemblies_PrintsPerAssemblyCountsInSummary()
    {
        var capturingConsole = new CapturingConsole();

        var options = new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.SimpleAnsi,
            ShowProgress = false,
            ShowAssembly = true,
            // Suppress mid-stream per-assembly lines so we can assert against the final summary only.
            ShowAssemblyStartAndComplete = false,
        };

        using var reporter = new TerminalTestReporter(capturingConsole, options);

        reporter.TestExecutionStarted(DateTimeOffset.UtcNow, workerCount: 2, isDiscovery: false, isHelp: false, isRetry: false);

        const string assemblyA = "/repo/bin/Debug/net9.0/A.Tests.dll";
        const string assemblyB = "/repo/bin/Debug/net9.0/B.Tests.dll";

        reporter.AssemblyRunStarted(assemblyA, "net9.0", "x64", executionId: "exec-A", instanceId: "inst-A");
        reporter.AssemblyRunStarted(assemblyB, "net9.0", "x64", executionId: "exec-B", instanceId: "inst-B");

        // Assembly A: 2 passed, 1 failed, 0 skipped.
        ReportTest(reporter, assemblyA, executionId: "exec-A", instanceId: "inst-A", testUid: "a-1", TestOutcome.Passed);
        ReportTest(reporter, assemblyA, executionId: "exec-A", instanceId: "inst-A", testUid: "a-2", TestOutcome.Passed);
        ReportTest(reporter, assemblyA, executionId: "exec-A", instanceId: "inst-A", testUid: "a-3", TestOutcome.Fail);

        // Assembly B: 5 passed, 0 failed, 2 skipped.
        ReportTest(reporter, assemblyB, executionId: "exec-B", instanceId: "inst-B", testUid: "b-1", TestOutcome.Passed);
        ReportTest(reporter, assemblyB, executionId: "exec-B", instanceId: "inst-B", testUid: "b-2", TestOutcome.Passed);
        ReportTest(reporter, assemblyB, executionId: "exec-B", instanceId: "inst-B", testUid: "b-3", TestOutcome.Passed);
        ReportTest(reporter, assemblyB, executionId: "exec-B", instanceId: "inst-B", testUid: "b-4", TestOutcome.Passed);
        ReportTest(reporter, assemblyB, executionId: "exec-B", instanceId: "inst-B", testUid: "b-5", TestOutcome.Passed);
        ReportTest(reporter, assemblyB, executionId: "exec-B", instanceId: "inst-B", testUid: "b-6", TestOutcome.Skipped);
        ReportTest(reporter, assemblyB, executionId: "exec-B", instanceId: "inst-B", testUid: "b-7", TestOutcome.Skipped);

        reporter.AssemblyRunCompleted(executionId: "exec-A", exitCode: 1, outputData: null, errorData: null);
        reporter.AssemblyRunCompleted(executionId: "exec-B", exitCode: 0, outputData: null, errorData: null);

        reporter.TestExecutionCompleted(DateTimeOffset.UtcNow, exitCode: 1);

        string output = capturingConsole.GetOutput();

        GetAssemblySummaryLine(output, assemblyA).Should().Contain("[+2/x1/?0]");
        GetAssemblySummaryLine(output, assemblyB).Should().Contain("[+5/x0/?2]");
    }

    [TestMethod]
    public void TestExecutionCompleted_WithZeroTestsAndPassingAssemblies_PrintsPassedSummary()
    {
        var capturingConsole = new CapturingConsole();

        var options = new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.SimpleAnsi,
            ShowProgress = false,
            ShowAssembly = true,
            ShowAssemblyStartAndComplete = false,
        };

        using var reporter = new TerminalTestReporter(capturingConsole, options);

        reporter.TestExecutionStarted(DateTimeOffset.UtcNow, workerCount: 2, isDiscovery: false, isHelp: false, isRetry: false);

        const string emptyAssembly = "/repo/bin/Debug/net9.0/Empty.Tests.dll";
        const string passingAssembly = "/repo/bin/Debug/net9.0/Passing.Tests.dll";

        reporter.AssemblyRunStarted(emptyAssembly, "net9.0", "x64", executionId: "exec-empty", instanceId: "inst-empty");
        reporter.AssemblyRunStarted(passingAssembly, "net9.0", "x64", executionId: "exec-passing", instanceId: "inst-passing");
        ReportTest(reporter, passingAssembly, executionId: "exec-passing", instanceId: "inst-passing", testUid: "passing-1", TestOutcome.Passed);

        reporter.AssemblyRunCompleted(executionId: "exec-empty", exitCode: TestExitCode.ZeroTests, outputData: null, errorData: null);
        reporter.AssemblyRunCompleted(executionId: "exec-passing", exitCode: TestExitCode.Success, outputData: null, errorData: null);
        reporter.TestExecutionCompleted(DateTimeOffset.UtcNow, exitCode: TestExitCode.Success);

        string output = StripAnsi(capturingConsole.GetOutput());
        output.Should().Contain("Test run summary: Passed!");
        GetAssemblySummaryLine(output, emptyAssembly).Should().Contain("Zero tests ran");
        output.Should().NotContain("error:");
    }

    [TestMethod]
    public void TestExecutionCompleted_WithAllowedZeroTests_PrintsPassingAssemblyAndNeutralRunSummary()
    {
        var capturingConsole = new CapturingConsole();
        var options = new TerminalTestReporterOptions
        {
            AllowZeroTests = true,
            AnsiMode = AnsiMode.SimpleAnsi,
            ShowProgress = false,
            ShowAssembly = true,
            ShowAssemblyStartAndComplete = true,
        };

        using var reporter = new TerminalTestReporter(capturingConsole, options);
        reporter.TestExecutionStarted(DateTimeOffset.UtcNow, workerCount: 1, isDiscovery: false, isHelp: false, isRetry: false);

        const string assembly = "/repo/bin/Debug/net9.0/Affected.Tests.dll";
        reporter.AssemblyRunStarted(assembly, "net9.0", "x64", executionId: "exec-empty", instanceId: "inst-empty");
        reporter.AssemblyRunCompleted(
            executionId: "exec-empty",
            exitCode: Microsoft.DotNet.Cli.Commands.Test.ExitCode.ZeroTests,
            outputData: null,
            errorData: null);
        reporter.TestExecutionCompleted(DateTimeOffset.UtcNow, exitCode: Microsoft.DotNet.Cli.Commands.Test.ExitCode.Success);

        string output = StripAnsi(capturingConsole.GetOutput());
        output.Should().Contain("Test run summary: Zero tests ran");
        GetAssemblySummaryLine(output, assembly).Should().Contain("passed");
        output.Should().NotContain("Test run summary: Passed!");
        output.Should().NotContain("Test run returned non-zero exit code");
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void TestExecutionCompleted_WithSuccessfulZeroTests_PrintsNeutralSummary(bool allowZeroTests)
    {
        var console = new CapturingConsole();
        using var reporter = new TerminalTestReporter(console, new TerminalTestReporterOptions
        {
            AllowZeroTests = allowZeroTests,
            AnsiMode = AnsiMode.SimpleAnsi,
        });
        reporter.TestExecutionStarted(DateTimeOffset.UtcNow, workerCount: 1, isDiscovery: false, isHelp: false, isRetry: false);

        reporter.TestExecutionCompleted(DateTimeOffset.UtcNow, exitCode: TestExitCode.Success);

        string summary = $"{CliCommandStrings.TestRunSummary} {CliCommandStrings.ZeroTestsRan}";
        string output = console.GetOutput();
        output.Should().Contain($"{AnsiCodes.CSI}{(int)TerminalColor.Default}{AnsiCodes.SetColor}{summary}");
        output.Should().NotContain($"{AnsiCodes.CSI}{(int)TerminalColor.DarkGreen}{AnsiCodes.SetColor}{summary}");
        StripAnsi(output).Should().NotContain("Test run summary: Passed!");
    }

    [TestMethod]
    [DataRow(TestExitCode.Success, "Passed!")]
    [DataRow(TestExitCode.ZeroTests, "Zero tests ran")]
    public void TestExecutionCompleted_WithAllSelectedTestsSkipped_MatchesFinalExitCode(
        int exitCode,
        string expectedSummary)
    {
        var capturingConsole = new CapturingConsole();
        var options = new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.SimpleAnsi,
            ShowProgress = false,
            ShowAssembly = true,
            ShowAssemblyStartAndComplete = false,
        };

        using var reporter = new TerminalTestReporter(capturingConsole, options);
        reporter.TestExecutionStarted(DateTimeOffset.UtcNow, workerCount: 1, isDiscovery: false, isHelp: false, isRetry: false);

        const string assembly = "/repo/bin/Debug/net9.0/Affected.Tests.dll";
        reporter.AssemblyRunStarted(assembly, "net9.0", "x64", executionId: "exec-skipped", instanceId: "inst-skipped");
        ReportTest(reporter, assembly, executionId: "exec-skipped", instanceId: "inst-skipped", testUid: "skipped-1", TestOutcome.Skipped);
        reporter.AssemblyRunCompleted(
            executionId: "exec-skipped",
            exitCode: Microsoft.DotNet.Cli.Commands.Test.ExitCode.Success,
            outputData: null,
            errorData: null);
        reporter.TestExecutionCompleted(DateTimeOffset.UtcNow, exitCode);

        StripAnsi(capturingConsole.GetOutput()).Should().Contain($"Test run summary: {expectedSummary}");
    }

    [TestMethod]
    [DataRow(TestExitCode.GenericFailure)]
    [DataRow(TestExitCode.TestAdapterTestSessionFailure)]
    public void TestExecutionCompleted_WithAllowedZeroTestsAndUnexpectedNonZeroExit_PrintsFailedSummary(int exitCode)
    {
        var capturingConsole = new CapturingConsole();
        var options = new TerminalTestReporterOptions
        {
            AllowZeroTests = true,
            AnsiMode = AnsiMode.SimpleAnsi,
            ShowProgress = false,
        };

        using var reporter = new TerminalTestReporter(capturingConsole, options);
        reporter.TestExecutionStarted(DateTimeOffset.UtcNow, workerCount: 1, isDiscovery: false, isHelp: false, isRetry: false);
        reporter.TestExecutionCompleted(
            DateTimeOffset.UtcNow,
            exitCode);

        StripAnsi(capturingConsole.GetOutput()).Should().Contain("Test run summary: Failed!");
    }

    [TestMethod]
    public void TestExecutionCompleted_WithTestSessionFailureAndPassingTests_PrintsFailedSummary()
    {
        var console = new CapturingConsole();
        using var reporter = new TerminalTestReporter(console, new TerminalTestReporterOptions
        {
            AllowZeroTests = true,
            AnsiMode = AnsiMode.SimpleAnsi,
        });
        reporter.TestExecutionStarted(DateTimeOffset.UtcNow, workerCount: 1, isDiscovery: false, isHelp: false, isRetry: false);
        const string assembly = "SessionFailure.Tests.dll";
        reporter.AssemblyRunStarted(assembly, "net9.0", "x64", executionId: "exec-1", instanceId: "inst-1");
        ReportTest(reporter, assembly, executionId: "exec-1", instanceId: "inst-1", testUid: "passed-1", TestOutcome.Passed);
        reporter.AssemblyRunCompleted("exec-1", TestExitCode.TestAdapterTestSessionFailure, outputData: null, errorData: null);

        reporter.TestExecutionCompleted(DateTimeOffset.UtcNow, exitCode: TestExitCode.TestAdapterTestSessionFailure);

        string output = console.GetOutput();
        string summary = $"{CliCommandStrings.TestRunSummary} {CliCommandStrings.Failed}!";
        output.Should().Contain($"{AnsiCodes.CSI}{(int)TerminalColor.DarkRed}{AnsiCodes.SetColor}{summary}");
        StripAnsi(output).Should().Contain("failed: 0").And.NotContain("Test run summary: Passed!");
    }

    [TestMethod]
    public void TestExecutionCompleted_WithForwardedMinimumExpectedTestsViolation_PrintsGenericFailure()
    {
        var capturingConsole = new CapturingConsole();
        var options = new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.SimpleAnsi,
            ShowProgress = false,
        };

        using var reporter = new TerminalTestReporter(capturingConsole, options);
        reporter.TestExecutionStarted(DateTimeOffset.UtcNow, workerCount: 1, isDiscovery: false, isHelp: false, isRetry: false);
        reporter.TestExecutionCompleted(
            DateTimeOffset.UtcNow,
            exitCode: Microsoft.DotNet.Cli.Commands.Test.ExitCode.MinimumExpectedTestsPolicyViolation);

        string output = StripAnsi(capturingConsole.GetOutput());
        output.Should().Contain("Test run summary: Failed!");
        output.Should().NotContain("minimum expected 0");
    }

    [TestMethod]
    [DataRow(false, "Test run completed with non-success exit code: 5. The command-line arguments are invalid.")]
    [DataRow(true, "Test discovery completed with non-success exit code: 5. The command-line arguments are invalid.")]
    public void TestExecutionCompleted_WithKnownExitCode_PrintsDescription(bool isDiscovery, string expected)
    {
        var capturingConsole = new CapturingConsole();
        using var reporter = new TerminalTestReporter(capturingConsole, new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.SimpleAnsi,
            ShowProgress = false,
        });

        reporter.TestExecutionStarted(DateTimeOffset.UtcNow, workerCount: 1, isDiscovery, isHelp: false, isRetry: false);
        reporter.TestExecutionCompleted(DateTimeOffset.UtcNow, exitCode: TestExitCode.InvalidCommandLine);

        StripAnsi(capturingConsole.GetOutput()).Should().Contain(expected);
    }

    [TestMethod]
    public void TestExecutionCompleted_WithMixedOutcomes_ColorizesSkippedCount()
    {
        var capturingConsole = new CapturingConsole();
        using var reporter = new TerminalTestReporter(capturingConsole, new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.SimpleAnsi,
            ShowProgress = false,
            ShowTestResults = TestResultVisibility.None,
        });

        const string assembly = "/repo/bin/Debug/net9.0/Mixed.Tests.dll";
        const string executionId = "exec-mixed";
        reporter.TestExecutionStarted(DateTimeOffset.UtcNow, workerCount: 1, isDiscovery: false, isHelp: false, isRetry: false);
        reporter.AssemblyRunStarted(assembly, "net9.0", "x64", executionId, instanceId: "inst-1");
        ReportTest(reporter, assembly, executionId, instanceId: "inst-1", testUid: "passed", TestOutcome.Passed);
        ReportTest(reporter, assembly, executionId, instanceId: "inst-1", testUid: "skipped", TestOutcome.Skipped);
        reporter.AssemblyRunCompleted(executionId, exitCode: 0, outputData: null, errorData: null);
        reporter.TestExecutionCompleted(DateTimeOffset.UtcNow, exitCode: 0);

        capturingConsole.GetOutput().Should().Contain($"{AnsiCodes.CSI}{(int)TerminalColor.DarkYellow}{AnsiCodes.SetColor}  skipped: 1");
    }

    [TestMethod]
    public void TestCompleted_OnlyRendersSelectedOutcomes()
    {
        var capturingConsole = new CapturingConsole();
        using var reporter = new TerminalTestReporter(capturingConsole, new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.SimpleAnsi,
            ShowProgress = false,
            ShowTestResults = TestResultVisibility.Failed | TestResultVisibility.Skipped,
        });

        const string assembly = "/repo/bin/Debug/net9.0/Filtered.Tests.dll";
        const string executionId = "exec-filtered";
        reporter.TestExecutionStarted(DateTimeOffset.UtcNow, workerCount: 1, isDiscovery: false, isHelp: false, isRetry: false);
        reporter.AssemblyRunStarted(assembly, "net9.0", "x64", executionId, instanceId: "inst-1");
        ReportTest(reporter, assembly, executionId, instanceId: "inst-1", testUid: "passed-test", TestOutcome.Passed);
        ReportTest(reporter, assembly, executionId, instanceId: "inst-1", testUid: "failed-test", TestOutcome.Fail);
        ReportTest(reporter, assembly, executionId, instanceId: "inst-1", testUid: "skipped-test", TestOutcome.Skipped);

        string output = StripAnsi(capturingConsole.GetOutput());
        output.Should().NotContain("passed-test");
        output.Should().Contain("failed-test");
        output.Should().Contain("skipped-test");
    }

    [TestMethod]
    [DataRow((int)TestOutcome.Passed, false)]
    [DataRow((int)TestOutcome.Skipped, false)]
    [DataRow((int)TestOutcome.Fail, true)]
    [DataRow((int)TestOutcome.Error, true)]
    [DataRow((int)TestOutcome.Timeout, true)]
    [DataRow((int)TestOutcome.Canceled, true)]
    public void TestCompleted_DefaultCapturedOutputOnlyShowsFailedTests(int outcome, bool showOutput)
    {
        var console = new CapturingConsole();
        using var reporter = new TerminalTestReporter(console, new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.SimpleAnsi,
        });
        reporter.TestExecutionStarted(DateTimeOffset.UtcNow, 1, false, false, false);
        reporter.AssemblyRunStarted("Tests.dll", "net9.0", "x64", "execution", "instance");

        ReportTest(reporter, "Tests.dll", "execution", "instance", "test-result",
            (TestOutcome)outcome, TimeSpan.FromMilliseconds(1), "captured stdout", "captured stderr");

        string output = StripAnsi(console.GetOutput());
        output.Should().Contain("test-result");
        AssertOutputStream(output, "captured stdout", CliCommandStrings.StandardOutput, showOutput);
        AssertOutputStream(output, "captured stderr", CliCommandStrings.StandardError, showOutput);
        reporter.TotalTests.Should().Be(1);
    }

    [TestMethod]
    [DataRow((int)TestOutcome.Passed, (int)OutputShowMode.All, (int)OutputShowMode.None, true, false)]
    [DataRow((int)TestOutcome.Fail, (int)OutputShowMode.All, (int)OutputShowMode.None, true, false)]
    [DataRow((int)TestOutcome.Passed, (int)OutputShowMode.None, (int)OutputShowMode.All, false, true)]
    [DataRow((int)TestOutcome.Fail, (int)OutputShowMode.None, (int)OutputShowMode.All, false, true)]
    [DataRow((int)TestOutcome.Fail, (int)OutputShowMode.None, (int)OutputShowMode.None, false, false)]
    public void TestCompleted_CapturedOutputOverridesAreIndependent(
        int outcome, int stdoutMode, int stderrMode, bool showStdout, bool showStderr)
    {
        var console = new CapturingConsole();
        using var reporter = new TerminalTestReporter(console, new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.SimpleAnsi,
            ShowStdout = (OutputShowMode)stdoutMode,
            ShowStderr = (OutputShowMode)stderrMode,
        });
        reporter.TestExecutionStarted(DateTimeOffset.UtcNow, 1, false, false, false);
        reporter.AssemblyRunStarted("Tests.dll", "net9.0", "x64", "execution", "instance");

        ReportTest(reporter, "Tests.dll", "execution", "instance", "test-result",
            (TestOutcome)outcome, TimeSpan.FromMilliseconds(1), "captured stdout", "captured stderr");

        string output = StripAnsi(console.GetOutput());
        output.Should().Contain("test-result");
        AssertOutputStream(output, "captured stdout", CliCommandStrings.StandardOutput, showStdout);
        AssertOutputStream(output, "captured stderr", CliCommandStrings.StandardError, showStderr);
        reporter.TotalTests.Should().Be(1);
    }

    [TestMethod]
    public void TestCompleted_CapturedOutputDoesNotOverrideResultVisibility()
    {
        var console = new CapturingConsole();
        using var reporter = new TerminalTestReporter(console, new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.SimpleAnsi,
            ShowTestResults = TestResultVisibility.None,
            ShowStdout = OutputShowMode.All,
            ShowStderr = OutputShowMode.All,
        });
        reporter.TestExecutionStarted(DateTimeOffset.UtcNow, 1, false, false, false);
        reporter.AssemblyRunStarted("Tests.dll", "net9.0", "x64", "execution", "instance");

        ReportTest(reporter, "Tests.dll", "execution", "instance", "hidden-result",
            TestOutcome.Fail, TimeSpan.FromMilliseconds(1), "captured stdout", "captured stderr");

        console.GetOutput().Should().BeEmpty();
        reporter.TotalTests.Should().Be(1);
    }

    [TestMethod]
    public void TestCompleted_CapturedOutputOverridesAreScopedToEachModule()
    {
        var console = new CapturingConsole();
        using var reporter = new TerminalTestReporter(console, new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.SimpleAnsi,
            ShowStdout = OutputShowMode.None,
            ShowStderr = OutputShowMode.None,
        });
        reporter.TestExecutionStarted(DateTimeOffset.UtcNow, 2, false, false, false);
        reporter.AssemblyRunStarted("First.dll", "net9.0", "x64", "first", "instance",
            attemptNumber: null,
            settings: CreateSettings(TestResultVisibility.Passed,
                showStdout: OutputShowMode.All, showStderr: OutputShowMode.None));
        reporter.AssemblyRunStarted("Second.dll", "net9.0", "x64", "second", "instance",
            attemptNumber: null,
            settings: CreateSettings(TestResultVisibility.Passed,
                showStdout: OutputShowMode.None, showStderr: OutputShowMode.All));

        ReportTest(reporter, "First.dll", "first", "instance", "first-result",
            TestOutcome.Passed, TimeSpan.FromMilliseconds(1), "first stdout", "first stderr");
        ReportTest(reporter, "Second.dll", "second", "instance", "second-result",
            TestOutcome.Passed, TimeSpan.FromMilliseconds(1), "second stdout", "second stderr");

        string output = StripAnsi(console.GetOutput());
        output.Should().Contain("first-result").And.Contain("first stdout").And.NotContain("first stderr");
        output.Should().Contain("second-result").And.Contain("second stderr").And.NotContain("second stdout");
        reporter.TotalTests.Should().Be(2);
    }

    [TestMethod]
    public void TestCompleted_WithDifferentPerAssemblyVisibility_HonorsEachModule()
    {
        var capturingConsole = new CapturingConsole();
        using var reporter = new TerminalTestReporter(capturingConsole, new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.SimpleAnsi,
            ShowProgress = false,
            ShowTestResults = TestResultVisibility.None,
        });

        reporter.TestExecutionStarted(DateTimeOffset.UtcNow, workerCount: 2, isDiscovery: false, isHelp: false, isRetry: false);
        reporter.AssemblyRunStarted(
            "/repo/PassedVisible.Tests.dll",
            "net9.0",
            "x64",
            executionId: "exec-passed",
            instanceId: "inst-passed",
            attemptNumber: null,
            settings: CreateSettings(TestResultVisibility.Passed));
        reporter.AssemblyRunStarted(
            "/repo/FailedVisible.Tests.dll",
            "net9.0",
            "x64",
            executionId: "exec-failed",
            instanceId: "inst-failed",
            attemptNumber: null,
            settings: CreateSettings(TestResultVisibility.Failed));

        ReportTest(reporter, "/repo/PassedVisible.Tests.dll", "exec-passed", "inst-passed", "shown-pass", TestOutcome.Passed);
        ReportTest(reporter, "/repo/PassedVisible.Tests.dll", "exec-passed", "inst-passed", "hidden-fail", TestOutcome.Fail);
        ReportTest(reporter, "/repo/FailedVisible.Tests.dll", "exec-failed", "inst-failed", "hidden-pass", TestOutcome.Passed);
        ReportTest(reporter, "/repo/FailedVisible.Tests.dll", "exec-failed", "inst-failed", "shown-fail", TestOutcome.Fail);

        string output = StripAnsi(capturingConsole.GetOutput());
        output.Should().Contain("shown-pass");
        output.Should().Contain("shown-fail");
        output.Should().NotContain("hidden-pass");
        output.Should().NotContain("hidden-fail");
    }

    [TestMethod]
    public void RetryRendering_IsScopedToTheConfiguredAssembly()
    {
        var capturingConsole = new CapturingConsole();
        using var reporter = new TerminalTestReporter(capturingConsole, new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.SimpleAnsi,
            ShowProgress = false,
            ShowAssembly = true,
            ShowAssemblyStartAndComplete = true,
            ShowTestResults = TestResultVisibility.Passed,
        });

        reporter.TestExecutionStarted(DateTimeOffset.UtcNow, workerCount: 2, isDiscovery: false, isHelp: false, isRetry: false);
        reporter.AssemblyRunStarted(
            "/repo/Retry.Tests.dll",
            "net9.0",
            "x64",
            executionId: "exec-retry",
            instanceId: "inst-retry",
            attemptNumber: 1,
            settings: CreateSettings(TestResultVisibility.Passed, legacyRetryEnabled: true));
        reporter.AssemblyRunStarted(
            "/repo/Normal.Tests.dll",
            "net9.0",
            "x64",
            executionId: "exec-normal",
            instanceId: "inst-normal",
            attemptNumber: 1,
            settings: CreateSettings(TestResultVisibility.Passed));

        ReportTest(reporter, "/repo/Retry.Tests.dll", "exec-retry", "inst-retry", "retry-test", TestOutcome.Passed);
        ReportTest(reporter, "/repo/Normal.Tests.dll", "exec-normal", "inst-normal", "normal-test", TestOutcome.Passed);

        string output = StripAnsi(capturingConsole.GetOutput());
        output.Should().Contain("(try 1) Running tests from /repo/Retry.Tests.dll");
        output.Should().NotContain("(try 1) Running tests from /repo/Normal.Tests.dll");
        output.Should().Contain("passed (try 1) retry-test");
        output.Should().Contain("passed normal-test");
        output.Should().NotContain("passed (try 1) normal-test");
    }

    /// <summary>
    /// When an assembly's tests were retried, the per-assembly summary should append a
    /// "/r{N}" segment to the compact counts block so users can tell the final counts came from retries.
    /// </summary>
    [TestMethod]
    public void AssemblyRunCompleted_WhenTestsWereRetried_ShowsRetriedCount()
    {
        var capturingConsole = new CapturingConsole();

        var options = new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.SimpleAnsi,
            ShowProgress = false,
            ShowAssembly = true,
            ShowAssemblyStartAndComplete = true,
        };

        using var reporter = new TerminalTestReporter(capturingConsole, options);

        reporter.TestExecutionStarted(DateTimeOffset.UtcNow, workerCount: 1, isDiscovery: false, isHelp: false, isRetry: true);

        const string assembly = "/repo/bin/Debug/net9.0/Flaky.Tests.dll";
        const string executionId = "exec-flaky";

        // Attempt 1: register the first instance and report a failure.
        reporter.AssemblyRunStarted(assembly, "net9.0", "x64", executionId, instanceId: "inst-1");
        ReportTest(reporter, assembly, executionId, instanceId: "inst-1", testUid: "flaky-1", TestOutcome.Fail);

        // Attempt 2: a new instance id triggers a retry; the failing test now passes.
        reporter.AssemblyRunStarted(assembly, "net9.0", "x64", executionId, instanceId: "inst-2");
        ReportTest(reporter, assembly, executionId, instanceId: "inst-2", testUid: "flaky-1", TestOutcome.Passed);

        reporter.AssemblyRunCompleted(executionId, exitCode: 0, outputData: null, errorData: null);

        string assemblyLine = GetAssemblySummaryLine(capturingConsole.GetOutput(), assembly);
        assemblyLine.Should().Contain("[+1/x0/?0/r1]");
    }

    [TestMethod]
    public void EnableRetry_BeforeFirstAssemblyRun_RendersTryOne()
    {
        var capturingConsole = new CapturingConsole();

        using var reporter = new TerminalTestReporter(capturingConsole, new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.SimpleAnsi,
            ShowProgress = false,
            ShowAssembly = true,
            ShowAssemblyStartAndComplete = true,
        });

        reporter.TestExecutionStarted(DateTimeOffset.UtcNow, workerCount: 1, isDiscovery: false, isHelp: false, isRetry: false);
        reporter.EnableRetry();
        reporter.AssemblyRunStarted(
            "/repo/bin/Debug/net9.0/Retry.Tests.dll",
            targetFramework: "net9.0",
            architecture: "x64",
            executionId: "exec-retry",
            instanceId: "inst-1",
            attemptNumber: 1);

        StripAnsi(capturingConsole.GetOutput()).Should().Contain("(try 1) Running tests from");
    }

    /// <summary>
    /// Output that fits within the summary budget must be echoed verbatim (no truncation marker).
    /// </summary>
    [TestMethod]
    public void TruncateOutputForSummary_WhenOutputIsSmall_ReturnsOutputUnchanged()
    {
        string output = string.Join(Environment.NewLine, Enumerable.Range(1, 10).Select(i => $"line {i}"));

        string? result = TerminalTestReporter.TruncateOutputForSummary(output);

        result.Should().Be(output);
    }

    /// <summary>
    /// Regression test for https://github.com/dotnet/sdk/issues/52297: when a failing test host dumps
    /// hundreds of lines (typically its full command-line help after an invalid argument), the summary
    /// must keep the head (where the actual error is) and the tail, collapse the middle, and note how
    /// many lines were omitted — instead of burying the error under a wall of noise.
    /// </summary>
    [TestMethod]
    public void TruncateOutputForSummary_WhenOutputIsLarge_KeepsHeadAndTailAndNotesOmittedCount()
    {
        // The error the user cares about is on the first line; the rest is help noise.
        var lines = new List<string> { "Option '--show-live-output' has invalid arguments: Invalid value 'true' (must be one of: 'on', 'off')" };
        lines.AddRange(Enumerable.Range(1, 699).Select(i => $"help line {i}"));
        string output = string.Join(Environment.NewLine, lines);

        string result = TerminalTestReporter.TruncateOutputForSummary(output)!;
        string[] resultLines = result.Split(Environment.NewLine);

        // Head is preserved so the invalid-argument error stays visible.
        result.Should().Contain("Option '--show-live-output' has invalid arguments");
        // Tail is preserved.
        result.Should().Contain("help line 699");
        // The bulk of the help noise in the middle is dropped.
        result.Should().NotContain("help line 350");
        // The omission is reported (700 total lines, 40 kept -> 660 omitted).
        result.Should().Contain("660 lines omitted");
        // Head + marker + tail only.
        resultLines.Length.Should().Be(30 + 1 + 10);
    }

    /// <summary>
    /// End-to-end through <see cref="TerminalTestReporter.AssemblyRunCompleted"/>: a non-zero exit whose
    /// captured standard output is a large help dump must be truncated in the emitted summary so the
    /// error is not buried (https://github.com/dotnet/sdk/issues/52297).
    /// </summary>
    [TestMethod]
    public void AssemblyRunCompleted_WithLargeStandardOutput_TruncatesInSummary()
    {
        var capturingConsole = new CapturingConsole();

        var options = new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.SimpleAnsi,
            ShowProgress = false,
        };

        using var reporter = new TerminalTestReporter(capturingConsole, options);

        reporter.TestExecutionStarted(DateTimeOffset.UtcNow, workerCount: 1, isDiscovery: false, isHelp: false, isRetry: false);

        const string assembly = "/repo/bin/Debug/net9.0/MyTests.dll";
        const string executionId = "exec-1";
        reporter.AssemblyRunStarted(assembly, targetFramework: "net9.0", architecture: "x64", executionId, instanceId: "inst-1");

        var lines = new List<string> { "Option '--show-live-output' has invalid arguments: Invalid value 'true' (must be one of: 'on', 'off')" };
        lines.AddRange(Enumerable.Range(1, 699).Select(i => $"help line {i}"));
        string largeOutput = string.Join(Environment.NewLine, lines);

        reporter.AssemblyRunCompleted(executionId, exitCode: 5, outputData: largeOutput, errorData: null);

        string output = StripAnsi(capturingConsole.GetOutput());

        output.Should().Contain("Option '--show-live-output' has invalid arguments");
        output.Should().Contain("lines omitted");
        output.Should().NotContain("help line 350");
    }

    [TestMethod]
    public void TestExecutionCompleted_WhenTextDiscoveryFindsTestsButFails_ColorizesSummaryAsFailure()
    {
        var capturingConsole = new CapturingConsole();

        using var reporter = new TerminalTestReporter(capturingConsole, new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.SimpleAnsi,
            ShowProgress = false,
            ListTestsFormat = TestListFormat.Text,
        });

        reporter.TestExecutionStarted(DateTimeOffset.UtcNow, workerCount: 1, isDiscovery: true, isHelp: false, isRetry: false);
        reporter.AssemblyRunStarted(
            "/repo/bin/Debug/net9.0/MyTests.dll",
            targetFramework: "net9.0",
            architecture: "x64",
            executionId: "exec-1",
            instanceId: "inst-1");
        reporter.TestDiscovered(
            "exec-1",
            new DiscoveredTestInfo(
                DisplayName: "MyTest",
                Uid: "test-1",
                FilePath: null,
                LineNumber: null,
                Namespace: null,
                TypeName: null,
                MethodName: null,
                ParameterTypeFullNames: [],
                Traits: []));

        reporter.TestExecutionCompleted(DateTimeOffset.UtcNow, exitCode: TestExitCode.InvalidCommandLine);

        string summary = string.Format(CliCommandStrings.TestDiscoverySummarySingular, 1);
        string output = capturingConsole.GetOutput();
        output.Should().Contain($"{AnsiCodes.CSI}{(int)TerminalColor.DarkRed}{AnsiCodes.SetColor}{summary}");
        output.Should().NotContain($"{AnsiCodes.CSI}{(int)TerminalColor.DarkGreen}{AnsiCodes.SetColor}{summary}");
        output.Should().Contain("Test discovery completed with non-success exit code: 5.");
    }

    /// <summary>
    /// '--list-tests json' renders a machine-readable JSON document from the discovered-test data the
    /// SDK already receives over the 'dotnet test' IPC protocol. The document is a versioned envelope
    /// grouped by test container (assembly + TFM + architecture), preserving every field the wire
    /// contract carries (uid, namespace, typeName, methodName, parameterTypeFullNames, traits, location).
    /// See https://github.com/dotnet/sdk/issues/49754.
    /// </summary>
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void TestExecutionCompleted_WhenDiscoveryJsonFormat_EmitsMachineReadableJson(bool collectTestMap)
    {
        var capturingConsole = new CapturingConsole();

        var options = new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.NoAnsi,
            ShowProgress = false,
            ShowAssembly = false,
            ShowAssemblyStartAndComplete = false,
            ListTestsFormat = TestListFormat.Json,
            CollectTestMap = collectTestMap,
        };

        using var reporter = new TerminalTestReporter(capturingConsole, options);

        reporter.TestExecutionStarted(DateTimeOffset.UtcNow, workerCount: 1, isDiscovery: true, isHelp: false, isRetry: false);
        reporter.TestMapCollectionStarted(moduleCount: 1);

        const string assembly = "/repo/bin/Debug/net9.0/MyTests.dll";
        const string executionId = "exec-1";

        reporter.AssemblyRunStarted(assembly, targetFramework: "net9.0", architecture: "x64", executionId, instanceId: "inst-1");

        reporter.TestDiscovered(executionId, new DiscoveredTestInfo(
            DisplayName: "MyMethod(x: 1)",
            Uid: "uid-1",
            FilePath: "/repo/MyTests.cs",
            LineNumber: 42,
            Namespace: "My.Ns",
            TypeName: "MyClass",
            MethodName: "MyMethod",
            ParameterTypeFullNames: ["System.Int32"],
            Traits: [("Category", "Fast")]));

        reporter.TestExecutionCompleted(DateTimeOffset.UtcNow, exitCode: TestExitCode.InvalidCommandLine);

        string output = capturingConsole.GetOutput();
        using var document = JsonDocument.Parse(output);
        JsonElement root = document.RootElement;

        root.GetProperty("version").GetString().Should().Be("1.0");

        JsonElement containers = root.GetProperty("testContainers");
        containers.GetArrayLength().Should().Be(1);

        JsonElement container = containers[0];
        container.GetProperty("assemblyPath").GetString().Should().Be(assembly);
        container.GetProperty("targetFramework").GetString().Should().Be("net9.0");
        container.GetProperty("architecture").GetString().Should().Be("x64");

        JsonElement tests = container.GetProperty("tests");
        tests.GetArrayLength().Should().Be(1);

        JsonElement test = tests[0];
        test.GetProperty("uid").GetString().Should().Be("uid-1");
        test.GetProperty("displayName").GetString().Should().Be("MyMethod(x: 1)");
        test.GetProperty("namespace").GetString().Should().Be("My.Ns");
        test.GetProperty("typeName").GetString().Should().Be("MyClass");
        test.GetProperty("methodName").GetString().Should().Be("MyMethod");
        test.GetProperty("filePath").GetString().Should().Be("/repo/MyTests.cs");
        test.GetProperty("lineNumber").GetInt32().Should().Be(42);

        JsonElement parameters = test.GetProperty("parameterTypeFullNames");
        parameters.GetArrayLength().Should().Be(1);
        parameters[0].GetString().Should().Be("System.Int32");

        JsonElement traits = test.GetProperty("traits");
        traits.GetArrayLength().Should().Be(1);
        traits[0].GetProperty("key").GetString().Should().Be("Category");
        traits[0].GetProperty("value").GetString().Should().Be("Fast");
    }

    private static void ReportTest(TerminalTestReporter reporter, string assembly, string executionId, string instanceId, string testUid, TestOutcome outcome)
        => ReportTest(reporter, assembly, executionId, instanceId, testUid, outcome, TimeSpan.FromMilliseconds(1));

    private static TestApplicationSettings CreateSettings(
        TestResultVisibility testResultVisibility,
        int slowestTestsCount = 0,
        bool showFlakyTests = true,
        bool legacyRetryEnabled = false,
        OutputShowMode showStdout = OutputShowMode.Failed,
        OutputShowMode showStderr = OutputShowMode.Failed)
        => new(
            default,
            testResultVisibility,
            slowestTestsCount,
            showFlakyTests,
            LegacyRetryEnabled: legacyRetryEnabled,
            ShowStdout: showStdout,
            ShowStderr: showStderr);

    private static void ReportTest(
        TerminalTestReporter reporter, string assembly, string executionId, string instanceId,
        string testUid, TestOutcome outcome, TimeSpan? duration,
        string? standardOutput = null, string? errorOutput = null)
    {
        reporter.TestCompleted(
            assembly: assembly,
            targetFramework: "net9.0",
            architecture: "x64",
            executionId: executionId,
            instanceId: instanceId,
            testNodeUid: testUid,
            displayName: testUid,
            informativeMessage: null,
            outcome: outcome,
            duration: duration,
            exceptions: null,
            expected: null,
            actual: null,
            standardOutput: standardOutput,
            errorOutput: errorOutput);
    }

    private static void AssertOutputStream(string output, string payload, string heading, bool isVisible)
    {
        if (isVisible)
        {
            output.Should().Contain(payload).And.Contain(heading);
        }
        else
        {
            output.Should().NotContain(payload).And.NotContain(heading);
        }
    }

    /// <summary>
    /// A test that failed on its first attempt and passed on a retry is "flaky": the run summary reports it in the
    /// dedicated <c>flaky:</c> counter line, in the <c>retried:</c> accounting line, and by name in the
    /// "Flaky tests:" section. See dotnet/sdk#55472 / dotnet/sdk#55473.
    /// </summary>
    [TestMethod]
    public void TestExecutionCompleted_WhenRetriedTestRecovers_PrintsFlakyAccountingAndSection()
    {
        var capturingConsole = new CapturingConsole();

        using var reporter = new TerminalTestReporter(capturingConsole, new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.SimpleAnsi,
            ShowProgress = false,
            ShowAssembly = true,
            ShowAssemblyStartAndComplete = false,
        });

        reporter.TestExecutionStarted(DateTimeOffset.UtcNow, workerCount: 1, isDiscovery: false, isHelp: false, isRetry: true);

        const string assembly = "/repo/bin/Debug/net9.0/Flaky.Tests.dll";
        const string executionId = "exec-flaky";

        reporter.AssemblyRunStarted(assembly, "net9.0", "x64", executionId, instanceId: "inst-1");
        ReportTest(reporter, assembly, executionId, instanceId: "inst-1", testUid: "flaky-1", TestOutcome.Fail);

        reporter.AssemblyRunStarted(assembly, "net9.0", "x64", executionId, instanceId: "inst-2");
        ReportTest(reporter, assembly, executionId, instanceId: "inst-2", testUid: "flaky-1", TestOutcome.Passed);

        reporter.AssemblyRunCompleted(executionId, exitCode: 0, outputData: null, errorData: null);
        reporter.TestExecutionCompleted(DateTimeOffset.UtcNow, exitCode: 0);

        string output = StripAnsi(capturingConsole.GetOutput());

        output.Should().Contain("flaky: 1 (passed after retry)");
        output.Should().Contain("retried: 1 test(s), 1 extra run(s)");
        output.Should().Contain("Flaky tests:");
        output.Should().Contain("flaky-1 failed -> passed (2 attempts)");

        // The old '(+N retried)' suffix on the total line was replaced by the dedicated lines above.
        output.Should().NotContain("(+1 retried)");
    }

    /// <summary>
    /// A test that is retried but keeps failing is retried-but-not-flaky: it is accounted for by the
    /// <c>retried:</c> line, but must not be counted as flaky nor listed in the "Flaky tests:" section, where it
    /// would only duplicate the failure that is already reported with its full error output.
    /// </summary>
    [TestMethod]
    public void TestExecutionCompleted_WhenRetriedTestNeverRecovers_ReportsRetriedButNotFlaky()
    {
        var capturingConsole = new CapturingConsole();

        using var reporter = new TerminalTestReporter(capturingConsole, new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.SimpleAnsi,
            ShowProgress = false,
            ShowAssembly = true,
            ShowAssemblyStartAndComplete = false,
        });

        reporter.TestExecutionStarted(DateTimeOffset.UtcNow, workerCount: 1, isDiscovery: false, isHelp: false, isRetry: true);

        const string assembly = "/repo/bin/Debug/net9.0/Broken.Tests.dll";
        const string executionId = "exec-broken";

        reporter.AssemblyRunStarted(assembly, "net9.0", "x64", executionId, instanceId: "inst-1");
        ReportTest(reporter, assembly, executionId, instanceId: "inst-1", testUid: "broken-1", TestOutcome.Fail);

        reporter.AssemblyRunStarted(assembly, "net9.0", "x64", executionId, instanceId: "inst-2");
        ReportTest(reporter, assembly, executionId, instanceId: "inst-2", testUid: "broken-1", TestOutcome.Fail);

        reporter.AssemblyRunCompleted(executionId, exitCode: 1, outputData: null, errorData: null);
        reporter.TestExecutionCompleted(DateTimeOffset.UtcNow, exitCode: 1);

        string output = StripAnsi(capturingConsole.GetOutput());

        output.Should().Contain("retried: 1 test(s), 1 extra run(s)");
        output.Should().NotContain("flaky:");
        output.Should().NotContain("Flaky tests:");
    }

    /// <summary>
    /// '--show-flaky-tests off' suppresses both the <c>flaky:</c> counter line and the "Flaky tests:" section, while
    /// the neutral <c>retried:</c> accounting stays.
    /// </summary>
    [TestMethod]
    public void TestExecutionCompleted_WhenShowFlakyTestsIsOff_OmitsFlakyLineAndSection()
    {
        var capturingConsole = new CapturingConsole();

        using var reporter = new TerminalTestReporter(capturingConsole, new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.SimpleAnsi,
            ShowProgress = false,
            ShowAssembly = true,
            ShowAssemblyStartAndComplete = false,
            ShowFlakyTests = false,
        });

        reporter.TestExecutionStarted(DateTimeOffset.UtcNow, workerCount: 1, isDiscovery: false, isHelp: false, isRetry: true);

        const string assembly = "/repo/bin/Debug/net9.0/Flaky.Tests.dll";
        const string executionId = "exec-flaky";

        reporter.AssemblyRunStarted(assembly, "net9.0", "x64", executionId, instanceId: "inst-1");
        ReportTest(reporter, assembly, executionId, instanceId: "inst-1", testUid: "flaky-1", TestOutcome.Fail);

        reporter.AssemblyRunStarted(assembly, "net9.0", "x64", executionId, instanceId: "inst-2");
        ReportTest(reporter, assembly, executionId, instanceId: "inst-2", testUid: "flaky-1", TestOutcome.Passed);

        reporter.AssemblyRunCompleted(executionId, exitCode: 0, outputData: null, errorData: null);
        reporter.TestExecutionCompleted(DateTimeOffset.UtcNow, exitCode: 0);

        string output = StripAnsi(capturingConsole.GetOutput());

        output.Should().Contain("retried: 1 test(s), 1 extra run(s)");
        output.Should().NotContain("flaky:");
        output.Should().NotContain("Flaky tests:");
    }

    /// <summary>
    /// A run without retries keeps its historical summary: neither retry accounting line nor the flaky section is
    /// rendered.
    /// </summary>
    [TestMethod]
    public void TestExecutionCompleted_WithoutRetries_OmitsRetryAccountingLines()
    {
        var capturingConsole = new CapturingConsole();

        using var reporter = new TerminalTestReporter(capturingConsole, new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.SimpleAnsi,
            ShowProgress = false,
            ShowAssembly = true,
            ShowAssemblyStartAndComplete = false,
        });

        reporter.TestExecutionStarted(DateTimeOffset.UtcNow, workerCount: 1, isDiscovery: false, isHelp: false, isRetry: false);

        const string assembly = "/repo/bin/Debug/net9.0/Stable.Tests.dll";
        const string executionId = "exec-stable";

        reporter.AssemblyRunStarted(assembly, "net9.0", "x64", executionId, instanceId: "inst-1");
        ReportTest(reporter, assembly, executionId, instanceId: "inst-1", testUid: "stable-1", TestOutcome.Passed);

        reporter.AssemblyRunCompleted(executionId, exitCode: 0, outputData: null, errorData: null);
        reporter.TestExecutionCompleted(DateTimeOffset.UtcNow, exitCode: 0);

        string output = StripAnsi(capturingConsole.GetOutput());

        output.Should().NotContain("retried:");
        output.Should().NotContain("flaky:");
        output.Should().NotContain("Flaky tests:");
        output.Should().NotContain("Slowest tests:");
    }

    /// <summary>
    /// '--show-slowest-tests N' appends a "Slowest tests:" section ranking the N longest-running tests by their
    /// reported duration, slowest first.
    /// </summary>
    [TestMethod]
    public void TestExecutionCompleted_WithSlowestTestsCount_PrintsSlowestSectionInDurationOrder()
    {
        var capturingConsole = new CapturingConsole();

        using var reporter = new TerminalTestReporter(capturingConsole, new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.SimpleAnsi,
            ShowProgress = false,
            ShowAssembly = true,
            ShowAssemblyStartAndComplete = false,
            SlowestTestsCount = 2,
        });

        reporter.TestExecutionStarted(DateTimeOffset.UtcNow, workerCount: 1, isDiscovery: false, isHelp: false, isRetry: false);

        const string assembly = "/repo/bin/Debug/net9.0/Slow.Tests.dll";
        const string executionId = "exec-slow";

        reporter.AssemblyRunStarted(assembly, "net9.0", "x64", executionId, instanceId: "inst-1");
        ReportTest(reporter, assembly, executionId, instanceId: "inst-1", testUid: "fast", TestOutcome.Passed, TimeSpan.FromSeconds(1));
        ReportTest(reporter, assembly, executionId, instanceId: "inst-1", testUid: "slowest", TestOutcome.Passed, TimeSpan.FromSeconds(9));
        ReportTest(reporter, assembly, executionId, instanceId: "inst-1", testUid: "middle", TestOutcome.Passed, TimeSpan.FromSeconds(5));

        reporter.AssemblyRunCompleted(executionId, exitCode: 0, outputData: null, errorData: null);
        reporter.TestExecutionCompleted(DateTimeOffset.UtcNow, exitCode: 0);

        string output = StripAnsi(capturingConsole.GetOutput());
        string section = output[output.IndexOf("Slowest tests:", StringComparison.Ordinal)..];

        section.Should().Contain("slowest");
        section.Should().Contain("middle");
        // Only the two slowest are listed, in descending duration order.
        section.Should().NotContain("fast");
        section.IndexOf("slowest", StringComparison.Ordinal).Should().BeLessThan(section.IndexOf("middle", StringComparison.Ordinal));
    }

    [TestMethod]
    public void TestExecutionCompleted_WithDifferentPerAssemblySummarySettings_HonorsEachModule()
    {
        var capturingConsole = new CapturingConsole();
        using var reporter = new TerminalTestReporter(capturingConsole, new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.SimpleAnsi,
            ShowProgress = false,
            ShowAssembly = true,
            ShowAssemblyStartAndComplete = false,
            ShowTestResults = TestResultVisibility.None,
        });

        reporter.TestExecutionStarted(DateTimeOffset.UtcNow, workerCount: 2, isDiscovery: false, isHelp: false, isRetry: true);

        const string assemblyA = "/repo/A.Tests.dll";
        const string assemblyB = "/repo/B.Tests.dll";

        reporter.AssemblyRunStarted(
            assemblyA,
            "net9.0",
            "x64",
            executionId: "exec-A",
            instanceId: "inst-A1",
            attemptNumber: null,
            settings: CreateSettings(TestResultVisibility.None, slowestTestsCount: 1, showFlakyTests: false));
        ReportTest(reporter, assemblyA, "exec-A", "inst-A1", "a-slow", TestOutcome.Fail, TimeSpan.FromSeconds(9));
        ReportTest(reporter, assemblyA, "exec-A", "inst-A1", "a-middle", TestOutcome.Passed, TimeSpan.FromSeconds(5));
        ReportTest(reporter, assemblyA, "exec-A", "inst-A1", "a-fast", TestOutcome.Passed, TimeSpan.FromSeconds(1));
        reporter.AssemblyRunStarted(
            assemblyA,
            "net9.0",
            "x64",
            executionId: "exec-A",
            instanceId: "inst-A2",
            attemptNumber: null,
            settings: CreateSettings(TestResultVisibility.None, slowestTestsCount: 1, showFlakyTests: false));
        ReportTest(reporter, assemblyA, "exec-A", "inst-A2", "a-slow", TestOutcome.Passed, TimeSpan.FromSeconds(7));

        reporter.AssemblyRunStarted(
            assemblyB,
            "net9.0",
            "x64",
            executionId: "exec-B",
            instanceId: "inst-B1",
            attemptNumber: null,
            settings: CreateSettings(TestResultVisibility.None, slowestTestsCount: 2, showFlakyTests: true));
        ReportTest(reporter, assemblyB, "exec-B", "inst-B1", "b-slow", TestOutcome.Fail, TimeSpan.FromSeconds(8));
        ReportTest(reporter, assemblyB, "exec-B", "inst-B1", "b-middle", TestOutcome.Passed, TimeSpan.FromSeconds(4));
        ReportTest(reporter, assemblyB, "exec-B", "inst-B1", "b-fast", TestOutcome.Passed, TimeSpan.FromSeconds(1));
        reporter.AssemblyRunStarted(
            assemblyB,
            "net9.0",
            "x64",
            executionId: "exec-B",
            instanceId: "inst-B2",
            attemptNumber: null,
            settings: CreateSettings(TestResultVisibility.None, slowestTestsCount: 2, showFlakyTests: true));
        ReportTest(reporter, assemblyB, "exec-B", "inst-B2", "b-slow", TestOutcome.Passed, TimeSpan.FromSeconds(6));

        reporter.AssemblyRunCompleted("exec-A", exitCode: 0, outputData: null, errorData: null);
        reporter.AssemblyRunCompleted("exec-B", exitCode: 0, outputData: null, errorData: null);
        reporter.TestExecutionCompleted(DateTimeOffset.UtcNow, exitCode: 0);

        string output = StripAnsi(capturingConsole.GetOutput());
        output.Should().Contain("flaky: 1 (passed after retry)");

        int flakyStart = output.IndexOf("Flaky tests:", StringComparison.Ordinal);
        int slowestStart = output.IndexOf("Slowest tests:", StringComparison.Ordinal);
        flakyStart.Should().BeGreaterThanOrEqualTo(0);
        slowestStart.Should().BeGreaterThan(flakyStart);

        string flakySection = output[flakyStart..slowestStart];
        flakySection.Should().Contain("b-slow");
        flakySection.Should().NotContain("a-slow");

        string slowestSection = output[slowestStart..];
        slowestSection.Should().Contain("a-slow");
        slowestSection.Should().NotContain("a-middle");
        slowestSection.Should().NotContain("a-fast");
        slowestSection.Should().Contain("b-slow");
        slowestSection.Should().Contain("b-middle");
        slowestSection.Should().NotContain("b-fast");
    }

    /// <summary>
    /// The slowest-tests ranking is keyed by test node uid, so a retried test replaces its earlier attempt's timing
    /// instead of appearing twice.
    /// </summary>
    [TestMethod]
    public void TestExecutionCompleted_WithSlowestTests_RetryReplacesEarlierAttemptDuration()
    {
        var capturingConsole = new CapturingConsole();

        using var reporter = new TerminalTestReporter(capturingConsole, new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.SimpleAnsi,
            ShowProgress = false,
            ShowAssembly = true,
            ShowAssemblyStartAndComplete = false,
            SlowestTestsCount = 5,
        });

        reporter.TestExecutionStarted(DateTimeOffset.UtcNow, workerCount: 1, isDiscovery: false, isHelp: false, isRetry: true);

        const string assembly = "/repo/bin/Debug/net9.0/Flaky.Tests.dll";
        const string executionId = "exec-flaky";

        reporter.AssemblyRunStarted(assembly, "net9.0", "x64", executionId, instanceId: "inst-1");
        ReportTest(reporter, assembly, executionId, instanceId: "inst-1", testUid: "retried-1", TestOutcome.Fail, TimeSpan.FromSeconds(30));

        reporter.AssemblyRunStarted(assembly, "net9.0", "x64", executionId, instanceId: "inst-2");
        ReportTest(reporter, assembly, executionId, instanceId: "inst-2", testUid: "retried-1", TestOutcome.Passed, TimeSpan.FromSeconds(2));

        reporter.AssemblyRunCompleted(executionId, exitCode: 0, outputData: null, errorData: null);
        reporter.TestExecutionCompleted(DateTimeOffset.UtcNow, exitCode: 0);

        string output = StripAnsi(capturingConsole.GetOutput());
        string section = output[output.IndexOf("Slowest tests:", StringComparison.Ordinal)..];

        // The final attempt's 2s timing wins; the superseded 30s entry is gone.
        section.Should().Contain("2s 000ms retried-1");
        section.Should().NotContain("30s");
    }

    [TestMethod]
    [DataRow(new string[0], 0)]
    [DataRow(new[] { "--show-slowest-tests" }, 0)]
    [DataRow(new[] { "--show-slowest-tests", "0" }, 0)]
    [DataRow(new[] { "--show-slowest-tests", "abc" }, 0)]
    [DataRow(new[] { "--show-slowest-tests", "-1" }, 0)]
    [DataRow(new[] { "--show-slowest-tests", "3" }, 3)]
    [DataRow(new[] { "--show-slowest-tests=4" }, 4)]
    [DataRow(new[] { "--show-slowest-tests:5" }, 5)]
    [DataRow(new[] { "test", "--", "--show-slowest-tests", "7" }, 7)]
    public void GetSlowestTestsCount_ParsesForwardedOption(string[] arguments, int expected)
        => MicrosoftTestingPlatformTestCommand.GetSlowestTestsCount(arguments).Should().Be(expected);

    [TestMethod]
    [DataRow(new string[0], true)]
    [DataRow(new[] { "--show-flaky-tests" }, true)]
    [DataRow(new[] { "--show-flaky-tests", "on" }, true)]
    [DataRow(new[] { "--show-flaky-tests", "off" }, false)]
    [DataRow(new[] { "--show-flaky-tests", "Off" }, false)]
    [DataRow(new[] { "--show-flaky-tests", "false" }, false)]
    [DataRow(new[] { "--show-flaky-tests", "disable" }, false)]
    [DataRow(new[] { "--show-flaky-tests", "0" }, false)]
    [DataRow(new[] { "--show-flaky-tests=off" }, false)]
    [DataRow(new[] { "--show-flaky-tests:on" }, true)]
    public void GetShowFlakyTests_ParsesForwardedOption(string[] arguments, bool expected)
        => MicrosoftTestingPlatformTestCommand.GetShowFlakyTests(arguments).Should().Be(expected);

    [TestMethod]
    [DataRow((int)OutputOptions.Minimal, (int)TestResultVisibility.Failed)]
    [DataRow((int)OutputOptions.Normal, (int)(TestResultVisibility.Failed | TestResultVisibility.Skipped))]
    [DataRow((int)OutputOptions.Detailed, (int)TestResultVisibility.All)]
    public void GetTestResultVisibility_UsesOutputPreset(int output, int expected)
        => MicrosoftTestingPlatformTestCommand.GetTestResultVisibility((OutputOptions)output, [])
            .Should().Be((TestResultVisibility)expected);

    [TestMethod]
    [DataRow(new[] { "--show-test-results", "passed" }, (int)TestResultVisibility.Passed)]
    [DataRow(new[] { "--show-test-results=failed,skipped" }, (int)(TestResultVisibility.Failed | TestResultVisibility.Skipped))]
    [DataRow(new[] { "--show-test-results", "passed", "skipped" }, (int)(TestResultVisibility.Passed | TestResultVisibility.Skipped))]
    [DataRow(new[] { "--show-test-results", "none" }, (int)TestResultVisibility.None)]
    [DataRow(new[] { "--show-test-results", "all" }, (int)TestResultVisibility.All)]
    public void GetTestResultVisibility_ExplicitSelectionOverridesOutput(string[] arguments, int expected)
        => MicrosoftTestingPlatformTestCommand.GetTestResultVisibility(OutputOptions.Detailed, arguments)
            .Should().Be((TestResultVisibility)expected);

    [TestMethod]
    [DataRow(new string[0], false)]
    [DataRow(new[] { "--retry-failed-tests", "3" }, true)]
    [DataRow(new[] { "test", "--", "--retry-failed-tests", "3" }, true)]
    public void IsLegacyRetryOptionEnabled_ParsesForwardedOption(string[] arguments, bool expected)
        => MicrosoftTestingPlatformTestCommand.IsLegacyRetryOptionEnabled(arguments).Should().Be(expected);

    /// <summary>
    /// Finds the per-assembly summary line for the given assembly. Multiple lines may mention the
    /// assembly (e.g. the "Running tests from ..." banner and the summary line). The summary line
    /// is the one that contains the compact counts block written by <c>AppendAssemblyTestCounts</c>.
    /// ANSI color escape sequences are stripped so callers can use plain-text assertions like
    /// <c>Contain("[+3/x0/?1]")</c> (SimpleAnsi/SimpleTerminal mode uses the ASCII glyph set).
    /// </summary>
    private static string GetAssemblySummaryLine(string output, string assemblyPath)
    {
        foreach (string line in output.Split('\n'))
        {
            string stripped = StripAnsi(line);
            if (stripped.Contains(assemblyPath, StringComparison.Ordinal)
                && stripped.Contains("[+", StringComparison.Ordinal))
            {
                return stripped;
            }
        }

        throw new InvalidOperationException(
            $"Expected output to contain a per-assembly summary line for '{assemblyPath}', but it did not. Full output:{Environment.NewLine}{output}");
    }

    private static string StripAnsi(string value) => s_ansiEscapeRegex.Replace(value, string.Empty);

    private static readonly Regex s_ansiEscapeRegex = new("\x1b\\[[0-9;]*[a-zA-Z]", RegexOptions.Compiled);
}
