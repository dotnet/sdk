// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.CommandLine;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
#if !CLI_AOT
using Microsoft.Build.Definition;
using Microsoft.Build.Evaluation;
using Microsoft.Build.Execution;
#endif
using Microsoft.DotNet.Cli.CommandLine;
using Microsoft.DotNet.Cli.Commands.Run;
using Microsoft.DotNet.Cli.Commands.Test.Terminal;
using Microsoft.DotNet.Cli.Extensions;
using Microsoft.DotNet.Cli.Telemetry;
using Microsoft.DotNet.Cli.Utils;
using Microsoft.DotNet.ProjectTools;
#if !CLI_AOT
using Microsoft.DotNet.FileBasedPrograms;
#endif

namespace Microsoft.DotNet.Cli.Commands.Test;

internal partial class MicrosoftTestingPlatformTestCommand
{
    private const string CommandLineOptionsConfigurationPropertyName = "commandLineOptions";
    private const string CommandLineOptionDefaultsConfigurationPropertyName = "commandLineOptionDefaults";
    private const string IgnoreExitCodeOptionName = "--ignore-exit-code";
    private const string MinimumExpectedTestsOptionName = "--minimum-expected-tests";
    private const string OutputOptionName = "--output";
    private const string RetryFailedTestsOptionName = "--retry-failed-tests";
    private const string ShowFlakyTestsOptionName = "--show-flaky-tests";
    private const string ShowSlowestTestsOptionName = "--show-slowest-tests";
    private const string ShowStdoutOptionName = "--show-stdout";
    private const string ShowStderrOptionName = "--show-stderr";
    private const string ShowTestResultsOptionName = "--show-test-results";
    private const string TestConfigurationFileSuffix = ".testconfig.json";
    private const string TestingPlatformExitCodeIgnoreEnvironmentVariable = "TESTINGPLATFORM_EXITCODE_IGNORE";
    private const string ZeroTestsPolicyOptionName = "--zero-tests-policy";
    private const string ZeroTestsPolicyStrictArgument = "strict";

    public int Run(ParseResult parseResult, bool isHelp, CancellationToken cancellationToken)
    {
        var definition = (TestCommandDefinition.MicrosoftTestingPlatform)parseResult.CommandResult.Command;
        ProgramStatusReporter programStatus = ProgramStatusReporter.Create(
            isHelp,
            noAnsi: parseResult.HasOption(definition.NoAnsiOption),
            noProgress: parseResult.HasOption(definition.NoProgressOption),
            isJsonDiscovery: parseResult.HasOption(definition.ListTestsOption)
                && GetListTestsFormat(parseResult, definition) == TestListFormat.Json);
        return RunWithProgramStatus(programStatus, () => RunCore(parseResult, isHelp, programStatus, cancellationToken), cancellationToken);
    }

    /// <summary>
    /// Reports the command-level program status around the whole invocation, including build and setup.
    /// The final state is written only after the command, its cleanup, and post-processing have produced
    /// the authoritative exit code.
    /// </summary>
    internal static int RunWithProgramStatus(
        ProgramStatusReporter programStatus,
        Func<int> run,
        CancellationToken cancellationToken,
        Func<bool>? isSignalTerminationRequested = null)
    {
        isSignalTerminationRequested ??= static () => ProcessLifecycle.IsSignalTerminationRequested;
        programStatus.ReportWorking();
        int exitCode = ExitCode.GenericFailure;

        // Forced exits (second Ctrl+C, the soft-cancellation timeout, SIGTERM) call Environment.Exit and skip
        // the finally block below; process-exit handlers still run, so report the final state from there,
        // bounded so that an unavailable terminal cannot keep the process alive.
        EventHandler onProcessExit = (_, _) => programStatus.ReportCompletedBeforeExit(
            Environment.ExitCode,
            userCancelled: isSignalTerminationRequested());
        AppDomain.CurrentDomain.ProcessExit += onProcessExit;
        try
        {
            exitCode = run();
            return exitCode;
        }
        finally
        {
            AppDomain.CurrentDomain.ProcessExit -= onProcessExit;

            // Policy cancellations (timeout, maximum failed tests) keep their exit code and report error;
            // only an interruption by the user or a termination signal reports idle. SIGTERM cancels only
            // the forceful token, so the run can return with this token uncancelled before the process exits.
            programStatus.ReportCompleted(
                exitCode,
                userCancelled: cancellationToken.IsCancellationRequested || isSignalTerminationRequested());
        }
    }

    private int RunCore(ParseResult parseResult, bool isHelp, ProgramStatusReporter programStatus, CancellationToken cancellationToken)
    {
        var definition = (TestCommandDefinition.MicrosoftTestingPlatform)parseResult.CommandResult.Command;
        string invocationWorkingDirectory = Directory.GetCurrentDirectory();

        BuildOptions buildOptions = TestCommandOptions.GetBuildOptions(parseResult);
        (buildOptions, bool forwardedCollectTestMap, bool forwardedAffectedTests) =
            NormalizeForwardedAffectedTestsOptions(buildOptions);
        bool forwardedMinimumExpectedTests = HasForwardedOption(
            buildOptions.TestApplicationArguments,
            MinimumExpectedTestsOptionName);
        OutputOptions outputOption = parseResult.GetValue(definition.OutputOption);
        bool outputOptionSpecified = parseResult.HasOption(definition.OutputOption);
        TestApplicationSettings fallbackTestApplicationSettings =
            GetEffectiveTestApplicationSettings(
                module: null,
                buildOptions,
                outputOption,
                outputOptionSpecified);

        bool collectTestMap = parseResult.HasOption(definition.CollectTestMapOption) || forwardedCollectTestMap;
        bool affectedTests = parseResult.HasOption(definition.AffectedTestsOption) || forwardedAffectedTests;
        ValidateAffectedTestsOptions(
            definition,
            parseResult,
            collectTestMap,
            affectedTests,
            forwardedMinimumExpectedTests);

#if !CLI_AOT
        ValidationUtility.ValidateMutuallyExclusiveOptions(parseResult, buildOptions.PathOptions);

        // --list-devices and --list-tests describe incompatible behaviors: the former lists
        // devices and exits without building, the latter discovers tests in built assemblies.
        if (buildOptions.ListDevices && parseResult.HasOption(definition.ListTestsOption))
        {
            throw new GracefulException(CliCommandStrings.CmdListDevicesAndListTestsMutuallyExclusive);
        }

        if (buildOptions.ListDevices && (collectTestMap || affectedTests))
        {
            throw new GracefulException(CliCommandStrings.CmdListDevicesAndAffectedTestsMutuallyExclusive);
        }

        // --list-devices and --device require a project to evaluate; --test-modules bypasses
        // project evaluation entirely, so the combination is meaningless.
        if (buildOptions.PathOptions.TestModules is not null
            && (buildOptions.ListDevices || !string.IsNullOrWhiteSpace(buildOptions.Device)))
        {
            throw new GracefulException(CliCommandStrings.CmdDeviceOptionsRequireProject);
        }

        if (buildOptions.PathOptions.ProjectOrSolutionPath is { } projectOrSolutionPath
            && VirtualProjectBuilder.IsValidEntryPointPath(projectOrSolutionPath)
            && (buildOptions.ListDevices || !string.IsNullOrWhiteSpace(buildOptions.Device)))
        {
            throw new GracefulException(CliCommandStrings.CmdDeviceOptionsNotSupportedForFileBasedApps);
        }
#endif

#if CLI_AOT
        var testHandler = new TestModulesFilterHandler(buildOptions.PathOptions.TestModules!, parseResult);
        if (!testHandler.Initialize(cancellationToken))
        {
            return ExitCode.GenericFailure;
        }

        (bool responseFileCollectTestMap, bool responseFileAffectedTests, bool responseFileMinimumExpectedTests) =
            DetectAffectedTestsOptionsInForwardedResponseFiles(
                buildOptions.TestApplicationArguments,
                testHandler.GetTestApplicationWorkingDirectories(),
                invocationWorkingDirectory);
        collectTestMap |= responseFileCollectTestMap;
        affectedTests |= responseFileAffectedTests;
        forwardedCollectTestMap |= responseFileCollectTestMap;
        forwardedAffectedTests |= responseFileAffectedTests;
        forwardedMinimumExpectedTests |= responseFileMinimumExpectedTests;
#else
        // Resolve trace paths before a strict MT build session takes ownership of the process directory.
        _ = Logger.TraceEnabled;

        FacadeLogger? logger = LoggerUtility.DetermineBinlogger([.. buildOptions.MSBuildArgs], "dotnet-test");
        ITestHandler testHandler;
        MSBuildSession? buildSession = null;
        try
        {
            // --list-devices: list available devices for the project and exit early.
            // Never builds, deploys, or runs tests.
            if (buildOptions.ListDevices)
            {
                using var listDevicesSession = CreateBuildSession(buildOptions, logger);
                int listDevicesExitCode = HandleListDevices(buildOptions, listDevicesSession);
                if (listDevicesExitCode == ExitCode.Success)
                {
                    listDevicesSession.Complete();
                }

                return listDevicesExitCode;
            }

            // When --device is specified, force single target framework selection because
            // a device is platform-specific and we need to know which TFM was intended.
            if (!string.IsNullOrWhiteSpace(buildOptions.Device))
            {
                buildOptions = HandleDeviceWithTargetFrameworkSelection(buildOptions, logger);
            }

            // Every MSBuild target the test command invokes itself - device selection, deployment and
            // ComputeRunArguments for every test module - runs inside this single build session, so the
            // binary log behind -bl holds one well formed build instead of one per target invocation.
            buildSession = CreateBuildSession(buildOptions, logger);

            testHandler = buildOptions.PathOptions.TestModules is { } testModules
                ? new TestModulesFilterHandler(testModules, parseResult)
                : RuntimeFeature.IsDynamicCodeSupported ? new MSBuildHandler(buildOptions, buildSession)
                    : throw new PlatformNotSupportedException("Dynamic code is not supported on this platform.");

            if (!testHandler.Initialize(cancellationToken))
            {
                return ExitCode.GenericFailure;
            }

            (bool responseFileCollectTestMap, bool responseFileAffectedTests, bool responseFileMinimumExpectedTests) =
                DetectAffectedTestsOptionsInForwardedResponseFiles(
                    buildOptions.TestApplicationArguments,
                    testHandler.GetTestApplicationWorkingDirectories(),
                    invocationWorkingDirectory);
            collectTestMap |= responseFileCollectTestMap;
            affectedTests |= responseFileAffectedTests;
            forwardedCollectTestMap |= responseFileCollectTestMap;
            forwardedAffectedTests |= responseFileAffectedTests;
            forwardedMinimumExpectedTests |= responseFileMinimumExpectedTests;

            // Ends the session on the success path, so a failure MSBuild only reports from EndBuild -
            // a binary logger failing to write, for example - is surfaced rather than swallowed.
            buildSession.Complete();
        }
        finally
        {
            // Ends the build session (and so writes its build-finished event) before the binary
            // logger behind it is shut down. A no-op once Complete() has run.
            buildSession?.Dispose();
            logger?.ReallyShutdown();
        }
#endif

        ValidateAffectedTestsOptions(
            definition,
            parseResult,
            collectTestMap,
            affectedTests,
            forwardedMinimumExpectedTests);

        TestModule[] selectedTestModules = [.. testHandler.EnumerateTestModules()];
        int testModuleCount = selectedTestModules.Length;
        int degreeOfParallelism = GetDegreeOfParallelism(parseResult, collectTestMap, testModuleCount);

        var testOptions = new TestOptions(
            IsHelp: isHelp,
            IsDiscovery: parseResult.HasOption(definition.ListTestsOption),
            ListTestsFormat: GetListTestsFormat(parseResult, definition))
        {
            CollectTestMap = collectTestMap,
            AffectedTests = affectedTests,
            CollectTestMapForwarded = forwardedCollectTestMap,
            AffectedTestsForwarded = forwardedAffectedTests,
        };

        using var output = InitializeOutput(
            degreeOfParallelism,
            parseResult,
            buildOptions,
            selectedTestModules,
            testOptions,
            fallbackTestApplicationSettings,
            programStatus);
        if (testOptions.CollectTestMap)
        {
            output.TestMapCollectionStarted(testModuleCount);
        }

        var resultsDirectoryResolver = TestResultsDirectoryResolver.Create(
            buildOptions.PathOptions,
            selectedTestModules,
            Directory.GetCurrentDirectory());

        using var testRunPolicy = new TestRunPolicy(
            testOptions.IsDiscovery || testOptions.IsHelp
                ? null
                : parseResult.GetValue(definition.MaximumFailedTestsOption),
            testOptions.IsDiscovery || testOptions.IsHelp
                ? null
                : parseResult.GetValue(definition.TimeoutOption),
            onCancellation: _ =>
            {
                output.ProgressTracker?.Freeze();
                output.MarkCancelled();
            });

        using IDisposable? lifecycleCancellationTimeout = ProcessLifecycle.IsInitialized
            ? ProcessLifecycle.OverrideSoftCancellationTimeout(Timeout.InfiniteTimeSpan)
            : null;
        using var ctrlC = new CtrlCCancellationManager(
            () =>
            {
                output.ProgressTracker?.Freeze();
                programStatus.MarkUserCancelled();
                output.StartCancelling();
            },
            exitCode =>
            {
                programStatus.ReportForcedExit();
                Environment.Exit(exitCode);
            },
            subscribeToConsole: !ProcessLifecycle.IsInitialized,
            cooperativeCancellationToken: cancellationToken,
            forcefulCancellationToken: ProcessLifecycle.IsInitialized
                ? ProcessLifecycle.ForcefulCancellationToken
                : default);
        using var queueCancellation = CancellationTokenSource.CreateLinkedTokenSource(ctrlC.Token, testRunPolicy.Token);
        var artifactPostProcessingManager = new ArtifactPostProcessingManager(
            enabled: ShouldPostProcessArtifacts(
                testOptions,
                parseResult.GetValue(definition.NoArtifactPostProcessingOption),
                cancellationRequested: false),
            cancellationToken: ctrlC.Token);
        int? exitCode = null;
        TestRunCancellationReason cancellationReason = TestRunCancellationReason.None;
        try
        {
            var actionQueue = new TestApplicationActionQueue(
                degreeOfParallelism,
                buildOptions,
                testOptions,
                resultsDirectoryResolver,
                output,
                OnHelpRequested,
                ctrlC,
                artifactPostProcessingManager,
                testRunPolicy,
                queueCancellation.Token,
                outputOption,
                outputOptionSpecified,
                fallbackTestApplicationSettings,
                ApplyRunPolicies);
            exitCode = testHandler.RunTestApplications(actionQueue);

            if (artifactPostProcessingManager.IsEnabled && testModuleCount > 0 && !ctrlC.Token.IsCancellationRequested)
            {
                // Required CI summaries must see the final test-policy verdict, not the raw
                // module exit codes or a count reconstructed from potentially missing fragments.
                ArtifactPostProcessingRunSummary runSummary = output.CreateRunSummary(
                    DateTimeOffset.Now, exitCode.Value, testModuleCount);
                artifactPostProcessingManager.ExecuteAsync(
                    buildOptions, output, ctrlC, cancellationReason, runSummary).GetAwaiter().GetResult();
            }

            // A user cancellation during reporting is distinct from a best-effort worker failure.
            exitCode = actionQueue.ApplyExitCodeIgnorePolicy(GetCancellationExitCode(
                exitCode.Value,
                ctrlC.Token.IsCancellationRequested,
                cancellationReason));
            cancellationToken.ThrowIfCancellationRequested();
            return exitCode.Value;
        }
        finally
        {
            output.TestExecutionCompleted(
                DateTimeOffset.Now,
                GetExitCodeForReporting(exitCode, cancellationToken.IsCancellationRequested));
        }

        int ApplyRunPolicies(TestApplicationActionQueue actionQueue, int aggregateExitCode)
        {
            cancellationReason = testRunPolicy.Complete();
            aggregateExitCode = GetCancellationExitCode(
                aggregateExitCode,
                ctrlC.Token.IsCancellationRequested,
                cancellationReason);

            if (aggregateExitCode == ExitCode.Success && output.HasHandshakeFailure)
            {
                aggregateExitCode = ExitCode.GenericFailure;
            }

            if (aggregateExitCode == ExitCode.Success &&
                parseResult.HasOption(definition.MinimumExpectedTestsOption) &&
                parseResult.GetValue(definition.MinimumExpectedTestsOption) is { } minimumExpectedTests &&
                output.TotalTests < minimumExpectedTests)
            {
                aggregateExitCode = ExitCode.MinimumExpectedTestsPolicyViolation;
            }
            else if (aggregateExitCode == ExitCode.Success &&
                !isHelp &&
                !parseResult.HasOption(definition.MinimumExpectedTestsOption) &&
                ShouldFailForNoExecutedTests(
                    testOptions.IsAffectedTestsMode,
                    actionQueue.FailOnAllSkippedTests,
                    output.TotalTests,
                    output.SkippedTests))
            {
                // Per-module zero-test exits are normalized by the queue; decide the whole-run verdict before cleanup.
                aggregateExitCode = ExitCode.ZeroTests;
            }

            return actionQueue.ApplyExitCodeIgnorePolicy(aggregateExitCode);
        }
    }

    internal static int? GetExitCodeForReporting(int? exitCode, bool cancellationRequested)
        => cancellationRequested && exitCode == ExitCode.Success
            ? ExitCode.TestSessionAborted
            : exitCode;

    /// <summary>
    /// Decides whether the artifacts of a finished run should be consolidated.
    /// </summary>
    /// <remarks>
    /// Help and discovery produce no artifacts to merge, <c>--no-artifact-post-processing</c> is the
    /// explicit opt-out, and Ctrl+C is an unconditional user cancellation. Policy-truncated runs
    /// continue into planning, which selects only processors that explicitly advertised support for
    /// the incomplete set of complete artifacts observed before cancellation.
    /// </remarks>
    internal static bool ShouldPostProcessArtifacts(
        TestOptions testOptions,
        bool noArtifactPostProcessingRequested,
        bool cancellationRequested)
        => !testOptions.IsHelp
            && !testOptions.IsDiscovery
            && !testOptions.CollectTestMap
            && !noArtifactPostProcessingRequested
            && !cancellationRequested;

    internal static (BuildOptions BuildOptions, bool CollectTestMap, bool AffectedTests) NormalizeForwardedAffectedTestsOptions(
        BuildOptions buildOptions)
    {
        bool collectTestMap = false;
        bool affectedTests = false;
        ImmutableArray<string>.Builder remainingArguments = ImmutableArray.CreateBuilder<string>();
        foreach (string argument in buildOptions.TestApplicationArguments)
        {
            if (IsAffectedTestsOption(argument, TestCommandDefinition.MicrosoftTestingPlatform.CollectTestMapOptionName))
            {
                collectTestMap = true;
                remainingArguments.Add(argument);
            }
            else if (IsAffectedTestsOption(argument, TestCommandDefinition.MicrosoftTestingPlatform.AffectedTestsOptionName))
            {
                affectedTests = true;
                remainingArguments.Add(argument);
            }
            else
            {
                remainingArguments.Add(argument);
            }
        }

        return (
            buildOptions with { TestApplicationArguments = remainingArguments.ToImmutable() },
            collectTestMap,
            affectedTests);
    }

    private static void ValidateAffectedTestsOptions(
        TestCommandDefinition.MicrosoftTestingPlatform definition,
        ParseResult parseResult,
        bool collectTestMap,
        bool affectedTests,
        bool forwardedMinimumExpectedTests)
    {
        if (!definition.AffectedTestsEnabled && (collectTestMap || affectedTests))
        {
            throw new GracefulException(
                string.Format(
                    CliCommandStrings.CmdAffectedTestsFeatureDisabled,
                    TestCommandDefinition.MicrosoftTestingPlatform.EnableAffectedTestsEnvironmentVariable));
        }

        if (collectTestMap && affectedTests)
        {
            throw new GracefulException(CliCommandStrings.CmdAffectedTestsOptionsMutuallyExclusive);
        }

        if (collectTestMap && parseResult.HasOption(definition.MaxParallelTestModulesOption))
        {
            throw new GracefulException(CliCommandStrings.CmdCollectTestMapCannotRunModulesInParallel);
        }

        if (collectTestMap &&
            (parseResult.HasOption(definition.MinimumExpectedTestsOption) || forwardedMinimumExpectedTests))
        {
            throw new GracefulException(CliCommandStrings.CmdCollectTestMapCannotRequireMinimumTests);
        }
    }

    internal static (bool CollectTestMap, bool AffectedTests, bool MinimumExpectedTests) DetectAffectedTestsOptionsInForwardedResponseFiles(
        ImmutableArray<string> testApplicationArguments,
        IEnumerable<string?> testApplicationWorkingDirectories,
        string invocationWorkingDirectory)
    {
        var workingDirectories = testApplicationWorkingDirectories
            .Select(directory => string.IsNullOrEmpty(directory)
                ? invocationWorkingDirectory
                : Path.GetFullPath(directory, invocationWorkingDirectory))
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        ForwardedOptionState? commonState = null;
        bool foundInvalidResponseFile = false;
        foreach (string workingDirectory in workingDirectories)
        {
            ForwardedOptionState workingDirectoryState = default;
            foreach (string argument in testApplicationArguments)
            {
                if (argument.Length > 1 && argument[0] == '@')
                {
                    if (!TryDetectAffectedTestsOptionsInResponseFile(
                        argument[1..],
                        workingDirectory,
                        new HashSet<string>(StringComparer.Ordinal),
                        out ForwardedOptionState responseFileState))
                    {
                        foundInvalidResponseFile = true;
                        continue;
                    }

                    workingDirectoryState = workingDirectoryState.Merge(responseFileState);
                }
            }

            if (commonState is { } previousState &&
                (previousState.CollectTestMap != workingDirectoryState.CollectTestMap ||
                 previousState.AffectedTests != workingDirectoryState.AffectedTests))
            {
                throw new GracefulException(CliCommandStrings.CmdAffectedTestsResponseFilesMustBeConsistent);
            }

            commonState = workingDirectoryState with
            {
                MinimumExpectedTests =
                    (commonState?.MinimumExpectedTests ?? false) || workingDirectoryState.MinimumExpectedTests,
            };
        }

        ForwardedOptionState state = commonState ?? default;
        if (foundInvalidResponseFile && (state.CollectTestMap || state.AffectedTests))
        {
            throw new GracefulException(CliCommandStrings.CmdAffectedTestsResponseFilesMustBeConsistent);
        }

        if (foundInvalidResponseFile)
        {
            // MTP will report the response-file error. Do not partially activate a mode
            // or replace its diagnostic with an SDK validation error.
            return default;
        }

        return (state.CollectTestMap, state.AffectedTests, state.MinimumExpectedTests);
    }

    private static bool TryDetectAffectedTestsOptionsInResponseFile(
        string responseFilePath,
        string workingDirectory,
        HashSet<string> recursionStack,
        out ForwardedOptionState state)
    {
        state = default;
        string fullPath = Path.GetFullPath(responseFilePath, workingDirectory);
        if (!recursionStack.Add(fullPath) || !File.Exists(fullPath))
        {
            return false;
        }

        try
        {
            string[] tokens = [..
                File.ReadAllLines(fullPath)
                    .Select(static line => line.Trim())
                    .Where(static line => line.Length > 0 && line[0] != '#')
                    .SelectMany(SplitResponseFileLine)];

            ForwardedOptionState detectedState = default;
            foreach (string token in tokens)
            {
                if (token.Length > 1 && token[0] == '@')
                {
                    if (!TryDetectAffectedTestsOptionsInResponseFile(
                        token[1..],
                        workingDirectory,
                        recursionStack,
                        out ForwardedOptionState nestedState))
                    {
                        return false;
                    }

                    detectedState = detectedState.Merge(nestedState);
                }
                else
                {
                    if (IsAffectedTestsOption(token, TestCommandDefinition.MicrosoftTestingPlatform.CollectTestMapOptionName))
                    {
                        detectedState = detectedState with { CollectTestMap = true };
                    }
                    else if (IsAffectedTestsOption(token, TestCommandDefinition.MicrosoftTestingPlatform.AffectedTestsOptionName))
                    {
                        detectedState = detectedState with { AffectedTests = true };
                    }
                    else if (IsOption(token, MinimumExpectedTestsOptionName, allowValue: true))
                    {
                        detectedState = detectedState with { MinimumExpectedTests = true };
                    }
                }
            }

            state = detectedState;
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or FormatException)
        {
            // MTP reports response-file read and format errors. Do not replace its diagnostic here.
            return false;
        }
        finally
        {
            recursionStack.Remove(fullPath);
        }
    }

    private static bool HasForwardedOption(IReadOnlyList<string> arguments, string canonicalOption)
        => arguments.Any(argument => IsOption(argument, canonicalOption, allowValue: true));

    private static bool IsAffectedTestsOption(string argument, string canonicalOption)
        => IsOption(argument, canonicalOption, allowValue: false);

    internal static bool IsOption(string argument, string canonicalOption, bool allowValue)
    {
        if (argument.Length < 2 ||
            argument[0] != '-' ||
            (argument[1] == '-' && (argument.Length < 3 || argument[2] == '-')))
        {
            return false;
        }

        string option = argument[1] == '-' ? argument[2..] : argument[1..];
        int separatorIndex = option.IndexOfAny('=', ':');
        if (separatorIndex >= 0 && !allowValue)
        {
            return false;
        }

        ReadOnlySpan<char> optionName = separatorIndex >= 0 ? option.AsSpan(0, separatorIndex) : option;
        return optionName.Equals(canonicalOption.AsSpan().TrimStart('-'), StringComparison.OrdinalIgnoreCase);
    }

    private static IEnumerable<string> SplitResponseFileLine(string line)
    {
        int tokenStart = 0;
        int position = 0;
        bool seekingTokenStart = true;
        bool insideQuotes = false;

        while (position < line.Length)
        {
            char character = line[position];

            if (char.IsWhiteSpace(character))
            {
                if (!insideQuotes)
                {
                    if (!seekingTokenStart)
                    {
                        yield return CurrentToken();
                        tokenStart = position;
                        seekingTokenStart = true;
                    }
                    else
                    {
                        tokenStart = position;
                    }
                }
            }
            if (character == '"')
            {
                if (seekingTokenStart)
                {
                    if (insideQuotes)
                    {
                        yield return CurrentToken();
                        tokenStart = position;
                        insideQuotes = false;
                    }
                    else
                    {
                        tokenStart = position + 1;
                        insideQuotes = true;
                    }
                }
                else
                {
                    insideQuotes = !insideQuotes;
                }
            }
            else if (seekingTokenStart && !insideQuotes && !char.IsWhiteSpace(character))
            {
                seekingTokenStart = false;
                tokenStart = position;
            }

            position++;

            if (position == line.Length)
            {
                if (insideQuotes)
                {
                    throw new FormatException();
                }

                if (!seekingTokenStart)
                {
                    yield return CurrentToken();
                }
            }
        }

        string CurrentToken() => line.Substring(tokenStart, position - tokenStart).Replace("\"", string.Empty);
    }

    private readonly record struct ForwardedOptionState(
        bool CollectTestMap,
        bool AffectedTests,
        bool MinimumExpectedTests)
    {
        public ForwardedOptionState Merge(ForwardedOptionState other)
            => new(
                CollectTestMap || other.CollectTestMap,
                AffectedTests || other.AffectedTests,
                MinimumExpectedTests || other.MinimumExpectedTests);
    }

    internal static bool ShouldFailForNoExecutedTests(
        bool isAffectedTestsMode,
        bool failOnAllSkippedTests,
        int totalTests,
        int skippedTests)
        => (!isAffectedTestsMode && totalTests == 0) ||
            (failOnAllSkippedTests && totalTests > 0 && totalTests == skippedTests);

    internal static int GetCancellationExitCode(
        int exitCode,
        bool ctrlCRequested,
        TestRunCancellationReason cancellationReason)
        => ctrlCRequested
            ? ExitCode.TestSessionAborted
            : cancellationReason switch
            {
                TestRunCancellationReason.MaximumFailedTests => ExitCode.TestExecutionStoppedForMaxFailedTests,
                TestRunCancellationReason.Timeout => ExitCode.TestSessionAborted,
                _ => exitCode,
            };

    internal static bool IsStrictZeroTestsPolicy(IReadOnlyList<string> arguments)
        => string.Equals(
            GetForwardedOptionValue(arguments, ZeroTestsPolicyOptionName),
            ZeroTestsPolicyStrictArgument,
            StringComparison.OrdinalIgnoreCase);

    internal static string? GetEffectiveIgnoredExitCodes(
        IReadOnlyList<string> arguments,
        string? environmentValue,
        string? configurationValue = null)
        => !string.IsNullOrEmpty(environmentValue)
            ? environmentValue
            : GetForwardedOptionValue(arguments, IgnoreExitCodeOptionName) ?? configurationValue;

    internal static int ApplyExitCodeIgnorePolicy(int exitCode, string? ignoredExitCodes)
    {
        if (ignoredExitCodes is null)
        {
            return exitCode;
        }

        foreach (string ignoredExitCode in ignoredExitCodes.Split(';'))
        {
            if (int.TryParse(
                ignoredExitCode,
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out int parsedExitCode) &&
                parsedExitCode == exitCode)
            {
                return ExitCode.Success;
            }
        }

        return exitCode;
    }

    internal static TestApplicationPolicy GetEffectiveTestApplicationPolicy(
        TestModule? module,
        BuildOptions buildOptions)
        => GetEffectiveTestApplicationSettings(module, buildOptions, OutputOptions.Normal).Policy;

    internal static TestApplicationSettings GetEffectiveTestApplicationSettings(
        TestModule? module,
        BuildOptions buildOptions,
        OutputOptions outputOption,
        bool outputOptionSpecified = false)
    {
        IReadOnlyList<string> effectiveArguments = GetEffectiveTestApplicationArguments(module, buildOptions);
        ProjectLaunchProfile? launchProfile = module?.LaunchSettings as ProjectLaunchProfile;
        string workingDirectory = string.IsNullOrEmpty(module?.RunProperties.WorkingDirectory)
            ? Directory.GetCurrentDirectory()
            : module.RunProperties.WorkingDirectory;
        ConfigurationFileSettings configurationSettings =
            GetConfigurationFileSettings(module, buildOptions, effectiveArguments, workingDirectory);
        string? commandLineZeroTestsPolicy =
            GetForwardedOptionValue(effectiveArguments, ZeroTestsPolicyOptionName);

        var policy = new TestApplicationPolicy(
                commandLineZeroTestsPolicy is null
                    ? string.Equals(
                        configurationSettings.ZeroTestsPolicy,
                        ZeroTestsPolicyStrictArgument,
                        StringComparison.OrdinalIgnoreCase)
                    : string.Equals(
                        commandLineZeroTestsPolicy,
                        ZeroTestsPolicyStrictArgument,
                        StringComparison.OrdinalIgnoreCase),
                GetEffectiveIgnoredExitCodes(
                    effectiveArguments,
                    GetEnvironmentValue(TestingPlatformExitCodeIgnoreEnvironmentVariable),
                    configurationSettings.IgnoredExitCodes));
        OutputOptions effectiveOutputOption = GetEffectiveOutputOption(
            effectiveArguments,
            configurationSettings.Output,
            outputOption,
            outputOptionSpecified);

        return new TestApplicationSettings(
            policy,
            GetTestResultVisibility(
                effectiveOutputOption,
                effectiveArguments,
                configurationSettings.ShowTestResults),
            GetSlowestTestsCount(
                effectiveArguments,
                configurationSettings.ShowSlowestTests),
            GetShowFlakyTests(
                effectiveArguments,
                configurationSettings.ShowFlakyTests),
            HasForwardedOption(effectiveArguments, RetryFailedTestsOptionName)
                || configurationSettings.RetryFailedTests,
            GetShowOutputMode(
                effectiveArguments,
                ShowStdoutOptionName,
                configurationSettings.ShowStdout),
            GetShowOutputMode(
                effectiveArguments,
                ShowStderrOptionName,
                configurationSettings.ShowStderr))
        {
            SlowTestThreshold = GetProgressThreshold(
                GetEnvironmentValue("MTP_PROGRESS_SLOW_TEST_SECONDS"), configurationSettings.SlowTestThresholdSeconds),
        };

        string? GetEnvironmentValue(string name)
        {
            string? value = Environment.GetEnvironmentVariable(name);
            if (launchProfile is not null)
            {
                value = ApplyEnvironmentVariableOverrides(name, value, launchProfile.EnvironmentVariables);
            }

            return ApplyEnvironmentVariableOverrides(name, value, module?.EnvironmentVariables ?? buildOptions.EnvironmentVariables);
        }
    }

    internal static IReadOnlyList<string> GetEffectiveTestApplicationArguments(TestModule? module, BuildOptions buildOptions)
    {
        var parsedArguments = new List<string>();
        if (module is not null)
        {
            AddParsedArguments(module.RunProperties.Arguments, parsedArguments);
        }

        parsedArguments.AddRange(buildOptions.TestApplicationArguments);
        ProjectLaunchProfile? launchProfile = module?.LaunchSettings as ProjectLaunchProfile;
        if (launchProfile is not null && !buildOptions.NoLaunchProfileArguments)
        {
            AddParsedArguments(launchProfile.CommandLineArgs, parsedArguments);
        }

        string workingDirectory = string.IsNullOrEmpty(module?.RunProperties.WorkingDirectory)
            ? Directory.GetCurrentDirectory()
            : module.RunProperties.WorkingDirectory;
        var expandedArguments = new List<string>();
        return TryExpandResponseFileArguments(
            parsedArguments,
            workingDirectory,
            new HashSet<string>(FileUtilities.PathComparer),
            expandedArguments)
                ? expandedArguments
                : parsedArguments;
    }

    private static string? ApplyEnvironmentVariableOverrides(
        string variableName,
        string? currentValue,
        IEnumerable<KeyValuePair<string, string>> environmentVariables)
    {
        StringComparison comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        foreach ((string name, string value) in environmentVariables)
        {
            if (string.Equals(name, variableName, comparison))
            {
                currentValue = value;
            }
        }

        return currentValue;
    }

    private static ConfigurationFileSettings GetConfigurationFileSettings(
        TestModule? module,
        BuildOptions buildOptions,
        IReadOnlyList<string> effectiveArguments,
        string workingDirectory)
    {
        int forwardedConfigurationFileCount = effectiveArguments.Count(argument =>
            IsOption(
                argument,
                TestCommandDefinition.MicrosoftTestingPlatform.ConfigFileOptionName,
                allowValue: true));
        int configurationFileCount =
            forwardedConfigurationFileCount + (buildOptions.PathOptions.ConfigFilePath is null ? 0 : 1);
        if (configurationFileCount > 1)
        {
            return default;
        }

        string? configurationFilePath = forwardedConfigurationFileCount == 1
            ? GetForwardedOptionValue(
                effectiveArguments,
                TestCommandDefinition.MicrosoftTestingPlatform.ConfigFileOptionName)
            : buildOptions.PathOptions.ConfigFilePath;
        if (configurationFilePath is not null && !Path.IsPathFullyQualified(configurationFilePath))
        {
            configurationFilePath = Path.GetFullPath(configurationFilePath, workingDirectory);
        }

        if (configurationFilePath is null && module is not null && !string.IsNullOrEmpty(module.TargetPath))
        {
            configurationFilePath = Path.ChangeExtension(
                Path.GetFullPath(module.TargetPath, workingDirectory),
                TestConfigurationFileSuffix);
        }

        if (configurationFilePath is null || !File.Exists(configurationFilePath))
        {
            return default;
        }

        try
        {
            using FileStream stream = File.OpenRead(configurationFilePath);
            using JsonDocument document = JsonDocument.Parse(
                stream,
                new JsonDocumentOptions
                {
                    AllowTrailingCommas = true,
                    CommentHandling = JsonCommentHandling.Skip,
                });

            if (document.RootElement.ValueKind != JsonValueKind.Object ||
                HasDuplicatePropertyNames(document.RootElement))
            {
                return default;
            }

            JsonElement commandLineOptions = default;
            JsonElement commandLineOptionDefaults = default;
            bool hasCommandLineOptions =
                TryGetProperty(
                    document.RootElement,
                    CommandLineOptionsConfigurationPropertyName,
                    out commandLineOptions)
                && commandLineOptions.ValueKind == JsonValueKind.Object;
            bool hasCommandLineOptionDefaults =
                TryGetProperty(
                    document.RootElement,
                    CommandLineOptionDefaultsConfigurationPropertyName,
                    out commandLineOptionDefaults)
                && commandLineOptionDefaults.ValueKind == JsonValueKind.Object;
            string? slowTestThresholdSeconds =
                TryGetProperty(document.RootElement, "platformOptions", out JsonElement platformOptions) &&
                platformOptions.ValueKind == JsonValueKind.Object &&
                TryGetProperty(platformOptions, "slowTestThresholdSeconds", out JsonElement threshold)
                    ? GetConfigurationScalarValue(threshold)
                    : null;

            ConfigurationOption GetOption(string optionName)
                => hasCommandLineOptions
                    ? GetConfigurationOption(commandLineOptions, optionName)
                    : default;

            ConfigurationOption GetOptionOrDefault(string optionName)
            {
                ConfigurationOption option = GetOption(optionName);
                return !option.IsSpecified && hasCommandLineOptionDefaults
                    ? GetConfigurationOption(commandLineOptionDefaults, optionName)
                    : option;
            }

            ConfigurationOption zeroTestsPolicy = GetOption(ZeroTestsPolicyOptionName);
            ConfigurationOption ignoredExitCodes = GetOption(IgnoreExitCodeOptionName);
            ConfigurationOption showTestResults = GetOptionOrDefault(ShowTestResultsOptionName);
            ConfigurationOption showStdout = GetOptionOrDefault(ShowStdoutOptionName);
            ConfigurationOption showStderr = GetOptionOrDefault(ShowStderrOptionName);
            ConfigurationOption showSlowestTests = GetOption(ShowSlowestTestsOptionName);
            ConfigurationOption showFlakyTests = GetOption(ShowFlakyTestsOptionName);
            ConfigurationOption retryFailedTests = GetOption(RetryFailedTestsOptionName);
            ConfigurationOption output = GetOption(OutputOptionName);

            return new ConfigurationFileSettings(
                zeroTestsPolicy.Values is [string zeroTestsPolicyValue]
                    ? zeroTestsPolicyValue
                    : null,
                ignoredExitCodes.Values is [string ignoredExitCodeValue]
                    ? ignoredExitCodeValue
                    : null,
                showTestResults.Enabled ? showTestResults.Values : null,
                showSlowestTests.Enabled ? showSlowestTests.Values : null,
                showFlakyTests.IsSpecified
                    ? showFlakyTests.Enabled
                        ? showFlakyTests.Values.Count == 0
                            ? true
                            : !IsOffValue(showFlakyTests.Values[0])
                        : false
                    : null,
                retryFailedTests.IsSpecified &&
                    retryFailedTests.Enabled &&
                    retryFailedTests.Values.Count == 0,
                output.Values is [string outputValue] ? outputValue : null,
                showStdout.Enabled ? showStdout.Values : null,
                showStderr.Enabled ? showStderr.Values : null,
                slowTestThresholdSeconds);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or JsonException or ArgumentException or NotSupportedException)
        {
            // The test application reports configuration errors. Ignore this source so the SDK does not
            // replace that diagnostic with a synthesized aggregate verdict.
            Logger.LogTrace($"Failed to reconstruct test policy from '{configurationFilePath}': {exception}");
            return default;
        }
    }

    private static ConfigurationOption GetConfigurationOption(
        JsonElement commandLineOptions,
        string canonicalOption)
    {
        return TryGetProperty(commandLineOptions, canonicalOption[2..], out JsonElement configuredValue)
            ? ParseConfigurationOption(configuredValue)
            : default;
    }

    private static ConfigurationOption ParseConfigurationOption(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.False)
        {
            return new ConfigurationOption(IsSpecified: true, Enabled: false, []);
        }

        if (value.ValueKind == JsonValueKind.True)
        {
            return new ConfigurationOption(IsSpecified: true, Enabled: true, []);
        }

        if (value.ValueKind == JsonValueKind.Array)
        {
            if (value.GetArrayLength() == 0)
            {
                return default;
            }

            var values = new List<string>();
            foreach (JsonElement item in value.EnumerateArray())
            {
                if (GetConfigurationScalarValue(item) is not { } scalarValue)
                {
                    return new ConfigurationOption(IsSpecified: true, Enabled: false, []);
                }

                values.Add(scalarValue);
            }

            return new ConfigurationOption(IsSpecified: true, Enabled: true, values);
        }

        return GetConfigurationScalarValue(value) is { } configuredScalarValue
            ? new ConfigurationOption(IsSpecified: true, Enabled: true, [configuredScalarValue])
            : new ConfigurationOption(IsSpecified: true, Enabled: false, []);
    }

    private static string? GetConfigurationScalarValue(JsonElement value)
        => value.ValueKind switch
        {
            JsonValueKind.Number or JsonValueKind.String or JsonValueKind.True or JsonValueKind.False
                => value.ToString(),
            _ => null,
        };

    private readonly record struct ConfigurationOption(
        bool IsSpecified,
        bool Enabled,
        IReadOnlyList<string> Values);

    private readonly record struct ConfigurationFileSettings(
        string? ZeroTestsPolicy,
        string? IgnoredExitCodes,
        IReadOnlyList<string>? ShowTestResults,
        IReadOnlyList<string>? ShowSlowestTests,
        bool? ShowFlakyTests,
        bool RetryFailedTests,
        string? Output,
        IReadOnlyList<string>? ShowStdout,
        IReadOnlyList<string>? ShowStderr,
        string? SlowTestThresholdSeconds);

    private static bool TryGetProperty(
        JsonElement element,
        string propertyName,
        out JsonElement value)
    {
        foreach (JsonProperty property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, propertyName, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    private static bool HasDuplicatePropertyNames(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in element.EnumerateArray())
            {
                if (HasDuplicatePropertyNames(item))
                {
                    return true;
                }
            }

            return false;
        }

        if (element.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        var propertyNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (JsonProperty property in element.EnumerateObject())
        {
            if (!propertyNames.Add(property.Name) || HasDuplicatePropertyNames(property.Value))
            {
                return true;
            }
        }

        return false;
    }

    private static void AddParsedArguments(string? arguments, List<string> parsedArguments)
    {
        if (string.IsNullOrEmpty(arguments))
        {
            return;
        }

        try
        {
            parsedArguments.AddRange(SplitResponseFileLine(arguments));
        }
        catch (FormatException)
        {
            // MTP reports malformed command lines. Ignore this source when reconstructing policy so
            // the SDK does not replace the child parser's diagnostic with a synthesized verdict.
        }
    }

    private static string? GetForwardedOptionValue(IReadOnlyList<string> arguments, string canonicalOption)
    {
        for (int i = 0; i < arguments.Count; i++)
        {
            string argument = arguments[i];
            if (!IsOption(argument, canonicalOption, allowValue: true))
            {
                continue;
            }

            int separatorIndex = argument.IndexOfAny('=', ':');
            if (separatorIndex >= 0)
            {
                return Unquote(argument[(separatorIndex + 1)..]);
            }

            return i + 1 < arguments.Count ? Unquote(arguments[i + 1]) : null;
        }

        return null;
    }

    private static string Unquote(string value)
        => value.Length >= 2 &&
            ((value[0] == '\'' && value[^1] == '\'') ||
             (value[0] == '"' && value[^1] == '"'))
                ? value[1..^1]
                : value;

    private static bool TryExpandResponseFileArguments(
        IReadOnlyList<string> arguments,
        string workingDirectory,
        HashSet<string> recursionStack,
        List<string> expandedArguments)
    {
        foreach (string argument in arguments)
        {
            if (argument.Length <= 1 || argument[0] != '@')
            {
                expandedArguments.Add(argument);
                continue;
            }

            string fullPath = Path.GetFullPath(argument[1..], workingDirectory);
            if (!recursionStack.Add(fullPath) || !File.Exists(fullPath))
            {
                return false;
            }

            try
            {
                string[] responseFileArguments = [..
                    File.ReadAllLines(fullPath)
                        .Select(static line => line.Trim())
                        .Where(static line => line.Length > 0 && line[0] != '#')
                        .SelectMany(SplitResponseFileLine)];

                if (!TryExpandResponseFileArguments(
                    responseFileArguments,
                    workingDirectory,
                    recursionStack,
                    expandedArguments))
                {
                    return false;
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or FormatException)
            {
                return false;
            }
            finally
            {
                recursionStack.Remove(fullPath);
            }
        }

        return true;
    }

    private static TestListFormat GetListTestsFormat(ParseResult parseResult, TestCommandDefinition.MicrosoftTestingPlatform definition)
    {
        // '--list-tests' has ZeroOrOne arity. A bare '--list-tests' (no value) defaults to text.
        // The accepted values are constrained to 'text'/'json' by the option definition.
        string? value = parseResult.GetValue(definition.ListTestsOption);
        return string.Equals(value, TestCommandDefinition.MicrosoftTestingPlatform.ListTestsFormatJson, StringComparison.Ordinal)
            ? TestListFormat.Json
            : TestListFormat.Text;
    }

    private static TerminalTestReporter InitializeOutput(
        int degreeOfParallelism,
        ParseResult parseResult,
        BuildOptions buildOptions,
        IEnumerable<TestModule> testModules,
        TestOptions testOptions,
        TestApplicationSettings fallbackSettings,
        ProgramStatusReporter programStatus)
    {
        var definition = (TestCommandDefinition.MicrosoftTestingPlatform)parseResult.CommandResult.Command;

        var console = new SystemConsole();
        bool noProgress = !GetSharedProgressEnabled(
            parseResult.HasOption(definition.NoProgressOption),
            testModules,
            buildOptions);
        var noAnsi = parseResult.HasOption(definition.NoAnsiOption);

        // When emitting machine-readable JSON discovery output, stdout must contain only the JSON
        // document. Force off ANSI, progress rendering and the per-assembly "Discovering tests from..."
        // banners so nothing else is interleaved with the JSON.
        bool isJsonDiscovery = testOptions.IsDiscovery && testOptions.ListTestsFormat == TestListFormat.Json;
        if (isJsonDiscovery)
        {
            noProgress = true;
            noAnsi = true;
        }

        bool inCI = new CIEnvironmentDetectorForTelemetry().IsCIEnvironment();
        bool contextualModuleOutput = ShouldUseContextualModuleOutput(
            Environment.GetEnvironmentVariable("TF_BUILD"), degreeOfParallelism, testOptions);

        AnsiMode ansiMode = AnsiMode.AnsiIfPossible;
        // In LLM environments, prefer simple text output so that LLM can parse it easily.
        if (noAnsi || new LLMEnvironmentDetectorForTelemetry(environmentProvider: null).IsLLMEnvironment())
        {
            // User explicitly specified --no-ansi.
            // We should respect that.
            ansiMode = AnsiMode.NoAnsi;
        }
        else if (inCI)
        {
            ansiMode = AnsiMode.SimpleAnsi;
        }

        var output = new TerminalTestReporter(console, new TerminalTestReporterOptions()
        {
            ProgressTracker = CreateProgressTracker(
                testOptions,
                testModules.Count(),
                programStatus,
                progressEnabled: !noProgress,
                showModuleProgress: !noProgress && ansiMode == AnsiMode.AnsiIfPossible),
            ProgressTrackerRequiresLiveRenderer = !(programStatus.IsEnabled && !noProgress),
            ShowTestResults = fallbackSettings.TestResultVisibility,
            ShowProgress = !noProgress,
            ShowActiveTests = !noProgress,
            AnsiMode = ansiMode,
            ShowAssembly = !isJsonDiscovery,
            ShowAssemblyStartAndComplete = !isJsonDiscovery,
            ContextualModuleOutput = contextualModuleOutput,
            ModuleDisplayName = contextualModuleOutput ? CreateModuleDisplayNameSelector([.. testModules]) : null,
            MinimumExpectedTests = parseResult.GetValue(definition.MinimumExpectedTestsOption),
            AllowZeroTests = testOptions.IsAffectedTestsMode,
            CollectTestMap = testOptions.CollectTestMap,
            ListTestsFormat = testOptions.ListTestsFormat,
            SlowestTestsCount = fallbackSettings.SlowestTestsCount,
            ShowFlakyTests = fallbackSettings.ShowFlakyTests,
            ShowStdout = fallbackSettings.ShowStdout,
            ShowStderr = fallbackSettings.ShowStderr,
            HeartbeatSilenceThreshold = GetProgressThreshold(Environment.GetEnvironmentVariable("MTP_PROGRESS_SILENCE_SECONDS")),
            SlowTestThreshold = fallbackSettings.SlowTestThreshold ?? TimeSpan.FromSeconds(60),
        });

        // Cancellation is wired in Run() through CtrlCCancellationManager so the first Ctrl+C
        // stops scheduling without interrupting test reporting, while shared lifecycle forceful
        // cancellation kills running test app child processes.

        // Retry-specific rendering is enabled authoritatively by the retry orchestrator handshake.
        // Keep the raw option check only for older platform versions that support retries but do not
        // send that handshake, so they can still label attempt 1.
        bool isRetry = fallbackSettings.LegacyRetryEnabled;
        output.TestExecutionStarted(DateTimeOffset.Now, degreeOfParallelism, testOptions.IsDiscovery, testOptions.IsHelp, isRetry);
        return output;
    }

    /// <summary>
    /// Creates the tracker that makes the SDK advertise optional test progress, only for a real test run and only when
    /// the program status or the live terminal would show it, so a run nobody watches pays nothing for it. Progress
    /// that the user turned off, including by an option forwarded to the test applications, is never reported to the
    /// program status. <see cref="TerminalTestReporter"/> still drops a tracker that only the live terminal would use
    /// when the console cannot render it.
    /// </summary>
    internal static TestProgressTracker? CreateProgressTracker(
        TestOptions testOptions,
        int testModuleCount,
        ProgramStatusReporter programStatus,
        bool progressEnabled,
        bool showModuleProgress)
        => !testOptions.IsHelp
            && !testOptions.IsDiscovery
            && !testOptions.IsAffectedTestsMode
            && !testOptions.IsArtifactPostProcessing
            && testModuleCount > 0
            && ((progressEnabled && programStatus.IsEnabled) || showModuleProgress)
                ? new TestProgressTracker(testModuleCount, progressEnabled && programStatus.IsEnabled ? programStatus.ReportProgress : null)
                : null;

    internal static bool ShouldUseContextualModuleOutput(string? azurePipelines, int degreeOfParallelism, TestOptions testOptions)
        => bool.TryParse(azurePipelines, out bool enabled) && enabled && degreeOfParallelism > 1 &&
            !testOptions.IsHelp && !testOptions.IsDiscovery && !testOptions.CollectTestMap;

    internal static Func<string, string?, string> CreateModuleDisplayNameSelector(TestModule[] modules)
    {
        var names = new ConcurrentDictionary<(string Assembly, string? TargetFramework), string>();
        return (assembly, targetFramework) => names.GetOrAdd((assembly, targetFramework), key =>
        {
            string name = Path.GetFileNameWithoutExtension(key.Assembly);
            int matchingPaths = modules
                .Where(module => FileUtilities.PathComparer.Equals(Path.GetFileNameWithoutExtension(module.TargetPath), name) &&
                    (key.TargetFramework is null || module.TargetFramework is null ||
                     string.Equals(key.TargetFramework, module.TargetFramework, StringComparison.OrdinalIgnoreCase)))
                .Select(module => module.TargetPath)
                .Distinct(FileUtilities.PathComparer)
                .Take(2)
                .Count();
            return matchingPaths > 1 ? key.Assembly : name;
        });
    }

    internal static TimeSpan GetProgressThreshold(string? value, string? configuredValue = null)
    {
        return TimeSpan.FromSeconds(ParseSeconds(value) ?? ParseSeconds(configuredValue) ?? 60);

        static int? ParseSeconds(string? raw)
            => int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int seconds) && seconds >= 0
                ? seconds
                : null;
    }

    internal static bool GetSharedProgressEnabled(
        bool noProgress,
        IEnumerable<TestModule> testModules,
        BuildOptions buildOptions)
    {
        // Progress is shared, so honor every selected module's effective opt-out. With no modules,
        // preserve the command-line-only fallback by resolving arguments for a null module.
        return testModules.DefaultIfEmpty().All(module =>
            GetProgressEnabled(noProgress, GetEffectiveTestApplicationArguments(module, buildOptions)));
    }

    internal static bool GetProgressEnabled(bool noProgress, IReadOnlyList<string> arguments)
        => GetForwardedOptionValue(arguments, "--progress")?.ToLowerInvariant() switch
        {
            "off" or "false" or "disable" or "0" => false,
            "on" or "true" or "enable" or "1" or "auto" => true,
            _ => !noProgress && !HasForwardedOption(arguments, "--no-progress"),
        };

    internal static bool IsLegacyRetryOptionEnabled(IReadOnlyList<string> arguments)
        => HasForwardedOption(arguments, RetryFailedTestsOptionName);

    private static OutputShowMode GetShowOutputMode(
        IReadOnlyList<string> arguments,
        string optionName,
        IReadOnlyList<string>? configuredValues)
    {
        bool hasExplicitOption = HasForwardedOption(arguments, optionName);
        string? value = hasExplicitOption
            ? GetForwardedOptionValue(arguments, optionName)
            : configuredValues is [string configuredValue] ? configuredValue : null;
        if (value is null && !hasExplicitOption && configuredValues is null)
        {
            return OutputShowMode.Failed;
        }

        switch (value?.ToLowerInvariant())
        {
            case "all":
                return OutputShowMode.All;
            case "failed":
                return OutputShowMode.Failed;
            case "none":
                return OutputShowMode.None;
            default:
                // The test application owns validation of forwarded options and reports the error.
                Logger.LogTrace($"Invalid '{optionName}' arguments while reconstructing captured-output policy.");
                return OutputShowMode.Failed;
        }
    }

    internal static TestResultVisibility GetTestResultVisibility(
        OutputOptions output,
        IReadOnlyList<string> arguments,
        IReadOnlyList<string>? configuredValues = null)
    {
        TestResultVisibility visibility = TestResultVisibility.None;
        bool hasExplicitSelection = false;

        for (int i = 0; i < arguments.Count; i++)
        {
            string argument = arguments[i];
            if (!string.Equals(argument, "--show-test-results", StringComparison.Ordinal)
                && !argument.StartsWith("--show-test-results=", StringComparison.Ordinal)
                && !argument.StartsWith("--show-test-results:", StringComparison.Ordinal))
            {
                continue;
            }

            int separatorIndex = argument.IndexOfAny('=', ':');
            if (separatorIndex >= 0)
            {
                AddValues(argument[(separatorIndex + 1)..]);
                continue;
            }

            while (i + 1 < arguments.Count && !arguments[i + 1].StartsWith("-", StringComparison.Ordinal))
            {
                AddValues(arguments[++i]);
            }
        }

        if (!hasExplicitSelection && configuredValues is not null)
        {
            foreach (string configuredValue in configuredValues)
            {
                AddValues(configuredValue);
            }
        }

        if (hasExplicitSelection)
        {
            return visibility;
        }

        return output switch
        {
            OutputOptions.Minimal => TestResultVisibility.Failed,
            OutputOptions.Detailed => TestResultVisibility.All,
            _ => TestResultVisibility.Failed | TestResultVisibility.Skipped,
        };

        void AddValues(string value)
        {
            foreach (string item in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                hasExplicitSelection = true;
                visibility |= item.ToLowerInvariant() switch
                {
                    "passed" => TestResultVisibility.Passed,
                    "failed" => TestResultVisibility.Failed,
                    "skipped" => TestResultVisibility.Skipped,
                    "all" => TestResultVisibility.All,
                    "none" => TestResultVisibility.None,
                    _ => TestResultVisibility.None,
                };
            }
        }
    }

    /// <summary>
    /// Reads the Microsoft.Testing.Platform <c>--show-slowest-tests N</c> option out of the raw command line.
    /// </summary>
    /// <remarks>
    /// The option belongs to the test application, not to the 'dotnet test' CLI, so it is forwarded verbatim. Under
    /// the pipe protocol the test host's own terminal reporter is not plugged in (the SDK owns user-facing output),
    /// so the section has to be rendered by the SDK's reporter instead — which means the SDK has to observe the
    /// option. A missing, non-numeric or non-positive argument leaves the section off, mirroring the upstream
    /// option validator.
    /// </remarks>
    internal static int GetSlowestTestsCount(
        IReadOnlyList<string> arguments,
        IReadOnlyList<string>? configuredValues = null)
    {
        for (int i = 0; i < arguments.Count; i++)
        {
            string argument = arguments[i];
            if (argument.StartsWith(ShowSlowestTestsOptionName + "=", StringComparison.Ordinal) ||
                argument.StartsWith(ShowSlowestTestsOptionName + ":", StringComparison.Ordinal))
            {
                return ParseCount(argument[(ShowSlowestTestsOptionName.Length + 1)..]);
            }

            if (!string.Equals(argument, ShowSlowestTestsOptionName, StringComparison.Ordinal))
            {
                continue;
            }

            return i + 1 < arguments.Count ? ParseCount(arguments[i + 1]) : 0;
        }

        return configuredValues is [string configuredValue]
            ? ParseCount(configuredValue)
            : 0;

        static int ParseCount(string value)
            => int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int count) &&
                count >= 1
                    ? count
                    : 0;
    }

    /// <summary>
    /// Reads the Microsoft.Testing.Platform <c>--show-flaky-tests [on|off]</c> option out of the raw command line.
    /// A bare '--show-flaky-tests' means "on", which is also the default when the option is absent.
    /// See <see cref="GetSlowestTestsCount"/> for why the SDK inspects the forwarded arguments.
    /// </summary>
    internal static bool GetShowFlakyTests(
        IReadOnlyList<string> arguments,
        bool? configuredValue = null)
    {
        for (int i = 0; i < arguments.Count; i++)
        {
            string argument = arguments[i];
            if (argument.StartsWith(ShowFlakyTestsOptionName + "=", StringComparison.Ordinal) ||
                argument.StartsWith(ShowFlakyTestsOptionName + ":", StringComparison.Ordinal))
            {
                return !IsOffValue(argument[(ShowFlakyTestsOptionName.Length + 1)..]);
            }

            if (!string.Equals(argument, ShowFlakyTestsOptionName, StringComparison.Ordinal))
            {
                continue;
            }

            return i + 1 >= arguments.Count || !IsOffValue(arguments[i + 1]);
        }

        return configuredValue ?? true;
    }

    private static bool IsOffValue(string argument)
        => string.Equals(argument, "off", StringComparison.OrdinalIgnoreCase)
            || string.Equals(argument, "false", StringComparison.OrdinalIgnoreCase)
            || string.Equals(argument, "disable", StringComparison.OrdinalIgnoreCase)
            || string.Equals(argument, "0", StringComparison.Ordinal);

    private static OutputOptions GetEffectiveOutputOption(
        IReadOnlyList<string> arguments,
        string? configuredValue,
        OutputOptions fallback,
        bool fallbackSpecified)
    {
        string? value = GetForwardedOptionValue(arguments, OutputOptionName);
        if (value is null && fallbackSpecified)
        {
            return fallback;
        }

        value ??= configuredValue;
        return Enum.TryParse(value, ignoreCase: true, out OutputOptions outputOption)
            ? outputOption
            : fallback;
    }

    internal static int GetDegreeOfParallelism(
        ParseResult parseResult,
        bool collectTestMap,
        int testModuleCount)
    {
        if (testModuleCount <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(testModuleCount));
        }

        if (collectTestMap)
        {
            return 1;
        }

        var definition = (TestCommandDefinition.MicrosoftTestingPlatform)parseResult.CommandResult.Command;

        var degreeOfParallelism = parseResult.GetValue(definition.MaxParallelTestModulesOption);
        if (degreeOfParallelism <= 0)
            degreeOfParallelism = Environment.ProcessorCount;
        return Math.Min(degreeOfParallelism, testModuleCount);
    }

#if !CLI_AOT
    /// <summary>
    /// Creates the MSBuild session shared by every target the test command invokes itself. It owns the
    /// project collection all those projects have to be evaluated in; the collection has no global
    /// properties of its own, so each project passes the ones it needs when it is evaluated.
    /// </summary>
    private static MSBuildSession CreateBuildSession(BuildOptions buildOptions, FacadeLogger? logger)
        => new(SolutionAndProjectUtility.AnalyzeStandardTestMSBuildArgs(buildOptions.MSBuildArgs), logger);

    /// <summary>
    /// When --device is specified, we need to ensure a single target framework is selected
    /// because a device is platform-specific. If -f/--framework wasn't provided, this method
    /// evaluates the project to get TargetFrameworks and prompts for selection.
    /// The selected device is also added to MSBuild args so the build sees it.
    /// Solutions are rejected because each project may have its own device list, so
    /// applying a single --device value across a solution is ambiguous.
    /// </summary>
    private static BuildOptions HandleDeviceWithTargetFrameworkSelection(BuildOptions buildOptions, FacadeLogger? logger)
    {
        var msbuildArgs = SolutionAndProjectUtility.AnalyzeStandardTestMSBuildArgs(buildOptions.MSBuildArgs);

        var globalProperties = CommonRunHelpers.GetGlobalPropertiesFromArgs(msbuildArgs);

        // Device selection requires a single project (each project may have its own
        // device list). Reject solutions up front, regardless of whether -f/--framework
        // was provided, so `--device` + `-f` + `--solution` fails the same as `--device`
        // + `--solution` (which mirrors `--list-devices` + `--solution`).
        if (!ValidationUtility.ValidateBuildPathOptions(buildOptions.PathOptions, out var projectPath, out bool isSolution))
        {
            throw new GracefulException(CliCommandStrings.CmdTestNoTestProjectsFound);
        }

        if (isSolution)
        {
            throw new GracefulException(CliCommandStrings.TestCommandUseProject);
        }

        // Check if TargetFramework is already specified via -f/--framework or -p:TargetFramework=
        if (!globalProperties.ContainsKey(ProjectProperties.TargetFramework))
        {
            using var _ = MSBuildForwardingAppWithoutLogging.SetMSBuildRequiredEnvironmentVariables();

            // Evaluate the project to get TargetFrameworks
            using var collection = new ProjectCollection(
                globalProperties,
                logger is null ? null : [logger],
                ToolsetDefinitionLocations.Default);
            string targetFramework;
            string targetFrameworks;
            using (Activities.PerformanceSource.StartActivity("test-target-framework-discovery"))
            {
                var projectInstance = ProjectInstance.FromFile(projectPath, new ProjectOptions
                {
                    GlobalProperties = globalProperties,
                    EvaluationStage = ProjectEvaluationStage.Properties,
                    ProjectCollection = collection,
                });

                targetFramework = projectInstance.GetPropertyValue(ProjectProperties.TargetFramework);
                targetFrameworks = projectInstance.GetPropertyValue(ProjectProperties.TargetFrameworks);
            }

            // Only prompt if multi-targeted (no single TargetFramework set)
            if (string.IsNullOrEmpty(targetFramework) && !string.IsNullOrEmpty(targetFrameworks))
            {
                var frameworks = targetFrameworks
                    .Split(CliConstants.SemiColon, StringSplitOptions.RemoveEmptyEntries)
                    .Select(f => f.Trim())
                    .Where(f => !string.IsNullOrEmpty(f))
                    .ToArray();

                bool isInteractive = !Console.IsOutputRedirected && !new Telemetry.CIEnvironmentDetectorForTelemetry().IsCIEnvironment();
                if (!RunCommandSelector.TrySelectTargetFramework(frameworks, isInteractive, "dotnet test", out string? selectedFramework))
                {
                    // Error already written to stderr by TrySelectTargetFramework
                    throw new GracefulException(
                        string.Format(CliCommandStrings.RunCommandExceptionUnableToRunSpecifyFramework, "--framework"));
                }

                if (selectedFramework is not null)
                {
                    buildOptions = buildOptions with
                    {
                        MSBuildArgs = [.. buildOptions.MSBuildArgs, $"-p:{ProjectProperties.TargetFramework}={selectedFramework}"]
                    };
                }
            }
        }

        // Add Device to MSBuild args so the build and evaluation see it
        return buildOptions with
        {
            MSBuildArgs = [.. buildOptions.MSBuildArgs, $"-p:Device={MSBuildPropertyEscaping.Escape(buildOptions.Device!)}"]
        };
    }

    /// <summary>
    /// Handles `dotnet test --list-devices`. Resolves the project, prompts for
    /// target framework if multi-targeted, lists devices via
    /// <see cref="RunCommandSelector.TrySelectDevice"/>, and exits without
    /// building, deploying, or running tests.
    /// </summary>
    private static int HandleListDevices(BuildOptions buildOptions, MSBuildSession buildSession)
    {
        if (!ValidationUtility.ValidateBuildPathOptions(buildOptions.PathOptions, out var projectPath, out bool isSolution))
        {
            throw new GracefulException(CliCommandStrings.CmdTestNoTestProjectsFound);
        }

        if (isSolution)
        {
            // Listing devices across a solution is ambiguous: each project may have its own
            // set of devices. Require the user to pick a specific project via --project.
            throw new GracefulException(CliCommandStrings.TestCommandUseProject);
        }

        bool isInteractive = !Console.IsOutputRedirected && !new CIEnvironmentDetectorForTelemetry().IsCIEnvironment();

        var standardArgs = SolutionAndProjectUtility.AnalyzeStandardTestMSBuildArgs(buildOptions.MSBuildArgs);
        // Mirror the `dotnet run --list-devices` flow: a single RunCommandSelector
        // handles both target framework selection and device listing, with
        // InvalidateGlobalProperties between steps so the device list is computed
        // for the selected framework.
        using var selector = new RunCommandSelector(
            projectPath,
            isInteractive,
            standardArgs,
            buildOptions.EnvironmentVariables,
            commandName: "dotnet test",
            binaryLogger: null,
            buildSession: buildSession);

        // Step 1: Prompt for TargetFramework if the project is multi-targeted and -f wasn't provided.
        if (!selector.TrySelectTargetFramework(out string? selectedFramework))
        {
            // Mirror `dotnet run --list-devices` (RunCommand.cs:164): the guidance has
            // already been printed; `--list-devices` itself is not a build, so a missing
            // framework selection is not a failure to exit non-zero on.
            return ExitCode.Success;
        }

        if (selectedFramework is not null)
        {
            selector.InvalidateGlobalProperties(new Dictionary<string, string>
            {
                { ProjectProperties.TargetFramework, selectedFramework }
            });
        }

        // Step 2: List devices. This calls ComputeAvailableDevices if the target exists;
        // otherwise it silently no-ops (matches `dotnet run --list-devices`).
        if (!selector.TrySelectDevice(
            listDevices: true,
            noRestore: buildOptions.HasNoRestore || buildOptions.HasNoBuild,
            out _,
            out _,
            out _))
        {
            return ExitCode.GenericFailure;
        }

        return ExitCode.Success;
    }
#endif
}
