// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.DotNet.Cli.Commands.Test.IPC.Models;
using Microsoft.DotNet.Cli.Help;
using Microsoft.Testing.Platform.OutputDevice.Terminal;

namespace Microsoft.DotNet.Cli.Commands.Test.Terminal;

/// <summary>
/// Terminal test reporter that outputs test progress and is capable of writing ANSI or non-ANSI output via the given terminal.
/// </summary>
internal sealed partial class TerminalTestReporter : IDisposable
{
    /// <summary>
    /// The two directory separator characters to be passed to methods like <see cref="string.IndexOfAny(char[])"/>.
    /// </summary>
    private static readonly string[] NewLineStrings = ["\r\n", "\n"];

    internal const string SingleIndentation = "  ";

    internal const string DoubleIndentation = $"{SingleIndentation}{SingleIndentation}";

    /// <summary>
    /// Schema version of the '--list-tests json' output. Bump on breaking shape changes.
    /// </summary>
    private const string DiscoveryJsonVersion = "1.0";

    internal Func<IStopwatch> CreateStopwatch { get; set; } = SystemStopwatch.StartNew;

    private readonly ConcurrentDictionary<string, TestProgressState> _assemblies = new();
    private readonly Lock _assembliesLock = new();

    private readonly List<TestRunArtifact> _artifacts = [];
    private readonly Lock _artifactsLock = new();
    private readonly Lock _unselectedAssembliesLock = new();
    private readonly List<(string Assembly, string? TargetFramework, string? Architecture, string? RuntimeFramework)> _unselectedAssemblies = [];

    private readonly TerminalTestReporterOptions _options;

    private readonly TimeProvider _timeProvider;

    private readonly bool _useCompactSummary;

    private readonly TestProgressStateAwareTerminal _terminalWithProgress;

    /// <summary>
    /// Whether to track and render currently running tests. Gated on both the caller-requested
    /// <see cref="TerminalTestReporterOptions.ShowActiveTests"/> and progress enablement.
    /// Non-cursor progress uses this state to identify active and slow tests.
    /// </summary>
    private readonly bool _showActiveTests;

    private readonly TestProgressTracker? _progressTracker;

    private readonly ConcurrentQueue<HandshakeFailureRecord> _handshakeFailures = new();

    private readonly uint? _originalConsoleMode;
    private bool _isDiscovery;
    private bool _isHelp;
    private volatile bool _isRetry;
    private DateTimeOffset? _testExecutionStartTime;

    private DateTimeOffset? _testExecutionEndTime;

    private int _buildErrorsCount;

    private volatile bool _wasCancelled;
    private volatile bool _moduleExecutionIncomplete;

    public bool HasHandshakeFailure => !_handshakeFailures.IsEmpty;
    internal bool ContextualModuleOutput => _options.ContextualModuleOutput;
    internal void MarkModuleExecutionIncomplete() => _moduleExecutionIncomplete = true;
    public int TotalTests => _assemblies.Values.Sum(a => a.TotalTests);
    public int SkippedTests => _assemblies.Values.Sum(a => a.SkippedTests);

    internal ArtifactPostProcessingRunSummary CreateRunSummary(DateTimeOffset endTime, int exitCode, int testModuleCount)
    {
        TestProgressState[] assemblies = [.. _assemblies.Values];
        long passedTests = assemblies.Sum(assembly => (long)assembly.PassedTests);
        long failedTests = assemblies.Sum(assembly => (long)assembly.FailedTests);
        long skippedTests = assemblies.Sum(assembly => (long)assembly.SkippedTests);
        TimeSpan duration = _testExecutionStartTime is { } startTime && endTime > startTime
            ? endTime - startTime
            : TimeSpan.Zero;

        return new ArtifactPostProcessingRunSummary(
            passedTests + failedTests + skippedTests,
            passedTests,
            failedTests,
            skippedTests,
            duration,
            exitCode,
            testModuleCount);
    }

    // Specifying no timeout, the regex is linear. And the timeout does not measure the regex only, but measures also any
    // thread suspends, so the regex gets blamed incorrectly.
    [GeneratedRegex(@$"^   at ((?<code>.+) in (?<file>.+):line (?<line>\d+)|(?<code1>.+))$", RegexOptions.ExplicitCapture)]
    private static partial Regex GetFrameRegex();

    private int _counter;

    /// <summary>
    /// Initializes a new instance of the <see cref="TerminalTestReporter"/> class with custom terminal and manual refresh for testing.
    /// </summary>
    public TerminalTestReporter(IConsole console, TerminalTestReporterOptions options, TimeProvider? timeProvider = null)
    {
        _options = options;
        _timeProvider = timeProvider ?? TimeProvider.System;
        bool showProgress = _options.ShowProgress && !_options.CollectTestMap;

        ITerminal terminal;
        bool useCursorRenderer;
        if (_options.AnsiMode == AnsiMode.SimpleAnsi)
        {
            // We are told externally that we are in CI, use simplified ANSI mode.
            terminal = new SimpleAnsiTerminal(console);
            useCursorRenderer = false;
        }
        else
        {
            // We are not in CI, or in CI non-compatible with simple ANSI, autodetect terminal capabilities
            // Autodetect.
            (bool consoleAcceptsAnsiCodes, bool _, uint? originalConsoleMode) = NativeMethods.QueryIsScreenAndTryEnableAnsiColorCodes();
            _originalConsoleMode = originalConsoleMode;

            bool useAnsi = _options.AnsiMode switch
            {
                AnsiMode.NoAnsi => false,
                AnsiMode.AnsiIfPossible => consoleAcceptsAnsiCodes,
                _ => throw new UnreachableException(),
            };

            useCursorRenderer = useAnsi;
            terminal = useAnsi ? new AnsiTerminal(console, _options.BaseDirectory) : new NonAnsiTerminal(console);
        }

        _useCompactSummary = !useCursorRenderer;
        IProgressRenderer renderer = useCursorRenderer
            ? new CursorProgressRenderer()
            : new SilenceDrivenHeartbeatRenderer(
                _options.HeartbeatSilenceThreshold, _options.SlowTestThreshold,
                () => CreateStopwatch(), () => _assemblies.Values, _options.ContextualModuleOutput, _options.ModuleDisplayName);
        _terminalWithProgress = new TestProgressStateAwareTerminal(terminal, showProgress, renderer);
        _showActiveTests = _options.ShowActiveTests && showProgress;

        // Module units are drawn only by the cursor renderer. When nothing else consumes the tracker, a console that
        // redirects its output or cannot render live ANSI must not make the SDK advertise progress nobody can show.
        _progressTracker = _options.ProgressTracker is { } progressTracker
            && (!_options.ProgressTrackerRequiresLiveRenderer || (useCursorRenderer && showProgress))
                ? progressTracker
                : null;
    }

    public void TestExecutionStarted(DateTimeOffset testStartTime, int workerCount, bool isDiscovery, bool isHelp, bool isRetry)
    {
        _isDiscovery = isDiscovery;
        _isHelp = isHelp;
        _isRetry = isRetry;
        _testExecutionStartTime = testStartTime;
        _terminalWithProgress.StartShowingProgress(workerCount);
    }

    /// <summary>
    /// Enables retry-specific rendering for the current execution. This is a monotonic transition
    /// because orchestrator and test-host handshakes can arrive on different connections.
    /// </summary>
    internal void EnableRetry()
    {
        _isRetry = true;
        foreach (TestProgressState assembly in _assemblies.Values)
        {
            assembly.EnableRetry();
        }
    }

    internal void AssemblyRunNotSelected(string assembly, string? targetFramework, string? architecture, string? runtimeFramework = null)
    {
        if (_isHelp || _isDiscovery || _wasCancelled)
        {
            return;
        }

        if (_options.ContextualModuleOutput)
        {
            lock (_unselectedAssembliesLock)
            {
                _unselectedAssemblies.Add((assembly, targetFramework, architecture, runtimeFramework));
            }
        }

        _terminalWithProgress.WriteToTerminal(terminal => AppendUnselectedAssembly(terminal, assembly, targetFramework, architecture, runtimeFramework));
    }

    private void AppendUnselectedAssembly(ITerminal terminal, string assembly, string? targetFramework, string? architecture, string? runtimeFramework)
    {
        terminal.SetColor(TerminalColor.Default);
        if (_options.ShowAssembly)
        {
            if (_options.ContextualModuleOutput)
            {
                AppendModuleIdentity(terminal, assembly, targetFramework, architecture, runtimeFramework);
            }
            else
            {
                AppendAssemblyLinkTargetFrameworkAndArchitecture(terminal, assembly, targetFramework, architecture, runtimeFramework);
                terminal.Append(' ');
            }
        }

        if (_options.ContextualModuleOutput)
        {
            terminal.SetColor(TerminalColor.DarkYellow);
            terminal.Append(CliCommandStrings.SkippedLowercase);
            terminal.ResetColor();
            terminal.Append(" (");
            terminal.Append(CliCommandStrings.NoAffectedTestsSelected);
            terminal.AppendLine(")");
        }
        else
        {
            terminal.AppendLine(CliCommandStrings.NoAffectedTestsSelected);
        }
        terminal.ResetColor();
    }

    public void AssemblyRunStarted(string assembly, string? targetFramework, string? architecture, string executionId, string instanceId)
        => AssemblyRunStarted(assembly, targetFramework, architecture, executionId, instanceId, attemptNumber: null, runtimeFramework: null);

    public void AssemblyRunStarted(string assembly, string? targetFramework, string? architecture, string executionId, string instanceId, int attemptNumber)
        => AssemblyRunStarted(assembly, targetFramework, architecture, executionId, instanceId, attemptNumber, runtimeFramework: null);

    public void AssemblyRunStarted(string assembly, string? targetFramework, string? architecture, string executionId, string instanceId, int? attemptNumber, string? runtimeFramework)
        => AssemblyRunStarted(assembly, targetFramework, architecture, executionId, instanceId, attemptNumber, settings: null, runtimeFramework);

    internal void AssemblyRunStarted(
        string assembly,
        string? targetFramework,
        string? architecture,
        string executionId,
        string instanceId,
        int? attemptNumber,
        TestApplicationSettings settings,
        string? runtimeFramework = null)
        => AssemblyRunStarted(assembly, targetFramework, architecture, executionId, instanceId, attemptNumber, (TestApplicationSettings?)settings, runtimeFramework);

    private void AssemblyRunStarted(
        string assembly,
        string? targetFramework,
        string? architecture,
        string executionId,
        string instanceId,
        int? attemptNumber,
        TestApplicationSettings? settings,
        string? runtimeFramework)
    {
        var assemblyRun = GetOrAddAssemblyRun(assembly, targetFramework, architecture, executionId, settings, runtimeFramework);
        if (attemptNumber.HasValue)
        {
            assemblyRun.NotifyHandshake(instanceId, attemptNumber.Value);
        }
        else
        {
            assemblyRun.NotifyHandshake(instanceId);
        }

        int currentAttemptNumber = assemblyRun.GetAttemptNumber(instanceId);

        // If no retry orchestrator handshake or legacy option signal was available, infer retry
        // from a later assembly instance. This cannot label attempt 1, but it still labels attempt 2
        // and later while preserving retry accounting.
        if (assemblyRun.TryCount > 1)
        {
            assemblyRun.EnableRetry();
        }

        if (!_options.CollectTestMap && _options.ShowAssembly && _options.ShowAssemblyStartAndComplete)
        {
            _terminalWithProgress.WriteToTerminal(terminal =>
            {
                if (assemblyRun.IsRetry)
                {
                    terminal.SetColor(TerminalColor.DarkGray);
                    terminal.Append($"({string.Format(CliCommandStrings.Try, currentAttemptNumber)}) ");
                    terminal.ResetColor();
                }

                terminal.Append(_isDiscovery ? CliCommandStrings.DiscoveringTestsFrom : CliCommandStrings.RunningTestsFrom);
                terminal.Append(' ');
                if (_options.ContextualModuleOutput)
                {
                    AppendModuleIdentity(terminal, assembly, targetFramework, architecture, assemblyRun.RuntimeFramework, trailingSpace: false);
                }
                else
                {
                    AppendAssemblyLinkTargetFrameworkAndArchitecture(terminal, assembly, targetFramework, architecture, assemblyRun.RuntimeFramework);
                }
                terminal.AppendLine();
            });
        }
    }

    private TestProgressState GetOrAddAssemblyRun(
        string assembly,
        string? targetFramework,
        string? architecture,
        string executionId,
        TestApplicationSettings? settings,
        string? runtimeFramework)
    {
        if (_assemblies.TryGetValue(executionId, out TestProgressState? result))
        {
            return result;
        }

        lock (_assembliesLock)
        {
            if (_assemblies.TryGetValue(executionId, out result))
            {
                return result;
            }

            IStopwatch sw = CreateStopwatch();
            result = new TestProgressState(
                Interlocked.Increment(ref _counter),
                assembly,
                targetFramework,
                architecture,
                sw,
                _isDiscovery,
                settings?.TestResultVisibility ?? _options.ShowTestResults,
                settings?.SlowestTestsCount ?? _options.SlowestTestsCount,
                settings?.ShowFlakyTests ?? _options.ShowFlakyTests,
                settings?.LegacyRetryEnabled ?? _isRetry,
                runtimeFramework)
            {
                ShowStdout = settings?.ShowStdout ?? _options.ShowStdout,
                ShowStderr = settings?.ShowStderr ?? _options.ShowStderr,
                SlowTestThreshold = settings?.SlowTestThreshold,
            };
            int slotIndex = _terminalWithProgress.AddWorker(result);
            result.SlotIndex = slotIndex;
            _assemblies[executionId] = result;

            return result;
        }
    }

    public void TestExecutionCompleted(DateTimeOffset endTime, int? exitCode)
    {
        _testExecutionEndTime = endTime;
        StopTestMapCollectionProgress();
        _terminalWithProgress.StopShowingProgress();

        if (!_isHelp)
        {
            if (_options.CollectTestMap && !_isDiscovery)
            {
                _terminalWithProgress.WriteToTerminal(terminal => AppendTestMapCollectionSummary(terminal, exitCode));
            }
            else if (_isDiscovery)
            {
                _terminalWithProgress.WriteToTerminal(terminal => AppendTestDiscoverySummary(terminal, exitCode));
            }
            else
            {
                _terminalWithProgress.WriteToTerminal(terminal => AppendTestRunSummary(terminal, exitCode));
            }
        }

        NativeMethods.RestoreConsoleMode(_originalConsoleMode);
        _assemblies.Clear();
        _handshakeFailures.Clear();
        _moduleExecutionIncomplete = false;
        lock (_unselectedAssembliesLock)
        {
            _unselectedAssemblies.Clear();
        }
        ClearCoverageSummaries();
        lock (_erroredAssembliesLock)
        {
            _erroredAssemblies.Clear();
        }

        _artifactPostProcessingFailures = 0;
        _deferredArtifactPostProcessingFailures.Clear();
        _buildErrorsCount = 0;
        _testExecutionStartTime = null;
        _testExecutionEndTime = null;
    }

    private void AppendTestRunSummary(ITerminal terminal, int? exitCode)
    {
        List<TestProgressState> assemblies = [.. _assemblies.Values.OrderBy(static assembly => assembly.Id)];
        if (_options.ContextualModuleOutput && _options.ShowRunSummary)
        {
            AppendContextualSummary(terminal, exitCode, assemblies);
            return;
        }

        if (!_useCompactSummary)
        {
            AppendTestRunArtifacts(terminal);
        }

        terminal.AppendLine();
        if (_options.ShowRunSummary)
        {
            AppendTestRunResult(terminal, exitCode, assemblies);
        }

        AppendReportingStatus(terminal, assemblies);
        if (_useCompactSummary)
        {
            if (_options.ShowRunSummary && _options.ShowAssembly && assemblies.Count > 1)
            {
                AppendAssemblySummaries(terminal, assemblies.Where(static assembly => !assembly.Success));
            }

            AppendExitCodeAndUrl(terminal, exitCode, isRun: true);
            AppendHandshakeFailureRecap(terminal);
            AppendErroredAssemblyRecap(terminal);

            if (_options.ShowRunSummary && _options.ShowAssembly && !_options.ShowAssemblyStartAndComplete && assemblies.Count > 1)
            {
                AppendAssemblySummaries(terminal, assemblies.Where(static assembly => assembly.Success));
            }
        }

        if (_options.ShowRunSummary)
        {
            AppendCoverageSummary(terminal, exitCode);
            AppendFlakyTests(terminal, assemblies);
        }

        AppendSlowestTests(terminal, assemblies);
        if (_useCompactSummary)
        {
            AppendTestRunArtifacts(terminal);
        }
        else
        {
            AppendExitCodeAndUrl(terminal, exitCode, isRun: true);
            AppendHandshakeFailureRecap(terminal);
            AppendErroredAssemblyRecap(terminal);
        }
    }

    private void AppendContextualSummary(ITerminal terminal, int? exitCode, List<TestProgressState> assemblies)
    {
        (string Assembly, string? TargetFramework, string? Architecture, string? RuntimeFramework)[] unselected;
        lock (_unselectedAssembliesLock)
        {
            unselected = [.. _unselectedAssemblies];
        }

        int passed = assemblies.Count(static assembly => assembly.Success);
        int failed = assemblies.Count - passed;
        AppendExitCodeAndUrl(terminal, exitCode, isRun: true);
        terminal.AppendLine();
        terminal.Append($"##[group]{CliCommandStrings.TestRunSummary}");
        // A rejected retry or an exception after registration can refer to an existing
        // module, so these failures cannot reliably be counted as additional modules.
        bool hasModuleTotals = _handshakeFailures.IsEmpty && !_moduleExecutionIncomplete;
        if (hasModuleTotals)
        {
            terminal.Append($" {passed} {CliCommandStrings.PassedLowercase}, {failed} {CliCommandStrings.FailedLowercase}");
        }
        if (unselected.Length > 0)
        {
            terminal.Append($"{(hasModuleTotals ? "," : string.Empty)} {unselected.Length} {CliCommandStrings.SkippedLowercase} ({CliCommandStrings.NoAffectedTestsSelected})");
        }

        terminal.AppendLine();
        AppendAssemblySummaries(terminal, assemblies.Where(static assembly => !assembly.Success));
        foreach (var (assembly, targetFramework, architecture, runtimeFramework) in unselected)
        {
            terminal.Append(SingleIndentation);
            AppendUnselectedAssembly(terminal, assembly, targetFramework, architecture, runtimeFramework);
        }

        AppendAssemblySummaries(terminal, assemblies.Where(static assembly => assembly.Success));
        AppendHandshakeFailureRecap(terminal);
        AppendErroredAssemblyRecap(terminal);
        AppendReportingStatus(terminal, assemblies);
        AppendFlakyTests(terminal, assemblies);
        AppendSlowestTests(terminal, assemblies);
        terminal.AppendLine();
        terminal.AppendLine("##[endgroup]");
        AppendCoverageSummary(terminal, exitCode, contextual: true);
        int artifactCount;
        lock (_artifactsLock)
        {
            artifactCount = _artifacts.Count;
        }

        if (artifactCount > 0)
        {
            terminal.AppendLine();
            terminal.AppendLine(string.Format(CultureInfo.CurrentCulture, "##[group]" + CliCommandStrings.ArtifactCount, artifactCount));
            AppendTestRunArtifacts(terminal);
            terminal.AppendLine();
            terminal.AppendLine("##[endgroup]");
        }

        AppendTestRunResult(terminal, exitCode, assemblies);
    }

    private void AppendTestRunArtifacts(ITerminal terminal)
    {
        TestRunArtifact[] artifacts;
        lock (_artifactsLock)
        {
            artifacts = [.. _artifacts];
        }

        IEnumerable<IGrouping<bool, TestRunArtifact>> artifactGroups = artifacts.GroupBy(a => a.OutOfProcess);

        if (artifactGroups.Any())
        {
            // Add extra empty line when we will be writing any artifacts, to split it from previous output.
            terminal.AppendLine();
        }

        foreach (IGrouping<bool, TestRunArtifact> artifactGroup in artifactGroups)
        {
            string heading = artifactGroup.Key ? CliCommandStrings.OutOfProcessArtifactsProduced : CliCommandStrings.InProcessArtifactsProduced;
            terminal.AppendLine($"{SingleIndentation}{heading} {artifactGroup.Count()}");
            foreach (TestRunArtifact artifact in artifactGroup)
            {
                terminal.Append(DoubleIndentation);
                terminal.Append("- ");
                if (!string.IsNullOrWhiteSpace(artifact.TestName))
                {
                    terminal.Append(CliCommandStrings.ForTest);
                    terminal.Append(" '");
                    terminal.Append(artifact.TestName);
                    terminal.Append("': ");
                }

                terminal.AppendLink(artifact.Path, lineNumber: null);
                terminal.AppendLine();
            }
        }

    }

    private void AppendTestRunResult(ITerminal terminal, int? exitCode, List<TestProgressState> assemblies)
    {
        // Single-pass aggregation: compute all summary counters in one foreach instead of separate LINQ calls.
        int totalTests = 0;
        int totalFailedTests = 0;
        int totalSkippedTests = 0;
        int totalPassedTests = 0;
        int totalRetriedTests = 0;
        int totalRetriedExecutions = 0;
        int totalFlakyTests = 0;
        int failedAssembliesWithoutFailedTests = 0;

        foreach (TestProgressState assembly in assemblies)
        {
            totalTests += assembly.TotalTests;
            totalFailedTests += assembly.FailedTests;
            totalSkippedTests += assembly.SkippedTests;
            totalPassedTests += assembly.PassedTests;
            totalRetriedTests += assembly.RetriedTests;
            totalRetriedExecutions += assembly.RetriedExecutions;
            totalFlakyTests += assembly.ShowFlakyTests ? assembly.FlakyTests : 0;
            if (!assembly.Success)
            {
                if (assembly.FailedTests == 0)
                {
                    failedAssembliesWithoutFailedTests++;
                }
            }
        }

        // The command already applied session failures, cancellation, and per-module exit-code policies.
        bool runFailed = exitCode is null || exitCode != ExitCode.Success;
        bool ranZeroTests = totalTests == 0;
        bool zeroTestsFailure = exitCode == ExitCode.ZeroTests;
        bool minimumExpectedTestsFailure = exitCode == ExitCode.MinimumExpectedTestsPolicyViolation;
        if (!_options.ContextualModuleOutput)
        {
            AppendVerdict();
        }

        if (!_options.ContextualModuleOutput && !_useCompactSummary && _options.ShowAssembly && assemblies.Count > 1)
        {
            AppendAssemblySummaries(terminal, assemblies);
        }

        int total = totalTests;
        int failed = totalFailedTests;
        int passed = totalPassedTests;
        int skipped = totalSkippedTests;

        // If the process exited with non-zero exit code (t.Success is false)
        // And also we didn't receive any failed tests, we consider these as errors.
        // In addition, failing to handshake is also considered as an error.
        // Note: In case of handshake failure, we shouldn't add any entries to _assemblies dictionary.
        // So, this line cannot be double-counting handshake failures twice.
        int error = failedAssembliesWithoutFailedTests + _handshakeFailures.Count;
        TimeSpan runDuration = _testExecutionStartTime is not null && _testExecutionEndTime is not null ? (_testExecutionEndTime - _testExecutionStartTime).Value : TimeSpan.Zero;

        bool colorizeFailed = failed > 0;
        bool colorizeError = error > 0;
        bool colorizePassed = passed > 0 && _buildErrorsCount == 0 && failed == 0 && error == 0;
        bool colorizeSkipped = skipped > 0;

        string errorText = $"{SingleIndentation}{CliCommandStrings.ErrorColon} {error}";
        string totalText = $"{SingleIndentation}{CliCommandStrings.TotalColon} {total}";
        string failedText = $"{SingleIndentation}{CliCommandStrings.FailedColon} {failed}";
        string passedText = $"{SingleIndentation}{CliCommandStrings.SucceededColon} {passed}";
        string skippedText = $"{SingleIndentation}{CliCommandStrings.SkippedColon} {skipped}";
        string durationText = $"{SingleIndentation}{CliCommandStrings.DurationColon} ";

        if (error > 0)
        {
            terminal.SetColor(TerminalColor.DarkRed);
            terminal.AppendLine(errorText);
            terminal.ResetColor();
            terminal.AppendLine();
        }

        terminal.ResetColor();
        terminal.AppendLine(totalText);

        if (colorizeFailed)
        {
            terminal.SetColor(TerminalColor.DarkRed);
        }

        terminal.AppendLine(failedText);

        if (colorizeFailed)
        {
            terminal.ResetColor();
        }

        if (colorizePassed)
        {
            terminal.SetColor(TerminalColor.DarkGreen);
        }

        terminal.AppendLine(passedText);

        if (colorizePassed)
        {
            terminal.ResetColor();
        }

        if (colorizeSkipped)
        {
            terminal.SetColor(TerminalColor.DarkYellow);
        }

        terminal.AppendLine(skippedText);

        if (colorizeSkipped)
        {
            terminal.ResetColor();
        }

        AppendRetrySummaryLines(terminal, totalFlakyTests, totalRetriedTests, totalRetriedExecutions);

        terminal.Append(durationText);
        AppendLongDuration(terminal, runDuration, wrapInParentheses: false, colorize: false);
        terminal.AppendLine();

        if (_options.ContextualModuleOutput)
        {
            AppendVerdict();
        }

        void AppendVerdict()
        {
            terminal.SetColor(runFailed ? TerminalColor.DarkRed : ranZeroTests ? TerminalColor.Default : TerminalColor.DarkGreen);
            terminal.Append(CliCommandStrings.TestRunSummary);
            terminal.Append(' ');

            if (!runFailed)
            {
                terminal.Append(ranZeroTests
                    ? CliCommandStrings.ZeroTestsRan
                    : string.Format(CultureInfo.CurrentCulture, "{0}!", CliCommandStrings.Passed));
            }
            else if (_wasCancelled)
            {
                terminal.Append(CliCommandStrings.Aborted);
            }
            else if (minimumExpectedTestsFailure && _options.MinimumExpectedTests > 0)
            {
                terminal.Append(string.Format(CultureInfo.CurrentCulture, CliCommandStrings.MinimumExpectedTestsPolicyViolation, totalTests, _options.MinimumExpectedTests));
            }
            else if (zeroTestsFailure)
            {
                terminal.Append(CliCommandStrings.ZeroTestsRan);
            }
            else
            {
                terminal.Append(string.Format(CultureInfo.CurrentCulture, "{0}!", CliCommandStrings.Failed));
            }

            if (!_options.ShowAssembly && assemblies.Count == 1)
            {
                TestProgressState state = assemblies[0];
                terminal.SetColor(TerminalColor.DarkGray);
                terminal.Append(" - ");
                terminal.ResetColor();
                AppendAssemblyLinkTargetFrameworkAndArchitecture(terminal, state.Assembly, state.TargetFramework, state.Architecture, state.RuntimeFramework);
            }

            terminal.AppendLine();
        }
    }

    private void AppendAssemblySummaries(ITerminal terminal, IEnumerable<TestProgressState> assemblies)
    {
        bool wroteAssembly = false;
        foreach (TestProgressState assembly in assemblies)
        {
            if (_useCompactSummary && !wroteAssembly)
            {
                terminal.AppendLine();
            }

            terminal.Append(SingleIndentation);
            AppendAssemblySummary(assembly, terminal);
            wroteAssembly = true;
        }

        if (wroteAssembly)
        {
            terminal.AppendLine();
        }
    }

    /// <summary>
    /// Appends the retry accounting lines that sit between the skipped count and the duration:
    /// <c>flaky: N</c> (tests that failed at least once but eventually passed) and
    /// <c>retried: N test(s), M extra run(s)</c>. Both are omitted entirely when nothing was retried, so a run
    /// without retries keeps its historical summary byte-for-byte.
    /// </summary>
    private void AppendRetrySummaryLines(ITerminal terminal, int flakyTests, int retriedTests, int retriedExecutions)
    {
        // "flaky" is the headline value of retrying, so it is reported whenever it is non-zero unless the user
        // explicitly turned the feature off.
        if (flakyTests > 0)
        {
            terminal.SetColor(TerminalColor.DarkYellow);
            terminal.AppendLine($"{SingleIndentation}{string.Format(CultureInfo.CurrentCulture, CliCommandStrings.FlakyLowercase, flakyTests)}");
            terminal.ResetColor();
        }

        if (retriedTests > 0)
        {
            terminal.SetColor(TerminalColor.DarkGray);
            terminal.Append($"{SingleIndentation}{CliCommandStrings.RetriedColon} ");
            terminal.AppendLine(string.Format(CultureInfo.CurrentCulture, CliCommandStrings.RetriedTestsAndRuns, retriedTests, retriedExecutions));
            terminal.ResetColor();
        }
    }

    /// <summary>
    /// Appends the "Flaky tests" section listing, by name, the tests that failed at least once but whose final
    /// attempt passed. Retried tests that never recovered are deliberately not listed: they are already reported as
    /// failures with their full error output, so a second listing would only duplicate. For a single assembly a flat
    /// list is rendered; the multi-assembly orchestrator groups per assembly. No-op when the feature is off or when
    /// no test was flaky.
    /// </summary>
    private void AppendFlakyTests(ITerminal terminal, List<TestProgressState> assemblies)
    {
        if (_options.ShowAssembly && assemblies.Count > 1)
        {
            bool headerWritten = false;
            foreach (TestProgressState assembly in assemblies)
            {
                if (!assembly.ShowFlakyTests)
                {
                    continue;
                }

                IReadOnlyList<(string DisplayName, int Attempts)> flaky = assembly.GetFlakyTests();
                if (flaky.Count == 0)
                {
                    continue;
                }

                if (!headerWritten)
                {
                    terminal.AppendLine();
                    terminal.AppendLine(CliCommandStrings.FlakyTests);
                    headerWritten = true;
                }

                terminal.Append(SingleIndentation);
                AppendAssemblyLinkTargetFrameworkAndArchitecture(terminal, assembly.Assembly, assembly.TargetFramework, assembly.Architecture, assembly.RuntimeFramework);
                terminal.AppendLine();
                foreach ((string displayName, int attempts) in flaky)
                {
                    terminal.Append(DoubleIndentation);
                    AppendFlakyTestLine(terminal, displayName, attempts);
                }
            }

            return;
        }

        IReadOnlyList<(string DisplayName, int Attempts)> tests = assemblies.Count == 1 && assemblies[0].ShowFlakyTests
            ? assemblies[0].GetFlakyTests()
            : [];
        if (tests.Count == 0)
        {
            return;
        }

        terminal.AppendLine();
        terminal.AppendLine(CliCommandStrings.FlakyTests);
        foreach ((string displayName, int attempts) in tests)
        {
            terminal.Append(SingleIndentation);
            AppendFlakyTestLine(terminal, displayName, attempts);
        }
    }

    private static void AppendFlakyTestLine(ITerminal terminal, string displayName, int attempts)
    {
        terminal.Append(displayName);
        terminal.SetColor(TerminalColor.DarkGray);
        terminal.Append(' ');
        terminal.Append(CliCommandStrings.FlakyTransition);
        terminal.Append(" (");
        terminal.Append(string.Format(CultureInfo.CurrentCulture, CliCommandStrings.FlakyAttempts, attempts));
        terminal.Append(')');
        terminal.ResetColor();
        terminal.AppendLine();
    }

    /// <summary>
    /// Appends the opt-in "Slowest tests" section, ranking the longest-running tests by their reported execution
    /// duration. For a single assembly a flat list is rendered; for the multi-assembly orchestrator each assembly
    /// gets its own sub-list so the ranking stays scoped per assembly. No-op when the feature is off or when no
    /// timed tests were recorded.
    /// </summary>
    private void AppendSlowestTests(ITerminal terminal, List<TestProgressState> assemblies)
    {
        if (_options.ShowAssembly && assemblies.Count > 1)
        {
            bool headerWritten = false;
            foreach (TestProgressState assembly in assemblies)
            {
                IReadOnlyList<(string DisplayName, TimeSpan Duration)> slowest = assembly.GetSlowestTests(assembly.SlowestTestsCount);
                if (slowest.Count == 0)
                {
                    continue;
                }

                if (!headerWritten)
                {
                    terminal.AppendLine();
                    terminal.AppendLine(CliCommandStrings.SlowestTests);
                    headerWritten = true;
                }

                terminal.Append(SingleIndentation);
                AppendAssemblyLinkTargetFrameworkAndArchitecture(terminal, assembly.Assembly, assembly.TargetFramework, assembly.Architecture, assembly.RuntimeFramework);
                terminal.AppendLine();
                foreach ((string displayName, TimeSpan duration) in slowest)
                {
                    terminal.Append(DoubleIndentation);
                    AppendSlowestTestLine(terminal, displayName, duration);
                }
            }

            return;
        }

        // Single assembly: a flat list.
        int count = assemblies.Count == 1 ? assemblies[0].SlowestTestsCount : 0;
        IReadOnlyList<(string DisplayName, TimeSpan Duration)> tests = assemblies.Count == 1
            ? assemblies[0].GetSlowestTests(count)
            : [];
        if (tests.Count == 0)
        {
            return;
        }

        terminal.AppendLine();
        terminal.AppendLine(CliCommandStrings.SlowestTests);
        foreach ((string displayName, TimeSpan duration) in tests)
        {
            terminal.Append(SingleIndentation);
            AppendSlowestTestLine(terminal, displayName, duration);
        }
    }

    private static void AppendSlowestTestLine(ITerminal terminal, string displayName, TimeSpan duration)
    {
        AppendLongDuration(terminal, duration, wrapInParentheses: false);
        terminal.Append(' ');
        terminal.Append(displayName);
        terminal.AppendLine();
    }

    private void AppendHandshakeFailureRecap(ITerminal terminal)
    {
        // Re-print handshake failures captured during the run so that — even when there is a lot of
        // diagnostic output before the summary — the user sees the actionable failure context
        // (assembly, exit code, stdout, stderr) at the end of the run rather than having to scroll
        // back. See https://github.com/dotnet/sdk/issues/51608.
        HandshakeFailureRecord[] failures = _handshakeFailures.ToArray();
        if (failures.Length == 0)
        {
            return;
        }

        terminal.AppendLine();
        terminal.SetColor(TerminalColor.DarkRed);
        terminal.AppendLine(CliCommandStrings.HandshakeFailuresHeader);
        terminal.ResetColor();

        foreach (HandshakeFailureRecord failure in failures)
        {
            terminal.Append(SingleIndentation);
            if (_options.ContextualModuleOutput && !string.IsNullOrEmpty(failure.AssemblyPath))
            {
                AppendModuleIdentity(terminal, failure.AssemblyPath, failure.TargetFramework, architecture: null, trailingSpace: false);
            }
            else
            {
                AppendAssemblyLinkTargetFrameworkAndArchitecture(terminal, failure.AssemblyPath, failure.TargetFramework, architecture: null);
            }
            terminal.AppendLine();
            AppendExecutableSummary(terminal, failure.ExitCode, failure.OutputData, failure.ErrorData);
        }
    }

    private static void AppendExitCodeAndUrl(ITerminal terminal, int? exitCode, bool isRun)
    {
        // When we crash with exception we don't have any predetermined exit code, and won't write our helper message to point users to exit code overview.
        // When we succeed we also don't point users to exit code overview.
        if (exitCode == null || exitCode == 0)
        {
            return;
        }

        string description = GetExitCodeDescription(exitCode.Value);
        terminal.AppendLine(string.Format(
            CultureInfo.CurrentCulture,
            isRun ? CliCommandStrings.TestRunExitCode : CliCommandStrings.TestDiscoveryExitCode,
            exitCode,
            description));
    }

    internal static string GetExitCodeDescription(int exitCode)
        => exitCode switch
        {
            ExitCode.GenericFailure => CliCommandStrings.ExitCodeGenericFailureDescription,
            ExitCode.AtLeastOneTestFailed => CliCommandStrings.ExitCodeAtLeastOneTestFailedDescription,
            ExitCode.TestSessionAborted => CliCommandStrings.ExitCodeTestSessionAbortedDescription,
            ExitCode.InvalidPlatformSetup => CliCommandStrings.ExitCodeInvalidPlatformSetupDescription,
            ExitCode.InvalidCommandLine => CliCommandStrings.ExitCodeInvalidCommandLineDescription,
            ExitCode.TestHostProcessExitedNonGracefully => CliCommandStrings.ExitCodeTestHostProcessExitedNonGracefullyDescription,
            ExitCode.ZeroTests => CliCommandStrings.ExitCodeZeroTestsDescription,
            ExitCode.MinimumExpectedTestsPolicyViolation => CliCommandStrings.ExitCodeMinimumExpectedTestsPolicyViolationDescription,
            ExitCode.TestAdapterTestSessionFailure => CliCommandStrings.ExitCodeTestAdapterTestSessionFailureDescription,
            ExitCode.DependentProcessExited => CliCommandStrings.ExitCodeDependentProcessExitedDescription,
            ExitCode.IncompatibleProtocolVersion => CliCommandStrings.ExitCodeIncompatibleProtocolVersionDescription,
            ExitCode.TestExecutionStoppedForMaxFailedTests => CliCommandStrings.ExitCodeTestExecutionStoppedForMaxFailedTestsDescription,
            ExitCode.CoverageThresholdFailed => CliCommandStrings.ExitCodeCoverageThresholdFailedDescription,
            ExitCode.TestExecutionStoppedAtDeadline => CliCommandStrings.ExitCodeTestExecutionStoppedAtDeadlineDescription,
            _ => CliCommandStrings.ExitCodeUnknownDescription,
        };

    /// <summary>
    /// Print a build result summary to the output.
    /// </summary>
    private void AppendAssemblyResult(ITerminal terminal, TestProgressState state)
    {
        if (state.ExitCode == ExitCode.ZeroTests)
        {
            terminal.SetColor(_options.AllowZeroTests ? TerminalColor.DarkGreen : TerminalColor.DarkRed);
            terminal.Append(_options.AllowZeroTests ? CliCommandStrings.PassedLowercase : CliCommandStrings.ZeroTestsRan);
            terminal.ResetColor();
        }
        else if (!state.Success)
        {
            terminal.SetColor(TerminalColor.DarkRed);
            string text = state.FailedTests > 0
                ? string.Format(CultureInfo.CurrentCulture, CliCommandStrings.FailedWithErrors, state.FailedTests)
                : CliCommandStrings.FailedLowercase;
            terminal.Append(text);
            terminal.ResetColor();
        }
        else
        {
            terminal.SetColor(TerminalColor.DarkGreen);
            terminal.Append(CliCommandStrings.PassedLowercase);
            terminal.ResetColor();
        }
    }

    internal void TestCompleted(
        string assembly,
        string? targetFramework,
        string? architecture,
        string executionId,
        string instanceId,
        string testNodeUid,
        string displayName,
        string? informativeMessage,
        TestOutcome outcome,
        TimeSpan? duration,
        FlatException[]? exceptions,
        string? expected,
        string? actual,
        string? standardOutput,
        string? errorOutput)
    {
        TestProgressState asm = _assemblies[executionId];
        if (_showActiveTests)
        {
            asm.TestNodeResultsState?.RemoveRunningTestNode(instanceId, testNodeUid);
        }

        // Record the reported duration for the "slowest tests" summary section. All outcomes are included (a slow
        // test that then fails is still slow). Called on every completion so a retry that reports no timing clears
        // the stale duration of its earlier attempt instead of leaving it in the ranking.
        if (asm.SlowestTestsCount > 0)
        {
            asm.RecordTestDuration(testNodeUid, displayName, duration);
        }

        switch (outcome)
        {
            case TestOutcome.Error:
            case TestOutcome.Timeout:
            case TestOutcome.Canceled:
            case TestOutcome.Fail:
                asm.ReportFailedTest(testNodeUid, displayName, instanceId);
                break;
            case TestOutcome.Passed:
                asm.ReportPassingTest(testNodeUid, displayName, instanceId);
                break;
            case TestOutcome.Skipped:
                asm.ReportSkippedTest(testNodeUid, displayName, instanceId);
                break;
        }

        int attempt = asm.GetAttemptNumber(instanceId);
        _terminalWithProgress.NotifyTestCompleted();
        _terminalWithProgress.UpdateWorker(asm.SlotIndex);
        if (!_options.CollectTestMap && IsTestResultVisible(outcome, asm.TestResultVisibility))
        {
            bool isFailed = outcome is TestOutcome.Fail or TestOutcome.Error or TestOutcome.Timeout or TestOutcome.Canceled;
            _terminalWithProgress.WriteToTerminal(terminal => RenderTestCompleted(
                terminal,
                assembly,
                attempt,
                asm.IsRetry,
                targetFramework,
                architecture,
                displayName,
                informativeMessage,
                outcome,
                duration,
                exceptions,
                expected,
                actual,
                GetOutputToShow(asm.ShowStdout, standardOutput, isFailed),
                GetOutputToShow(asm.ShowStderr, errorOutput, isFailed),
                asm.RuntimeFramework));
        }
    }

    private static string? GetOutputToShow(OutputShowMode mode, string? output, bool isFailed) => mode switch
    {
        OutputShowMode.All => output,
        OutputShowMode.Failed => isFailed ? output : null,
        OutputShowMode.None => null,
        _ => throw new UnreachableException(),
    };

    private static bool IsTestResultVisible(TestOutcome outcome, TestResultVisibility visibility) => outcome switch
    {
        TestOutcome.Passed => (visibility & TestResultVisibility.Passed) != 0,
        TestOutcome.Skipped => (visibility & TestResultVisibility.Skipped) != 0,
        TestOutcome.Fail or TestOutcome.Error or TestOutcome.Timeout or TestOutcome.Canceled =>
            (visibility & TestResultVisibility.Failed) != 0,
        _ => throw new NotSupportedException(),
    };

    internal /* for testing */ void RenderTestCompleted(
        ITerminal terminal,
        string assembly,
        int attempt,
        bool isRetry,
        string? targetFramework,
        string? architecture,
        string displayName,
        string? informativeMessage,
        TestOutcome outcome,
        TimeSpan? duration,
        FlatException[]? flatExceptions,
        string? expected,
        string? actual,
        string? standardOutput,
        string? errorOutput,
        string? runtimeFramework = null)
    {
        TerminalColor color = outcome switch
        {
            TestOutcome.Error or TestOutcome.Fail or TestOutcome.Canceled or TestOutcome.Timeout => TerminalColor.DarkRed,
            TestOutcome.Skipped => TerminalColor.DarkYellow,
            TestOutcome.Passed => TerminalColor.DarkGreen,
            _ => throw new NotSupportedException(),
        };
        string outcomeText = outcome switch
        {
            TestOutcome.Fail or TestOutcome.Error => CliCommandStrings.FailedLowercase,
            TestOutcome.Skipped => CliCommandStrings.SkippedLowercase,
            TestOutcome.Canceled or TestOutcome.Timeout => $"{CliCommandStrings.FailedLowercase} ({CliCommandStrings.CancelledLowercase})",
            TestOutcome.Passed => CliCommandStrings.PassedLowercase,
            _ => throw new NotSupportedException(),
        };

        if (_options.ContextualModuleOutput)
        {
            AppendModuleIdentity(terminal, assembly, targetFramework, architecture, runtimeFramework);
        }

        terminal.SetColor(color);
        terminal.Append(outcomeText);
        if (isRetry)
        {
            terminal.SetColor(TerminalColor.DarkGray);
            terminal.Append($" ({string.Format(CliCommandStrings.Try, attempt)})");
        }
        terminal.ResetColor();
        terminal.Append(' ');
        terminal.Append(displayName);

        if (duration.HasValue)
        {
            terminal.Append(' ');
            AppendLongDuration(terminal, duration.Value);
        }

        if (!string.IsNullOrEmpty(informativeMessage))
        {
            terminal.AppendLine();
            terminal.Append(SingleIndentation);
            terminal.Append(informativeMessage);
        }

        if (_options.ShowAssembly && !_options.ContextualModuleOutput)
        {
            terminal.AppendLine();
            terminal.Append(SingleIndentation);
            terminal.Append(CliCommandStrings.FromFile);
            terminal.Append(' ');
            AppendAssemblyLinkTargetFrameworkAndArchitecture(terminal, assembly, targetFramework, architecture, runtimeFramework);
        }

        terminal.AppendLine();

        FormatErrorMessage(terminal, flatExceptions, outcome, 0);
        FormatExpectedAndActual(terminal, expected, actual);
        FormatStackTrace(terminal, flatExceptions, 0);
        FormatInnerExceptions(terminal, flatExceptions);
        FormatStandardAndErrorOutput(terminal, standardOutput, errorOutput);
    }

    private static void FormatInnerExceptions(ITerminal terminal, FlatException[]? exceptions)
    {
        if (exceptions is null || exceptions.Length == 0)
        {
            return;
        }

        for (int i = 1; i < exceptions.Length; i++)
        {
            terminal.SetColor(TerminalColor.DarkRed);
            terminal.Append(SingleIndentation);
            terminal.Append("--->");
            FormatErrorMessage(terminal, exceptions, TestOutcome.Error, i);
            FormatStackTrace(terminal, exceptions, i);
        }
    }

    private static void FormatErrorMessage(ITerminal terminal, FlatException[]? exceptions, TestOutcome outcome, int index)
    {
        string? firstErrorMessage = GetStringFromIndexOrDefault(exceptions, e => e.ErrorMessage, index);
        string? firstErrorType = GetStringFromIndexOrDefault(exceptions, e => e.ErrorType, index);
        string? firstStackTrace = GetStringFromIndexOrDefault(exceptions, e => e.StackTrace, index);
        if (string.IsNullOrWhiteSpace(firstErrorMessage) && string.IsNullOrWhiteSpace(firstErrorType) && string.IsNullOrWhiteSpace(firstStackTrace))
        {
            return;
        }

        terminal.SetColor(TerminalColor.DarkRed);

        if (firstStackTrace is null)
        {
            AppendIndentedLine(terminal, firstErrorMessage, SingleIndentation);
        }
        else if (outcome == TestOutcome.Fail)
        {
            // For failed tests, we don't prefix the message with the exception type because it is most likely an assertion specific exception like AssertionFailedException, and we prefer to show that without the exception type to avoid additional noise.
            AppendIndentedLine(terminal, firstErrorMessage, SingleIndentation);
        }
        else
        {
            AppendIndentedLine(terminal, $"{firstErrorType}: {firstErrorMessage}", SingleIndentation);
        }

        terminal.ResetColor();
    }

    private static string? GetStringFromIndexOrDefault(FlatException[]? exceptions, Func<FlatException, string?> property, int index) =>
        exceptions != null && exceptions.Length >= index + 1 ? property(exceptions[index]) : null;

    private static void FormatExpectedAndActual(ITerminal terminal, string? expected, string? actual)
    {
        if (string.IsNullOrWhiteSpace(expected) && string.IsNullOrWhiteSpace(actual))
        {
            return;
        }

        terminal.SetColor(TerminalColor.DarkRed);
        terminal.Append(SingleIndentation);
        terminal.AppendLine(CliCommandStrings.Expected);
        AppendIndentedLine(terminal, expected, DoubleIndentation);
        terminal.Append(SingleIndentation);
        terminal.AppendLine(CliCommandStrings.Actual);
        AppendIndentedLine(terminal, actual, DoubleIndentation);
        terminal.ResetColor();
    }

    private static void FormatStackTrace(ITerminal terminal, FlatException[]? exceptions, int index)
    {
        string? stackTrace = GetStringFromIndexOrDefault(exceptions, e => e.StackTrace, index);
        if (string.IsNullOrWhiteSpace(stackTrace))
        {
            return;
        }

        terminal.SetColor(TerminalColor.DarkGray);

        string[] lines = stackTrace.Split(NewLineStrings, StringSplitOptions.None);
        foreach (string line in lines)
        {
            AppendStackFrame(terminal, line);
        }

        terminal.ResetColor();
    }

    private static void FormatStandardAndErrorOutput(ITerminal terminal, string? standardOutput, string? standardError)
    {
        if (string.IsNullOrWhiteSpace(standardOutput) && string.IsNullOrWhiteSpace(standardError))
        {
            return;
        }

        terminal.SetColor(TerminalColor.DarkGray);
        if (!string.IsNullOrWhiteSpace(standardOutput))
        {
            terminal.Append(SingleIndentation);
            terminal.AppendLine(CliCommandStrings.StandardOutput);
            string? standardOutputWithoutSpecialChars = NormalizeSpecialCharacters(standardOutput);
            AppendIndentedLine(terminal, standardOutputWithoutSpecialChars, DoubleIndentation);
        }
        if (!string.IsNullOrWhiteSpace(standardError))
        {
            terminal.Append(SingleIndentation);
            terminal.AppendLine(CliCommandStrings.StandardError);
            string? standardErrorWithoutSpecialChars = NormalizeSpecialCharacters(standardError);
            AppendIndentedLine(terminal, standardErrorWithoutSpecialChars, DoubleIndentation);
        }
        terminal.ResetColor();
    }

    private void AppendModuleIdentity(ITerminal terminal, string assembly, string? targetFramework, string? architecture, string? runtimeFramework = null, bool trailingSpace = true)
        => AppendModuleIdentity(terminal, assembly, targetFramework, architecture, runtimeFramework, _options.ModuleDisplayName, trailingSpace);

    internal static void AppendModuleIdentity(ITerminal terminal, string assembly, string? targetFramework, string? architecture, string? runtimeFramework, Func<string, string?, string>? displayName, bool trailingSpace = true)
    {
        uint hash = 2166136261;
        unchecked
        {
            foreach (char character in assembly)
            {
                hash = (hash ^ character) * 16777619;
            }

            if (targetFramework is not null)
            {
                foreach (char character in targetFramework)
                {
                    hash = (hash ^ character) * 16777619;
                }
            }
        }

        terminal.SetColor((hash % 4) switch
        {
            0 => TerminalColor.Cyan,
            1 => TerminalColor.DarkCyan,
            2 => TerminalColor.Magenta,
            _ => TerminalColor.DarkMagenta,
        });
        string module = displayName?.Invoke(assembly, targetFramework) ?? assembly;
        string identity = TestFrameworkDisplay.GetDisplayName(targetFramework, architecture, runtimeFramework);
        string label = identity.Length > 0 ? $"[{module} {identity}]" : $"[{module}]";
        terminal.Append(MakeIdentityControlCharactersVisible(label));
        terminal.ResetColor();
        if (trailingSpace)
        {
            terminal.Append(' ');
        }
    }

    private static string MakeIdentityControlCharactersVisible(string text)
    {
        foreach (char character in text)
        {
            if (char.IsControl(character))
            {
                return string.Create(text.Length, text, static (buffer, value) =>
                {
                    for (int i = 0; i < value.Length; i++)
                    {
                        char current = value[i];
                        buffer[i] = char.IsControl(current) ? (char)(0x2400 + current) : current;
                    }
                });
            }
        }

        return text;
    }

    private static void AppendAssemblyLinkTargetFrameworkAndArchitecture(ITerminal terminal, string assembly, string? targetFramework, string? architecture, string? runtimeFramework = null)
    {
        terminal.AppendLink(assembly, lineNumber: null);
        string displayName = TestFrameworkDisplay.GetDisplayName(targetFramework, architecture, runtimeFramework);
        if (displayName.Length > 0)
        {
            terminal.Append(" (");
            terminal.Append(displayName);
            terminal.Append(')');
        }
    }

    internal /* for testing */ static void AppendStackFrame(ITerminal terminal, string stackTraceLine)
    {
        terminal.Append(DoubleIndentation);
        Match match = GetFrameRegex().Match(stackTraceLine);
        if (match.Success)
        {
            bool weHaveFilePathAndCodeLine = !string.IsNullOrWhiteSpace(match.Groups["code"].Value);
            terminal.Append(CliCommandStrings.StackFrameAt);
            terminal.Append(' ');

            if (weHaveFilePathAndCodeLine)
            {
                terminal.Append(match.Groups["code"].Value);
            }
            else
            {
                terminal.Append(match.Groups["code1"].Value);
            }

            if (weHaveFilePathAndCodeLine)
            {
                terminal.Append(' ');
                terminal.Append(CliCommandStrings.StackFrameIn);
                terminal.Append(' ');
                if (!string.IsNullOrWhiteSpace(match.Groups["file"].Value))
                {
                    int line = int.TryParse(match.Groups["line"].Value, out int value) ? value : 0;
                    terminal.AppendLink(match.Groups["file"].Value, line);

                    // AppendLink finishes by resetting color
                    terminal.SetColor(TerminalColor.DarkGray);
                }
            }

            terminal.AppendLine();
        }
        else
        {
            terminal.AppendLine(stackTraceLine);
        }
    }

    private static void AppendIndentedLine(ITerminal terminal, string? message, string indent)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return;
        }

        if (!message.Contains('\n'))
        {
            terminal.Append(indent);
            terminal.AppendLine(message);
            return;
        }

        string[] lines = message.Split(NewLineStrings, StringSplitOptions.None);
        foreach (string line in lines)
        {
            // Here we could check if the messages are longer than then line, and reflow them so a long line is split into multiple
            // and prepended by the respective indentation.
            // But this does not play nicely with ANSI escape codes. And if you
            // run in narrow terminal and then widen it the text does not reflow correctly. And you also have harder time copying
            // values when the assertion message is longer.
            terminal.Append(indent);
            terminal.Append(line);
            terminal.AppendLine();
        }
    }

    internal void ReleaseInvocationLifetimeWorker(string executionId)
    {
        if (_assemblies.TryGetValue(executionId, out TestProgressState? assemblyRun))
        {
            // Cleanup keeps the process alive, but its slot can be reused. Process exit still reports the summary.
            _terminalWithProgress.RemoveWorker(assemblyRun.SlotIndex);
            assemblyRun.SlotIndex = -1;
        }
    }

    internal void AssemblyRunCompleted(string executionId,
        // These parameters are useful only for "remote" runs in dotnet test, where we are reporting on multiple processes.
        // In single process run, like with testing platform .exe we report these via messages, and run exit.
        int exitCode, string? outputData, string? errorData, bool hasIncompleteTestResults = false)
    {
        // Defense in depth: under the current TestApplicationHandler routing this branch is
        // unreachable in normal operation. OnTestProcessExited only calls AssemblyRunCompleted
        // when the TestHost handshake was received (which in turn caused AssemblyRunStarted to
        // register the executionId via GetOrAddAssemblyRun); controller-only handshakes go to
        // HandshakeFailure directly. The fallback below exists only to keep stray completions
        // (e.g. one that arrives after TestExecutionCompleted's _assemblies.Clear()) or a future
        // routing regression from surfacing as a KeyNotFoundException that would bury the real
        // exit cause.
        if (!_assemblies.TryGetValue(executionId, out TestProgressState? assemblyRun))
        {
            HandshakeFailure(assemblyPath: string.Empty, targetFramework: null, exitCode, outputData ?? string.Empty, errorData ?? string.Empty);
            return;
        }

        RecordCoverageApplicationExit(exitCode);
        assemblyRun.ExitCode = exitCode;
        assemblyRun.HasIncompleteTestResults = hasIncompleteTestResults;
        assemblyRun.Success = (exitCode == ExitCode.Success || exitCode == ExitCode.ZeroTests)
            && assemblyRun.FailedTests == 0 && !hasIncompleteTestResults;
        assemblyRun.Stopwatch.Stop();

        _terminalWithProgress.RemoveWorker(assemblyRun.SlotIndex);

        if (!_isHelp && !_isDiscovery && !_options.CollectTestMap && _options.ShowAssembly && _options.ShowAssemblyStartAndComplete)
        {
            _terminalWithProgress.WriteToTerminal(terminal => AppendAssemblySummary(assemblyRun, terminal));
        }

        if (exitCode == 0 || (_options.AllowZeroTests && exitCode == ExitCode.ZeroTests))
        {
            // Report nothing, we don't want to report on success, because then we will also report on test-discovery etc.
            return;
        }

        _terminalWithProgress.WriteToTerminal(terminal =>
        {
            if (_options.ContextualModuleOutput)
            {
                AppendModuleIdentity(terminal, assemblyRun.Assembly, assemblyRun.TargetFramework, assemblyRun.Architecture, assemblyRun.RuntimeFramework);
            }

            AppendExecutableSummary(terminal, exitCode, outputData, errorData);
        });
        if (!assemblyRun.Success && assemblyRun.FailedTests == 0)
        {
            RecordErroredAssembly(assemblyRun, exitCode, outputData, errorData);
        }
    }

    internal void HandshakeFailure(string assemblyPath, string? targetFramework, int exitCode, string outputData, string errorData, bool reportEvenWhenHelp = false)
    {
        if (_isHelp && !reportEvenWhenHelp)
        {
            // Backward-compat workaround: older Microsoft.Testing.Platform versions don't perform
            // a handshake on the --help path (the host just prints help and exits). In that case
            // OnTestProcessExited routes here with the "process exited without a usable handshake"
            // payload, which is expected and should not be reported as a failure.
            //
            // Newer MTP versions (microsoft/testfx#8794) always handshake — including on --help —
            // so this workaround is only needed while older MTP versions are still in use. Explicit
            // protocol-level rejections (e.g. ExecutionMode mismatch) pass reportEvenWhenHelp=true
            // and are still surfaced.
            return;
        }

        _handshakeFailures.Enqueue(new HandshakeFailureRecord(assemblyPath, targetFramework, exitCode, outputData, errorData));

        _terminalWithProgress.WriteToTerminal(terminal =>
        {
            terminal.ResetColor();
            if (_options.ContextualModuleOutput && !string.IsNullOrEmpty(assemblyPath))
            {
                AppendModuleIdentity(terminal, assemblyPath, targetFramework, architecture: null);
            }
            else
            {
                AppendAssemblyLinkTargetFrameworkAndArchitecture(terminal, assemblyPath, targetFramework, architecture: null);
                terminal.Append(' ');
            }
            terminal.SetColor(TerminalColor.DarkRed);
            terminal.Append(_options.CollectTestMap ? CliCommandStrings.TestMapCollectionFailed : CliCommandStrings.ZeroTestsRan);
            terminal.ResetColor();
            terminal.AppendLine();
            AppendExecutableSummary(terminal, exitCode, outputData, errorData);
        });
    }

    private static void AppendExecutableSummary(ITerminal terminal, int? exitCode, string? outputData, string? errorData)
    {
        terminal.Append(CliCommandStrings.ExitCode);
        terminal.Append(": ");
        terminal.AppendLine(exitCode?.ToString(CultureInfo.CurrentCulture) ?? "<null>");
        AppendOutputWhenPresent(CliCommandStrings.StandardOutput, TruncateOutputForSummary(outputData));
        AppendOutputWhenPresent(CliCommandStrings.StandardError, errorData);

        void AppendOutputWhenPresent(string description, string? output)
        {
            if (!string.IsNullOrWhiteSpace(output))
            {
                AppendIndentedLine(terminal, $"{description}: {output}", SingleIndentation);
            }
        }
    }

    // A test host that exits with a failure often prints its entire command-line help — hundreds of
    // lines — to standard output. The classic case is an invalid argument (e.g. an unexpected value
    // for a known option): the platform reports the error on the first few lines and then dumps the
    // full usage, which buries the actual error in noise. Keep the beginning (where the real error
    // is) and the end (where trailing diagnostics tend to be) and collapse the middle so the error
    // stays easy to find. See https://github.com/dotnet/sdk/issues/52297.
    private const int StandardOutputSummaryHeadLines = 30;
    private const int StandardOutputSummaryTailLines = 10;
    private const int StandardOutputSummaryMaxLines = StandardOutputSummaryHeadLines + StandardOutputSummaryTailLines;

    internal static string? TruncateOutputForSummary(string? output)
    {
        if (string.IsNullOrWhiteSpace(output))
        {
            return output;
        }

        string[] lines = output.Split(NewLineStrings, StringSplitOptions.None);
        if (lines.Length <= StandardOutputSummaryMaxLines)
        {
            return output;
        }

        int omitted = lines.Length - StandardOutputSummaryMaxLines;
        var builder = new StringBuilder();
        for (int i = 0; i < StandardOutputSummaryHeadLines; i++)
        {
            builder.AppendLine(lines[i]);
        }

        builder.AppendLine(string.Format(CultureInfo.CurrentCulture, CliCommandStrings.TestApplicationOutputTruncated, omitted));

        for (int i = lines.Length - StandardOutputSummaryTailLines; i < lines.Length; i++)
        {
            builder.AppendLine(lines[i]);
        }

        // Drop the trailing newline so the value flows through AppendIndentedLine the same way an
        // untruncated payload would.
        return builder.ToString().TrimEnd('\r', '\n');
    }

    private static string? NormalizeSpecialCharacters(string? text)
        => text?.Replace('\0', '\x2400')
            // escape char
            .Replace('\x001b', '\x241b');

    private void AppendAssemblySummary(TestProgressState assemblyRun, ITerminal terminal)
    {
        terminal.ResetColor();

        if (_options.ContextualModuleOutput)
        {
            AppendModuleIdentity(terminal, assemblyRun.Assembly, assemblyRun.TargetFramework, assemblyRun.Architecture, assemblyRun.RuntimeFramework);
        }
        else
        {
            AppendAssemblyLinkTargetFrameworkAndArchitecture(terminal, assemblyRun.Assembly, assemblyRun.TargetFramework, assemblyRun.Architecture, assemblyRun.RuntimeFramework);
            terminal.Append(' ');
        }
        AppendAssemblyResult(terminal, assemblyRun);
        terminal.Append(' ');
        if (_options.ContextualModuleOutput)
        {
            AppendContextualTestCounts(terminal, assemblyRun);
        }
        else
        {
            AppendAssemblyTestCounts(terminal, assemblyRun);
        }
        terminal.Append(' ');
        AppendLongDuration(terminal, assemblyRun.Stopwatch.Elapsed);
        terminal.AppendLine();
    }

    private static void AppendContextualTestCounts(ITerminal terminal, TestProgressState state)
    {
        AppendCount(state.PassedTests, CliCommandStrings.PassedLowercase, TerminalColor.DarkGreen);
        terminal.Append(", ");
        AppendCount(state.FailedTests, CliCommandStrings.FailedLowercase, TerminalColor.DarkRed);
        terminal.Append(", ");
        AppendCount(state.SkippedTests, CliCommandStrings.SkippedLowercase, TerminalColor.DarkYellow);
        if (state.RetriedFailedTests > 0)
        {
            terminal.Append(", ");
            terminal.Append(CliCommandStrings.RetriedColon);
            terminal.Append(' ');
            terminal.Append(state.RetriedFailedTests.ToString("N0", CultureInfo.CurrentCulture));
        }

        void AppendCount(int count, string label, TerminalColor color)
        {
            if (count > 0)
            {
                terminal.SetColor(color);
            }

            terminal.Append(count.ToString("N0", CultureInfo.CurrentCulture));
            terminal.Append(' ');
            terminal.Append(label);
            if (count > 0)
            {
                terminal.ResetColor();
            }
        }
    }

    /// <summary>
    /// Renders a compact, per-assembly counts block that mirrors the in-progress indicator.
    /// Full-ANSI terminals get "[✓P/xF/↓S]" (with optional "/rR"); simple terminals
    /// (NoAnsi / SimpleAnsi / CI) get the ASCII "[+P/xF/?S]" form so logs stay font- and
    /// encoding-friendly. Glyphs and colors are intentionally kept in sync with the rendering in
    /// <see cref="AnsiTerminalTestProgressFrame"/> and <see cref="SimpleTerminal.RenderProgress"/>.
    /// </summary>
    private static void AppendAssemblyTestCounts(ITerminal terminal, TestProgressState assemblyRun)
    {
        int failed = assemblyRun.FailedTests;
        int passed = assemblyRun.PassedTests;
        int skipped = assemblyRun.SkippedTests;
        int retried = assemblyRun.RetriedFailedTests;

        bool unicode = terminal is AnsiTerminal;
        char passedGlyph = unicode ? '✓' : '+';
        char skippedGlyph = unicode ? '↓' : '?';

        terminal.Append('[');

        AppendGlyphCount(terminal, passedGlyph, passed, TerminalColor.DarkGreen);
        terminal.Append('/');
        AppendGlyphCount(terminal, 'x', failed, TerminalColor.DarkRed);
        terminal.Append('/');
        AppendGlyphCount(terminal, skippedGlyph, skipped, TerminalColor.DarkYellow);

        if (retried > 0)
        {
            terminal.Append('/');
            AppendGlyphCount(terminal, 'r', retried, TerminalColor.Gray);
        }

        terminal.Append(']');
    }

    private static void AppendGlyphCount(ITerminal terminal, char glyph, int count, TerminalColor color)
    {
        terminal.SetColor(color);
        terminal.Append(glyph);
        terminal.Append(count.ToString(CultureInfo.CurrentCulture));
        terminal.ResetColor();
    }

    /// <summary>
    /// Appends a long duration in human readable format such as 1h 23m 500ms.
    /// </summary>
    private static void AppendLongDuration(ITerminal terminal, TimeSpan duration, bool wrapInParentheses = true, bool colorize = true)
    {
        if (colorize)
        {
            terminal.SetColor(TerminalColor.DarkGray);
        }

        HumanReadableDurationFormatter.Append(terminal, duration, wrapInParentheses);

        if (colorize)
        {
            terminal.ResetColor();
        }
    }

    public void Dispose()
    {
        StopTestMapCollectionProgress();
        _terminalWithProgress.Dispose();
        NativeMethods.RestoreConsoleMode(_originalConsoleMode);
    }

    public void ArtifactAdded(
        bool outOfProcess, string? assembly, string? targetFramework, string? architecture,
        string? executionId, string? testName, string path, string? instanceId = null, string? sessionUid = null)
    {
        lock (_artifactsLock)
        {
            _artifacts.Add(new TestRunArtifact(outOfProcess, assembly, targetFramework, architecture, executionId, testName, path));
        }

        if (!outOfProcess)
        {
            RecordCoverageInputOrigin(path, executionId, instanceId, sessionUid);
        }
        else
        {
            CoverageArtifactReplaced(path);
        }
    }

    public void RemoveArtifacts(IReadOnlySet<string> paths)
    {
        lock (_artifactsLock)
        {
            _artifacts.RemoveAll(artifact => paths.Contains(artifact.Path));
        }

        lock (_coverageLock)
        {
            foreach (string path in paths)
            {
                _mergedCoverageSummaries.Remove(path);
            }
        }
    }

    internal void WriteMessage(string text) =>
        _terminalWithProgress.WriteToTerminal(terminal =>
        {
            terminal.Append(text);
        });

    internal void WriteModuleMessage(string assembly, string? targetFramework, string? architecture, string text, SystemConsoleColor? color = null, CancellationToken cancellationToken = default)
    {
        if (!_options.ContextualModuleOutput)
        {
            WriteMessage(text);
            return;
        }

        _terminalWithProgress.WriteToTerminal(terminal =>
        {
            int start = 0;
            bool previousLineWasCommand = false;
            while (start < text.Length)
            {
                int newline = text.IndexOf('\n', start);
                int end = newline < 0 ? text.Length : newline;
                bool hasCarriageReturn = newline >= 0 && end > start && text[end - 1] == '\r';
                string line = text.Substring(start, end - start - (hasCarriageReturn ? 1 : 0));
                bool command = line.Contains("##vso[", StringComparison.Ordinal)
                    || line.Contains("##[", StringComparison.Ordinal)
                    || line.TrimStart().StartsWith("::", StringComparison.Ordinal);
                if (command && !previousLineWasCommand)
                {
                    terminal.ResetColor();
                    terminal.AppendLine();
                }
                else if (!command)
                {
                    AppendModuleIdentity(terminal, assembly, targetFramework, architecture);
                    if (color is not null)
                    {
                        terminal.SetColor(ToTerminalColor(color.ConsoleColor));
                    }
                }

                terminal.Append(line);
                if (!command && color is not null)
                {
                    terminal.ResetColor();
                }

                if (newline >= 0)
                {
                    terminal.Append(hasCarriageReturn ? "\r\n" : "\n");
                    start = newline + 1;
                }
                else
                {
                    terminal.AppendLine();
                    break;
                }

                previousLineWasCommand = command;
            }
        }, cancellationToken);
    }

    internal void WriteInformationMessage(string text) =>
        _terminalWithProgress.WriteToTerminal(terminal =>
        {
            terminal.AppendLine(text);
        });

    internal void WriteWarningMessage(string text) =>
        _terminalWithProgress.WriteToTerminal(terminal =>
        {
            terminal.SetColor(TerminalColor.DarkYellow);
            terminal.AppendLine(text);
            terminal.ResetColor();
        });

    internal void WriteErrorMessage(string text) =>
        _terminalWithProgress.WriteToTerminal(terminal =>
        {
            terminal.SetColor(TerminalColor.DarkRed);
            terminal.AppendLine(text);
            terminal.ResetColor();
        });

    /// <summary>
    /// Let the user know that cancellation was triggered.
    /// </summary>
    public void StartCancelling()
    {
        if (_wasCancelled)
        {
            return;
        }

        _wasCancelled = true;
        _terminalWithProgress.WriteToTerminal(terminal =>
        {
            terminal.AppendLine();
            terminal.AppendLine(CliCommandStrings.CancellingTestSession);
            terminal.AppendLine(CliCommandStrings.PressCtrlCAgainToForceExit);
            terminal.AppendLine();
        });
    }

    public void MarkCancelled()
    {
        _wasCancelled = true;
    }

    internal void TestDiscovered(
        string executionId,
        DiscoveredTestInfo test)
    {
        if (!_isDiscovery)
        {
            // Don't count discovered tests if we are not in discovery mode.
            // NOTE: DiscoverTest call increments PassedTests, so it must not be called when we get discovery message in run mode.
            // Also, don't bother adding discovered tests to the DiscoveredTests list when the list is only used in discovery mode.
            return;
        }

        TestProgressState asm = _assemblies[executionId];

        // TODO: add mode for discovered tests to the progress bar - jajares
        asm.DiscoverTest(test);
        _terminalWithProgress.UpdateWorker(asm.SlotIndex);
    }

    public void AppendTestDiscoverySummary(ITerminal terminal, int? exitCode)
    {
        if (_options.ListTestsFormat == TestListFormat.Json)
        {
            AppendTestDiscoveryJson(terminal);
            return;
        }

        terminal.AppendLine();

        var assemblies = _assemblies.Select(asm => asm.Value).OrderBy(a => a.Assembly).Where(a => a is not null).ToList();

        int totalTests = _assemblies.Values.Sum(a => a.TotalTests);
        bool runFailed = _wasCancelled || totalTests < 1 || exitCode != ExitCode.Success;

        foreach (TestProgressState assembly in assemblies)
        {
            List<DiscoveredTestInfo> discoveredTestNames = assembly.DiscoveredTestNames;
            terminal.Append(string.Format(CultureInfo.CurrentCulture, CliCommandStrings.DiscoveredTestsInAssembly, discoveredTestNames.Count));
            terminal.Append(" - ");
            AppendAssemblyLinkTargetFrameworkAndArchitecture(terminal, assembly.Assembly, assembly.TargetFramework, assembly.Architecture, assembly.RuntimeFramework);
            terminal.AppendLine();
            foreach (DiscoveredTestInfo test in discoveredTestNames)
            {
                if (test.DisplayName is not null)
                {
                    terminal.Append(SingleIndentation);
                    terminal.Append(test.DisplayName);
                    if (!string.IsNullOrEmpty(test.FilePath))
                    {
                        terminal.Append(" [");
                        terminal.Append(test.FilePath);
                        if (test.LineNumber is > 0)
                        {
                            terminal.Append(':');
                            terminal.Append(test.LineNumber.Value.ToString(CultureInfo.InvariantCulture));
                        }

                        terminal.Append(']');
                    }

                    terminal.AppendLine();
                }
            }

            terminal.AppendLine();
        }

        terminal.SetColor(runFailed ? TerminalColor.DarkRed : TerminalColor.DarkGreen);
        if (assemblies.Count <= 1)
        {
            terminal.AppendLine(string.Format(CultureInfo.CurrentCulture, CliCommandStrings.TestDiscoverySummarySingular, totalTests));
        }
        else
        {
            terminal.AppendLine(string.Format(CultureInfo.CurrentCulture, CliCommandStrings.TestDiscoverySummary, totalTests, assemblies.Count));
        }

        terminal.ResetColor();
        terminal.AppendLine();

        if (_wasCancelled)
        {
            terminal.Append(CliCommandStrings.Aborted);
            terminal.AppendLine();
        }

        AppendExitCodeAndUrl(terminal, exitCode, isRun: false);
    }

    private void AppendTestDiscoveryJson(ITerminal terminal)
    {
        var assemblies = _assemblies.Select(asm => asm.Value).Where(a => a is not null).OrderBy(a => a.Assembly).ToList();

        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteString("version", DiscoveryJsonVersion);
            writer.WriteStartArray("testContainers");

            foreach (TestProgressState assembly in assemblies)
            {
                writer.WriteStartObject();
                writer.WriteString("assemblyPath", assembly.Assembly);
                WriteNullableString(writer, "targetFramework", assembly.TargetFramework);
                WriteNullableString(writer, "architecture", assembly.Architecture);

                writer.WriteStartArray("tests");
                foreach (DiscoveredTestInfo test in assembly.DiscoveredTestNames)
                {
                    writer.WriteStartObject();
                    WriteNullableString(writer, "uid", test.Uid);
                    WriteNullableString(writer, "displayName", test.DisplayName);
                    WriteNullableString(writer, "namespace", test.Namespace);
                    WriteNullableString(writer, "typeName", test.TypeName);
                    WriteNullableString(writer, "methodName", test.MethodName);

                    writer.WriteStartArray("parameterTypeFullNames");
                    foreach (string parameterTypeFullName in test.ParameterTypeFullNames)
                    {
                        writer.WriteStringValue(parameterTypeFullName);
                    }

                    writer.WriteEndArray();

                    writer.WriteStartArray("traits");
                    foreach ((string key, string value) in test.Traits)
                    {
                        writer.WriteStartObject();
                        writer.WriteString("key", key);
                        writer.WriteString("value", value);
                        writer.WriteEndObject();
                    }

                    writer.WriteEndArray();

                    WriteNullableString(writer, "filePath", test.FilePath);
                    if (test.LineNumber is { } lineNumber)
                    {
                        writer.WriteNumber("lineNumber", lineNumber);
                    }
                    else
                    {
                        writer.WriteNull("lineNumber");
                    }

                    writer.WriteEndObject();
                }

                writer.WriteEndArray();
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        terminal.Append(Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length));
        terminal.AppendLine();
    }

    private static void WriteNullableString(Utf8JsonWriter writer, string propertyName, string? value)
    {
        if (value is null)
        {
            writer.WriteNull(propertyName);
        }
        else
        {
            writer.WriteString(propertyName, value);
        }
    }

    public void AssemblyDiscoveryCompleted(int testCount) =>
        _terminalWithProgress.WriteToTerminal(terminal => terminal.Append($"Found {testCount} tests"));

    private static TerminalColor ToTerminalColor(ConsoleColor consoleColor)
        => consoleColor switch
        {
            ConsoleColor.Black => TerminalColor.Black,
            ConsoleColor.DarkBlue => TerminalColor.DarkBlue,
            ConsoleColor.DarkGreen => TerminalColor.DarkGreen,
            ConsoleColor.DarkCyan => TerminalColor.DarkCyan,
            ConsoleColor.DarkRed => TerminalColor.DarkRed,
            ConsoleColor.DarkMagenta => TerminalColor.DarkMagenta,
            ConsoleColor.DarkYellow => TerminalColor.DarkYellow,
            ConsoleColor.DarkGray => TerminalColor.DarkGray,
            ConsoleColor.Gray => TerminalColor.Gray,
            ConsoleColor.Blue => TerminalColor.Blue,
            ConsoleColor.Green => TerminalColor.Green,
            ConsoleColor.Cyan => TerminalColor.Cyan,
            ConsoleColor.Red => TerminalColor.Red,
            ConsoleColor.Magenta => TerminalColor.Magenta,
            ConsoleColor.Yellow => TerminalColor.Yellow,
            ConsoleColor.White => TerminalColor.White,
            _ => TerminalColor.Default,
        };

    internal void RefreshProgress() => _terminalWithProgress.RefreshProgress();

    public void TestInProgress(
        string assembly,
        string? targetFramework,
        string? architecture,
        string executionId,
        string instanceId,
        string testNodeUid,
        string displayName)
    {
        TestProgressState asm = _assemblies[executionId];

        if (_showActiveTests)
        {
            TestNodeResultsState testNodeResultsState = asm.GetOrCreateTestNodeResultsState(
                () => new(Interlocked.Increment(ref _counter)));
            testNodeResultsState.AddRunningTestNode(
                Interlocked.Increment(ref _counter), instanceId, testNodeUid, displayName, CreateStopwatch());
        }

        _terminalWithProgress.UpdateWorker(asm.SlotIndex);
    }

    private readonly record struct HandshakeFailureRecord(
        string AssemblyPath,
        string? TargetFramework,
        int ExitCode,
        string OutputData,
        string ErrorData);
}
