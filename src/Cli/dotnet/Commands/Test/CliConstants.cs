// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Microsoft.DotNet.Cli.Commands.Test;

internal static class CliConstants
{
    public const string ServerOptionKey = "--server";
    public const string HelpOptionKey = "--help";
    public const string DotNetTestPipeOptionKey = "--dotnet-test-pipe";
    public const string DotNetTestTransportOptionKey = "--dotnet-test-transport";
    public const string DotNetTestHttpEndpointOptionKey = "--dotnet-test-http-endpoint";
    public const string DotNetTestHttpTokenOptionKey = "--dotnet-test-http-token";

    public const string ServerOptionValue = "dotnettestcli";
    public const string DotNetTestHttpTransportValue = "http";
    public const string ArtifactPostProcessingToolName = "internal-merge-artifacts";
    public const string ArtifactPostProcessingManifestOptionKey = "--manifest";

    public const string SemiColon = ";";

    public static readonly string[] SolutionExtensions = [".sln", ".slnx", ".slnf"];

    public const string ProjectExtensionPattern = "*.*proj";

    public const string BinLogFileName = "msbuild.binlog";

    public const string DLLExtension = ".dll";

    public const string TestTraceLoggingEnvVar = "DOTNET_CLI_TEST_TRACEFILE";

    /// <summary>
    /// Overrides how long a relaunched artifact post-processing host may run, in seconds.
    /// '0' removes the bound entirely. Absent, non-numeric or negative values keep the default.
    /// </summary>
    public const string TestArtifactPostProcessingTimeoutEnvVar = "DOTNET_CLI_TEST_ARTIFACT_POST_PROCESSING_TIMEOUT_SECONDS";
}

internal static class TestStates
{
    internal const byte Discovered = 0;
    internal const byte Passed = 1;
    internal const byte Skipped = 2;
    internal const byte Failed = 3;
    internal const byte Error = 4;
    internal const byte Timeout = 5;
    internal const byte Cancelled = 6;
}

internal static class SessionEventTypes
{
    internal const byte TestSessionStart = 0;
    internal const byte TestSessionEnd = 1;
}

internal static class DisplayMessageLevels
{
    // These values flow over IPC as a single byte and must stay stable.
    internal const byte Information = 0;
    internal const byte Warning = 1;
    internal const byte Error = 2;
}

internal static class HandshakeMessagePropertyNames
{
    internal const byte PID = 0;
    internal const byte Architecture = 1;
    internal const byte Framework = 2;
    internal const byte OS = 3;
    internal const byte SupportedProtocolVersions = 4;
    internal const byte HostType = 5;
    internal const byte ModulePath = 6;
    internal const byte ExecutionId = 7;
    internal const byte InstanceId = 8;
    internal const byte IsIDE = 9;

    // Reports which command-line execution mode the test host is running in,
    // so the SDK can detect mismatches such as a help/list-tests option leaking
    // from RunArguments or launchSettings.json into what the SDK thinks is a
    // normal run. Values come from HandshakeMessageExecutionModes.
    // Optional property — older Microsoft.Testing.Platform versions don't send
    // it, in which case the SDK falls back to its previous (no-validation) behavior.
    internal const byte ExecutionMode = 10;

    // Identifies the extension responsible for a test-host orchestrator. Optional and
    // additive so older consumers can ignore it and newer consumers can recognize known
    // orchestrators without rejecting unknown ones.
    internal const byte OrchestratorFeature = 11;

    // Reply-only capability that tells Microsoft.Testing.Platform where to open
    // the reverse channel used for server-initiated session cancellation.
    internal const byte ServerControlPipeName = 12;

    // Optional 1-based retry attempt number. Multiple test host instances, such as shards,
    // can belong to the same attempt. Older hosts omit it, so the SDK retains instance-based
    // retry inference as a compatibility fallback.
    internal const byte AttemptNumber = 13;

    // Semicolon-separated reverse-DNS artifact kinds and lowercase file extensions
    // supported by post-processors registered in the test application.
    internal const byte SupportedPostProcessorKinds = 14;
    internal const byte SupportedPostProcessorExtensionsLegacy = 15;
    internal const byte SupportedTruncatedRunPostProcessorKinds = 16;
    internal const byte SupportedTruncatedRunPostProcessorExtensionsLegacy = 17;

    // Subset of SupportedPostProcessorKinds that must run even for a single input.
    internal const byte RequiredPostProcessorKinds = 18;

    // Reply-only capability promising required processing and an authoritative runSummary.
    internal const byte RequiredPostProcessingSupported = 19;

    // Independently negotiated so coverage does not enable the 1.4 server-control protocol.
    internal const byte CoverageSummaryVersion = 20;

    // Optional assembly target metadata, independent of the runtime in Framework.
    internal const byte TargetFramework = 21;

    // The SDK can receive TestInProgressMessages even when protocol 1.0 is negotiated.
    internal const byte TestInProgressSupported = 22;

    // Protocol 1.5.0: compact JSON string array of the invocation lifetime handler UIDs that the owner enabled.
    internal const byte InvocationLifetimeHandlers = 23;

    // Protocol 1.5.0, reply-only: 'true' when the SDK commits to coordinating the run through this owner.
    // The owner must not start invocation setup without it.
    internal const byte InvocationLifetimeCoordinationAccepted = 24;

    // Reply-only capability, presence-aware like TestInProgressSupported: 'True' when the SDK has a consumer for
    // TestProgressSnapshot messages (serializer 20). Hosts must not send them when this is absent or false.
    internal const byte TestProgressSupported = 25;
}

internal static class HandshakeMessageExecutionModes
{
    // Standard test run.
    internal const string Run = "run";

    // The test host is going to print command-line help (e.g. --help, -?).
    internal const string Help = "help";

    // The test host is going to discover tests (e.g. --list-tests).
    internal const string Discover = "discover";

    // The host is running a non-test tool.
    internal const string Tool = "tool";
}

internal static class HandshakeMessageHostTypes
{
    internal const string TestHost = "TestHost";
    internal const string TestHostOrchestrator = "TestHostOrchestrator";
    internal const string ArtifactPostProcessor = "ArtifactPostProcessor";
}

internal static class ProtocolConstants
{
    internal const string CoverageSummaryVersion = "1";

    /// <summary>
    /// The protocol versions that are supported by the current SDK. Multiple versions can be present and be semicolon separated.
    /// </summary>
    // 1.2.0 adds AzureDevOpsLogMessage (serializer id 11) forwarding.
    // 1.3.0 adds DisplayMessage (serializer id 12) forwarding, including GitHub Actions workflow commands
    // sent at the Information level so the SDK writes their text verbatim without warning/error formatting.
    // 1.4.0 adds the reverse server-control pipe. Its use is negotiated by the ServerControlPipeName capability,
    // which the SDK already advertises over the named-pipe transport, so advertising the version changes no behavior.
    // 1.5.0 adds invocation lifetime coordination (microsoft/testfx RFC 024, Phase 2).
    internal const string SupportedVersions = "1.0.0;1.1.0;1.2.0;1.3.0;1.4.0;1.5.0";

    internal static readonly Version InvocationLifetimeVersion = new(1, 5, 0);
}

internal static class ServerControlKinds
{
    internal const byte CancelSession = 1;

    // 2 (CloseChannel) is used only inside Microsoft.Testing.Platform and is never sent by the SDK.

    // Protocol 1.5.0: asks the invocation lifetime owner to run invocation cleanup.
    internal const byte RunInvocationCleanup = 3;
}

internal static class InvocationLifetimeEnvironmentVariables
{
    internal const string Role = "TESTINGPLATFORM_INVOCATIONLIFETIME_ROLE";
    internal const string OwnerRole = "owner";
    internal const string Coordinated = "TESTINGPLATFORM_INVOCATIONLIFETIME_COORDINATED";

    /// <summary>
    /// Overrides, in seconds, how long the SDK waits for the owner to finish invocation setup and, separately,
    /// invocation cleanup. '0' removes the bound. Absent, non-numeric or negative values keep the default.
    /// </summary>
    internal const string TimeoutSeconds = "DOTNET_CLI_TEST_INVOCATION_LIFETIME_TIMEOUT_SECONDS";
}

internal static class ProjectProperties
{
    internal const string IsTestingPlatformApplication = "IsTestingPlatformApplication";
    internal const string IsTestProject = "IsTestProject";
    internal const string TargetFramework = "TargetFramework";
    internal const string TargetFrameworks = "TargetFrameworks";
    internal const string Configuration = "Configuration";
    internal const string Platform = "Platform";
    internal const string TargetPath = "TargetPath";
    internal const string ProjectFullPath = "MSBuildProjectFullPath";
    internal const string RunCommand = "RunCommand";
    internal const string RunArguments = "RunArguments";
    internal const string RunWorkingDirectory = "RunWorkingDirectory";
    internal const string AppDesignerFolder = "AppDesignerFolder";
    internal const string TestTfmsInParallel = "TestTfmsInParallel";
    internal const string BuildInParallel = "BuildInParallel";
    internal const string IsTraversal = "IsTraversal";
    internal const string ProjectReferenceItemName = "ProjectReference";
    internal const string UseArtifactsOutput = "UseArtifactsOutput";
    internal const string ArtifactsPath = "ArtifactsPath";
    internal const string ArtifactsProjectName = "ArtifactsProjectName";
    internal const string ArtifactsPivots = "ArtifactsPivots";
    internal const string InvocationLifetimeHandlerItemName = "TestingPlatformInvocationLifetimeHandler";
    internal const string InvocationLifetimeOwner = "TestingPlatformInvocationLifetimeOwner";
    internal const string InvocationLifetimeCoordinationSupported = "TestingPlatformInvocationLifetimeCoordinationSupported";
    internal const string BuildProjectReferences = "BuildProjectReferences";
}
