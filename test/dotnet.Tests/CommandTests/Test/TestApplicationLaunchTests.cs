// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Immutable;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.DotNet.Cli.Commands.Run;
using Microsoft.DotNet.Cli.Commands.Test;
using Microsoft.DotNet.Cli.Commands.Test.IPC;
using Microsoft.DotNet.Cli.Commands.Test.IPC.Models;
using Microsoft.DotNet.Cli.Commands.Test.IPC.Serializers;
using Microsoft.DotNet.Cli.Commands.Test.Terminal;
using Microsoft.DotNet.ProjectTools;
using Microsoft.Testing.Platform.OutputDevice.Terminal;
using ExitCode = Microsoft.DotNet.Cli.Commands.Test.ExitCode;

namespace dotnet.Tests.CommandTests.Test;

[TestClass]
public sealed class TestApplicationLaunchTests
{
    [TestMethod]
    [DataRow(false, "0")]
    [DataRow(true, "1")]
    public void CreateProcessStartInfo_OnlyDisablesHostGroupsForContextualOutput(bool contextual, string expected)
    {
        const string variable = "TESTINGPLATFORM_DOTNETTEST_DISABLE_AZDO_HOST_GROUPS";
        using TestApplication application = CreateApplication(
            new TestOptions(false, false, TestListFormat.Text),
            environmentVariables: new Dictionary<string, string> { [variable] = "0" },
            contextualModuleOutput: contextual);

        application.CreateProcessStartInfo().Environment[variable].Should().Be(expected);
    }

    [TestMethod]
    public void CreateProcessStartInfo_TopLevelAffectedTests_AddsOptionAndRunMarker()
    {
        using TestApplication application = CreateApplication(
            new TestOptions(false, false, TestListFormat.Text) { AffectedTests = true });

        ProcessStartInfo startInfo = application.CreateProcessStartInfo();

        startInfo.Arguments.Should().Contain("--affected-tests");
        startInfo.Environment[TestOptions.AffectedTestsModeEnvironmentVariable]
            .Should().Be(TestOptions.RunAffectedTestsMode);
    }

    [TestMethod]
    public void CreateProcessStartInfo_TopLevelCollectTestMap_AddsOptionAndCollectMarker()
    {
        using TestApplication application = CreateApplication(
            new TestOptions(false, false, TestListFormat.Text) { CollectTestMap = true });

        ProcessStartInfo startInfo = application.CreateProcessStartInfo();

        startInfo.Arguments.Should().Contain("--collect-test-map");
        startInfo.Arguments.LastIndexOf("--collect-test-map", StringComparison.Ordinal)
            .Should().Be(startInfo.Arguments.IndexOf("--collect-test-map", StringComparison.Ordinal));
        startInfo.Environment[TestOptions.AffectedTestsModeEnvironmentVariable]
            .Should().Be(TestOptions.CollectTestMapMode);
    }

    [TestMethod]
    public void CreateProcessStartInfo_ForwardedAffectedTests_PreservesOriginalArgumentPosition()
    {
        string[] forwardedArguments = ["--minimum-expected-tests", "--affected-tests", "1"];
        using TestApplication application = CreateApplication(
            new TestOptions(false, false, TestListFormat.Text)
            {
                AffectedTests = true,
                AffectedTestsForwarded = true,
            },
            forwardedArguments);

        ProcessStartInfo startInfo = application.CreateProcessStartInfo();

        int minimumIndex = startInfo.Arguments.IndexOf("--minimum-expected-tests", StringComparison.Ordinal);
        int affectedIndex = startInfo.Arguments.IndexOf("--affected-tests", StringComparison.Ordinal);
        int valueIndex = startInfo.Arguments.IndexOf(" 1", affectedIndex, StringComparison.Ordinal);
        minimumIndex.Should().BeGreaterThanOrEqualTo(0);
        affectedIndex.Should().BeGreaterThan(minimumIndex);
        valueIndex.Should().BeGreaterThan(affectedIndex);
        startInfo.Arguments.LastIndexOf("--affected-tests", StringComparison.Ordinal).Should().Be(affectedIndex);
        startInfo.Environment[TestOptions.AffectedTestsModeEnvironmentVariable]
            .Should().Be(TestOptions.RunAffectedTestsMode);
    }

    [TestMethod]
    public void CreateProcessStartInfo_ForwardedCollectTestMap_PreservesOriginalArgumentPosition()
    {
        string[] forwardedArguments = ["--filter", "TestClass", "--collect-test-map"];
        using TestApplication application = CreateApplication(
            new TestOptions(false, false, TestListFormat.Text)
            {
                CollectTestMap = true,
                CollectTestMapForwarded = true,
            },
            forwardedArguments);

        ProcessStartInfo startInfo = application.CreateProcessStartInfo();

        int filterIndex = startInfo.Arguments.IndexOf("--filter", StringComparison.Ordinal);
        int collectIndex = startInfo.Arguments.IndexOf("--collect-test-map", StringComparison.Ordinal);
        filterIndex.Should().BeGreaterThanOrEqualTo(0);
        collectIndex.Should().BeGreaterThan(filterIndex);
        startInfo.Arguments.LastIndexOf("--collect-test-map", StringComparison.Ordinal).Should().Be(collectIndex);
        startInfo.Environment[TestOptions.AffectedTestsModeEnvironmentVariable]
            .Should().Be(TestOptions.CollectTestMapMode);
    }

    [TestMethod]
    public void CreateProcessStartInfo_OrdinaryRun_RemovesInheritedModuleMarker()
    {
        using TestApplication application = CreateApplication(
            new TestOptions(false, false, TestListFormat.Text),
            environmentVariables: new Dictionary<string, string>
            {
                [TestOptions.AffectedTestsModeEnvironmentVariable] = TestOptions.CollectTestMapMode,
            });

        ProcessStartInfo startInfo = application.CreateProcessStartInfo();

        startInfo.Environment.ContainsKey(TestOptions.AffectedTestsModeEnvironmentVariable).Should().BeFalse();
    }

    [TestMethod]
    [DataRow("browser-wasm")]
    [DataRow("wasi-wasm")]
    public void CreateProcessStartInfo_WebAssembly_UsesAuthenticatedHttpTransport(string runtimeIdentifier)
    {
        using TestApplication application = CreateApplication(
            new TestOptions(false, false, TestListFormat.Text),
            runtimeIdentifier: runtimeIdentifier);

        ProcessStartInfo startInfo = application.CreateProcessStartInfo();
        Assert.IsNotNull(application.HttpResponseFilePath);
        string responseFilePath = application.HttpResponseFilePath!;
        string responseFileContents = File.ReadAllText(responseFilePath);

        startInfo.Arguments.Should().Contain("@" + responseFilePath);
        startInfo.Arguments.Should().NotContain(CliConstants.DotNetTestPipeOptionKey);
        startInfo.Arguments.Should().NotContain(CliConstants.DotNetTestHttpEndpointOptionKey);
        startInfo.Arguments.Should().NotContain(CliConstants.DotNetTestHttpTokenOptionKey);
        responseFileContents.Should().Contain($"{CliConstants.ServerOptionKey} {CliConstants.ServerOptionValue}");
        responseFileContents.Should().Contain($"{CliConstants.DotNetTestTransportOptionKey} {CliConstants.DotNetTestHttpTransportValue}");
        responseFileContents.Should().Contain(CliConstants.DotNetTestHttpEndpointOptionKey);
        responseFileContents.Should().Contain(CliConstants.DotNetTestHttpTokenOptionKey);
        if (!OperatingSystem.IsWindows())
        {
            File.GetUnixFileMode(responseFilePath)
                .Should()
                .Be(UnixFileMode.UserRead | UnixFileMode.UserWrite);
            File.GetUnixFileMode(Path.GetDirectoryName(responseFilePath)!)
                .Should()
                .Be(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        string loggedArguments = application.GetArgumentsForLogging(startInfo.Arguments);
        loggedArguments.Should().NotContain("http://127.0.0.1:");
        loggedArguments.Should().NotContain(CliConstants.DotNetTestHttpTokenOptionKey);
    }

    [TestMethod]
    [DataRow("browser-wasm")]
    [DataRow("wasi-wasm")]
    public void Dispose_WebAssembly_DeletesHttpTransportResponseFile(string runtimeIdentifier)
    {
        string responseFilePath;
        string responseDirectory;
        using (TestApplication application = CreateApplication(
            new TestOptions(false, false, TestListFormat.Text),
            runtimeIdentifier: runtimeIdentifier))
        {
            application.CreateProcessStartInfo();
            responseFilePath = application.HttpResponseFilePath!;
            responseDirectory = Path.GetDirectoryName(responseFilePath)!;
            File.Exists(responseFilePath).Should().BeTrue();
            Directory.Exists(responseDirectory).Should().BeTrue();
        }

        File.Exists(responseFilePath).Should().BeFalse();
        Directory.Exists(responseDirectory).Should().BeFalse();
    }

    [TestMethod]
    [OSCondition(OperatingSystems.Linux)]
    [SupportedOSPlatform("linux")]
    public void ValidateTempDirectory_RejectsSharedNonStickyAncestor()
    {
        DirectoryInfo sharedDirectory = Directory.CreateTempSubdirectory("dotnet-test-shared-");
        try
        {
            string privateDirectory = Path.Combine(sharedDirectory.FullName, "private");
            Directory.CreateDirectory(privateDirectory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            File.SetUnixFileMode(sharedDirectory.FullName,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute |
                UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute);

            Action validate = () => FileUtilities.ValidateTempDirectory(privateDirectory);

            validate.Should().Throw<IOException>().WithMessage("*shared and non-sticky*");
        }
        finally
        {
            sharedDirectory.Delete(recursive: true);
        }
    }

    [TestMethod]
    [OSCondition(OperatingSystems.Linux)]
    [SupportedOSPlatform("linux")]
    // Other tests also create temporary files without taking an environment lock.
    [DoNotParallelize]
    public void CreatePrivateTempDirectory_RejectsUnsafeTempPath()
    {
        DirectoryInfo sharedDirectory = Directory.CreateTempSubdirectory("dotnet-test-shared-");
        string? previousTempDirectory = Environment.GetEnvironmentVariable("TMPDIR");
        try
        {
            File.SetUnixFileMode(sharedDirectory.FullName,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute |
                UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute);
            Environment.SetEnvironmentVariable("TMPDIR", sharedDirectory.FullName);

            Action create = () => FileUtilities.CreatePrivateTempDirectory("dotnet-test-");

            create.Should().Throw<IOException>().WithMessage("*shared and non-sticky*");
        }
        finally
        {
            Environment.SetEnvironmentVariable("TMPDIR", previousTempDirectory);
            sharedDirectory.Delete();
        }
    }

    [TestMethod]
    [OSCondition(OperatingSystems.Windows)]
    [SupportedOSPlatform("windows")]
    // Other tests also create temporary files without taking an environment lock.
    [DoNotParallelize]
    public void CreatePrivateTempDirectory_DoesNotInheritParentAccess()
    {
        DirectoryInfo parent = Directory.CreateTempSubdirectory("dotnet-test-parent-");
        string? previousTemp = Environment.GetEnvironmentVariable("TEMP");
        string? previousTmp = Environment.GetEnvironmentVariable("TMP");
        DirectoryInfo? directory = null;
        try
        {
            DirectorySecurity parentSecurity = parent.GetAccessControl();
            var everyone = new SecurityIdentifier(WellKnownSidType.WorldSid, null);
            parentSecurity.AddAccessRule(new FileSystemAccessRule(
                everyone,
                FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None,
                AccessControlType.Allow));
            parent.SetAccessControl(parentSecurity);
            Environment.SetEnvironmentVariable("TEMP", parent.FullName);
            Environment.SetEnvironmentVariable("TMP", parent.FullName);

            directory = FileUtilities.CreatePrivateTempDirectory("dotnet-test-");

            Path.GetDirectoryName(directory.FullName).Should().Be(parent.FullName);
            DirectorySecurity security = directory.GetAccessControl();
            security.AreAccessRulesProtected.Should().BeTrue();
            AuthorizationRuleCollection rules = security.GetAccessRules(true, true, typeof(SecurityIdentifier));
            using WindowsIdentity identity = WindowsIdentity.GetCurrent();
            rules.Count.Should().Be(1);
            rules[0].Should().BeOfType<FileSystemAccessRule>().Which.IdentityReference.Should().Be(identity.User);
        }
        finally
        {
            Environment.SetEnvironmentVariable("TEMP", previousTemp);
            Environment.SetEnvironmentVariable("TMP", previousTmp);
            directory?.Delete();
            parent.Delete();
        }
    }

    [TestMethod]
    [OSCondition(OperatingSystems.Windows)]
    // Other tests also create temporary files without taking an environment lock.
    [DoNotParallelize]
    public void GetIsFileSystemCaseSensitive_WhenTempDirectoryCannotBeCreated_UsesFallback()
    {
        DirectoryInfo parent = Directory.CreateTempSubdirectory("dotnet-test-parent-");
        string path = Path.Combine(parent.FullName, "not-a-directory");
        string? previousTemp = Environment.GetEnvironmentVariable("TEMP");
        string? previousTmp = Environment.GetEnvironmentVariable("TMP");
        try
        {
            File.WriteAllText(path, string.Empty);
            Environment.SetEnvironmentVariable("TEMP", path);
            Environment.SetEnvironmentVariable("TMP", path);

            FileUtilities.GetIsFileSystemCaseSensitive().Should().BeFalse();
        }
        finally
        {
            Environment.SetEnvironmentVariable("TEMP", previousTemp);
            Environment.SetEnvironmentVariable("TMP", previousTmp);
            File.Delete(path);
            parent.Delete();
        }
    }

    [TestMethod]
    [OSCondition(OperatingSystems.Linux)]
    [SupportedOSPlatform("linux")]
    public void ValidateTempDirectory_RejectsSharedAncestorBehindSymbolicLink()
    {
        DirectoryInfo directory = Directory.CreateTempSubdirectory("dotnet-test-link-");
        try
        {
            string shared = Path.Combine(directory.FullName, "shared");
            string target = Path.Combine(shared, "private");
            Directory.CreateDirectory(target);
            Directory.CreateSymbolicLink(Path.Combine(directory.FullName, "link"), target);
            File.SetUnixFileMode(shared,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute |
                UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute);

            Action validate = () => FileUtilities.ValidateTempDirectory(Path.Combine(directory.FullName, "link"));

            validate.Should().Throw<IOException>().WithMessage("*shared and non-sticky*");
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [TestMethod]
    [OSCondition(OperatingSystems.Linux)]
    [SupportedOSPlatform("linux")]
    public void ValidateTempDirectory_RejectsInconsistentNormalization()
    {
        DirectoryInfo directory = Directory.CreateTempSubdirectory("dotnet-test-link-");
        try
        {
            string target = Path.Combine(directory.FullName, "target", "child");
            Directory.CreateDirectory(target);
            string link = Path.Combine(directory.FullName, "link");
            Directory.CreateSymbolicLink(link, target);

            Action validate = () => FileUtilities.ValidateTempDirectory(Path.Join(link, ".."));

            validate.Should().Throw<IOException>().WithMessage("*does not resolve consistently*");
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [TestMethod]
    [OSCondition(OperatingSystems.Linux)]
    // umask is process-wide and cannot be isolated with a resource lock.
    [DoNotParallelize]
    [SupportedOSPlatform("linux")]
    public void CreateProcessStartInfo_WebAssembly_AllowsRestrictiveUmask()
    {
        uint previousUmask = SetUmask(0x1FF);
        try
        {
            using TestApplication application = CreateApplication(
                new TestOptions(false, false, TestListFormat.Text),
                runtimeIdentifier: "browser-wasm");

            application.CreateProcessStartInfo();
            string responseFile = application.HttpResponseFilePath!;
            File.GetUnixFileMode(responseFile).Should().Be(UnixFileMode.UserRead | UnixFileMode.UserWrite);
            File.GetUnixFileMode(Path.GetDirectoryName(responseFile)!)
                .Should().Be(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            File.ReadAllText(responseFile).Should().Contain(CliConstants.DotNetTestHttpTokenOptionKey);
        }
        finally
        {
            SetUmask(previousUmask);
        }
    }

    [TestMethod]
    public void CreatePrivateTempDirectory_CreatesDistinctDirectories()
    {
        DirectoryInfo first = FileUtilities.CreatePrivateTempDirectory("dotnet-test-case-");
        DirectoryInfo? second = null;
        try
        {
            second = FileUtilities.CreatePrivateTempDirectory("dotnet-test-case-");
            first.FullName.Should().NotBe(second.FullName);
            if (!OperatingSystem.IsWindows())
            {
                first.UnixFileMode.Should().Be(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
        }
        finally
        {
            first.Delete();
            second?.Delete();
        }
    }

    [DllImport("libc", EntryPoint = "umask")]
    private static extern uint SetUmask(uint mask);

    [TestMethod]
    public void CreateProcessStartInfo_Desktop_UsesNamedPipeTransport()
    {
        using TestApplication application = CreateApplication(
            new TestOptions(false, false, TestListFormat.Text),
            runtimeIdentifier: "win-x64");

        ProcessStartInfo startInfo = application.CreateProcessStartInfo();

        startInfo.Arguments.Should().Contain(CliConstants.DotNetTestPipeOptionKey);
        startInfo.Arguments.Should().NotContain(CliConstants.DotNetTestTransportOptionKey);
        startInfo.Arguments.Should().NotContain(CliConstants.DotNetTestHttpEndpointOptionKey);
        startInfo.Arguments.Should().NotContain(CliConstants.DotNetTestHttpTokenOptionKey);
    }

    [TestMethod]
    public void CreateProcessStartInfo_LaunchProfileAffectedOption_DoesNotCreateSdkMarker()
    {
        var launchProfile = new ProjectLaunchProfile
        {
            CommandLineArgs = "--affected-tests",
            EnvironmentVariables = ImmutableDictionary<string, string>.Empty
                .Add(TestOptions.AffectedTestsModeEnvironmentVariable, TestOptions.RunAffectedTestsMode),
        };
        using TestApplication application = CreateApplication(
            new TestOptions(false, false, TestListFormat.Text),
            launchProfile: launchProfile);

        ProcessStartInfo startInfo = application.CreateProcessStartInfo();

        startInfo.Arguments.Should().Contain("--affected-tests");
        startInfo.Environment.ContainsKey(TestOptions.AffectedTestsModeEnvironmentVariable).Should().BeFalse();
    }

    [TestMethod]
    public void CreateProcessStartInfo_ArtifactWorker_PreservesLaunchProfileDiagnosticsOnly()
    {
        var profile = new ProjectLaunchProfile
        {
            CommandLineArgs = "--diagnostic --diagnostic-verbosity debug --filter NotForTheWorker",
        };
        using TestApplication application = CreateApplication(
            new TestOptions(false, false, TestListFormat.Text, IsArtifactPostProcessing: true),
            launchProfile: profile);

        string arguments = application.CreateProcessStartInfo().Arguments;

        arguments.Should().Contain("--diagnostic --diagnostic-verbosity debug")
            .And.NotContain("--filter")
            .And.NotContain("NotForTheWorker");
    }

    [TestMethod]
    public void CreateProcessStartInfo_ArtifactWorker_PreservesResponseFileDiagnosticsOnly()
    {
        string responseFile = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N} reporting.rsp");
        try
        {
            File.WriteAllText(responseFile, "--diagnostic --diagnostic-file-prefix \"worker logs\" --filter NotForTheWorker");
            using TestApplication application = CreateApplication(
                new TestOptions(false, false, TestListFormat.Text, IsArtifactPostProcessing: true),
                forwardedArguments: ["@" + responseFile]);

            string arguments = application.CreateProcessStartInfo().Arguments;

            arguments.Should().Contain("--diagnostic --diagnostic-file-prefix \"worker logs\"")
                .And.NotContain("--filter")
                .And.NotContain("NotForTheWorker")
                .And.NotContain(responseFile);
        }
        finally
        {
            File.Delete(responseFile);
        }
    }

    [TestMethod]
    [DataRow("1.0.0")]
    [DataRow("1.3.0")]
    public void CreateHandshakeMessage_AdvertisesRequiredProcessingIndependentlyOfProtocolVersion(string version)
    {
        using TestApplication application = CreateApplication(
            new TestOptions(false, false, TestListFormat.Text),
            artifactPostProcessingManager: new ArtifactPostProcessingManager());

        application.CreateHandshakeMessage(version).Properties[HandshakeMessagePropertyNames.RequiredPostProcessingSupported]
            .Should().Be(bool.TrueString);
    }

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(false, true)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void CreateHandshakeMessage_CoverageAndRequiredProcessingCapabilitiesAreIndependent(
        bool requiredProcessing, bool coverage)
    {
        using TestApplication application = CreateApplication(
            new TestOptions(false, false, TestListFormat.Text),
            artifactPostProcessingManager: new ArtifactPostProcessingManager(enabled: requiredProcessing));

        var properties = application.CreateHandshakeMessage(
            "1.3.0", includeControlPipe: false, includeCoverageSummary: coverage).Properties;

        properties.ContainsKey(HandshakeMessagePropertyNames.RequiredPostProcessingSupported).Should().Be(requiredProcessing);
        properties.ContainsKey(HandshakeMessagePropertyNames.CoverageSummaryVersion).Should().Be(coverage);
        if (coverage)
        {
            properties[HandshakeMessagePropertyNames.CoverageSummaryVersion].Should().Be("1");
        }

        properties[HandshakeMessagePropertyNames.SupportedProtocolVersions].Should().Be("1.3.0");
        properties.Should().NotContainKey(HandshakeMessagePropertyNames.ServerControlPipeName);
    }

    [TestMethod]
    [DataRow("1.0.0", true)]
    [DataRow("1.3.0", true)]
    [DataRow("", false)]
    public void HandshakeResponse_AdvertisesProgressOnlyForAcceptedVersions(string version, bool expected)
    {
        using TestApplication application = CreateApplication(new TestOptions(false, false, TestListFormat.Text));
        Dictionary<byte, string> properties = application.CreateHandshakeMessage(version).Properties;

        properties.ContainsKey(HandshakeMessagePropertyNames.TestInProgressSupported).Should().Be(expected);
        if (expected)
        {
            properties[HandshakeMessagePropertyNames.TestInProgressSupported].Should().Be(bool.TrueString);
        }
    }

    [TestMethod]
    [DataRow("help")]
    [DataRow("discovery")]
    [DataRow("collection")]
    [DataRow("worker")]
    [DataRow("opt-out")]
    [DataRow("no-manager")]
    [DataRow("cancelled")]
    [DataRow("rejected")]
    [DataRow("browser-wasm")]
    [DataRow("wasi-wasm")]
    public void CreateHandshakeMessage_DoesNotPromiseUnsupportedOrSuppressedProcessing(string scenario)
    {
        using var cancellation = new CancellationTokenSource();
        if (scenario == "cancelled")
        {
            cancellation.Cancel();
        }

        var options = new TestOptions(
            scenario == "help", scenario == "discovery", TestListFormat.Text,
            IsArtifactPostProcessing: scenario == "worker")
        {
            CollectTestMap = scenario == "collection",
        };
        using TestApplication application = CreateApplication(
            options,
            runtimeIdentifier: scenario,
            artifactPostProcessingManager: scenario == "no-manager"
                ? null
                : new ArtifactPostProcessingManager(enabled: scenario != "opt-out", cancellation.Token));

        application.CreateHandshakeMessage(scenario == "rejected" ? string.Empty : "1.3.0")
            .Properties.Should().NotContainKey(HandshakeMessagePropertyNames.RequiredPostProcessingSupported);
    }

    [TestMethod]
    public void CreateProcessStartInfo_InvocationLifetimeOwner_SetsOwnerRole()
    {
        using var coordinator = new InvocationLifetimeCoordinator(
            InvocationLifetimeOwnerSelectorTests.CreateModule("Owner", ["Sql"]),
            TimeSpan.FromSeconds(1));
        using TestApplication application = CreateApplication(
            new TestOptions(false, false, TestListFormat.Text),
            invocationLifetimeOwnerCoordinator: coordinator);

        ProcessStartInfo startInfo = application.CreateProcessStartInfo();

        startInfo.Environment[InvocationLifetimeEnvironmentVariables.Role].Should().Be(InvocationLifetimeEnvironmentVariables.OwnerRole);
        startInfo.Environment.ContainsKey(InvocationLifetimeEnvironmentVariables.Coordinated).Should().BeFalse();
    }

    [TestMethod]
    public void CreateProcessStartInfo_CoordinatedSibling_AppliesSetupOutputsAndHandlers()
    {
        var launch = new InvocationLifetimeSiblingLaunch(
            InvocationLifetimeSiblingLaunchKind.Coordinated,
            [
                new("CONNECTION", true, "secret"),
                new("MODULE_VALUE", false, null),
                new(InvocationLifetimeEnvironmentVariables.Role, true, InvocationLifetimeEnvironmentVariables.OwnerRole),
            ],
            "[\"Sql\"]");
        using TestApplication application = CreateApplication(
            new TestOptions(false, false, TestListFormat.Text),
            environmentVariables: new Dictionary<string, string> { ["MODULE_VALUE"] = "1", ["CONNECTION"] = "module" },
            invocationLifetimeSiblingLaunch: launch);

        ProcessStartInfo startInfo = application.CreateProcessStartInfo();

        startInfo.Environment["CONNECTION"].Should().Be("secret");
        startInfo.Environment.ContainsKey("MODULE_VALUE").Should().BeFalse();
        startInfo.Environment.ContainsKey(InvocationLifetimeEnvironmentVariables.Role).Should().BeFalse();
        startInfo.Environment[InvocationLifetimeEnvironmentVariables.Coordinated].Should().Be("[\"Sql\"]");
    }

    [TestMethod]
    public void CreateProcessStartInfo_IndependentSibling_DoesNotReceiveCoordination()
    {
        using TestApplication application = CreateApplication(
            new TestOptions(false, false, TestListFormat.Text),
            invocationLifetimeSiblingLaunch: InvocationLifetimeSiblingLaunch.Independent);

        ProcessStartInfo startInfo = application.CreateProcessStartInfo();

        startInfo.Environment.ContainsKey(InvocationLifetimeEnvironmentVariables.Role).Should().BeFalse();
        startInfo.Environment.ContainsKey(InvocationLifetimeEnvironmentVariables.Coordinated).Should().BeFalse();
    }

    [TestMethod]
    [DataRow("1.5.0", true, true)]
    [DataRow("1.5.0", false, false)]
    [DataRow("", true, false)]
    public void CreateHandshakeMessage_AcknowledgesInvocationLifetimeOnlyWhenAccepted(string version, bool accepted, bool expected)
    {
        using TestApplication application = CreateApplication(new TestOptions(false, false, TestListFormat.Text));

        Dictionary<byte, string> properties = application.CreateHandshakeMessage(version, invocationLifetimeAccepted: accepted).Properties;

        if (expected)
        {
            properties[HandshakeMessagePropertyNames.InvocationLifetimeCoordinationAccepted].Should().Be("true");
        }
        else
        {
            properties.Should().NotContainKey(HandshakeMessagePropertyNames.InvocationLifetimeCoordinationAccepted);
        }
    }

    [TestMethod]
    public async Task InvocationCleanup_OnlyCompletesTheDedicatedOwnerControlRequest()
    {
        using TestApplication application = CreateApplication(new TestOptions(false, false, TestListFormat.Text));
        Task<IResponse> child = application.OnControlRequest(WaitForServerControlRequest.CachedInstance, invocationLifetime: false);
        Task<IResponse> owner = application.OnControlRequest(WaitForServerControlRequest.CachedInstance, invocationLifetime: true);

        application.RequestInvocationCleanup(7, isCanceled: true);

        child.IsCompleted.Should().BeFalse();
        (await owner).Should().Be(new ServerControlMessage(ServerControlKinds.RunInvocationCleanup, 7, true));
        Task<IResponse> laterChild = application.OnControlRequest(WaitForServerControlRequest.CachedInstance, invocationLifetime: false);
        laterChild.IsCompleted.Should().BeFalse();
        (await application.OnControlRequest(WaitForServerControlRequest.CachedInstance, invocationLifetime: true))
            .Should().Be(new ServerControlMessage(ServerControlKinds.RunInvocationCleanup, 7, true));
    }

    [TestMethod]
    public async Task CanceledOwner_CanWaitForCleanupWhileRetryChildrenStillReceiveCancellation()
    {
        using TestApplication application = CreateApplication(new TestOptions(false, false, TestListFormat.Text));
        Task<IResponse> child = application.OnControlRequest(WaitForServerControlRequest.CachedInstance, invocationLifetime: false);
        application.RequestSessionCancellation();
        (await child).Should().Be(new ServerControlMessage(ServerControlKinds.CancelSession));
        (await application.OnControlRequest(WaitForServerControlRequest.CachedInstance, invocationLifetime: true))
            .Should().Be(new ServerControlMessage(ServerControlKinds.CancelSession));
        Task<IResponse> ownerCleanup = application.OnControlRequest(WaitForServerControlRequest.CachedInstance, invocationLifetime: true);
        ownerCleanup.IsCompleted.Should().BeFalse();
        (await application.OnControlRequest(WaitForServerControlRequest.CachedInstance, invocationLifetime: false))
            .Should().Be(new ServerControlMessage(ServerControlKinds.CancelSession));

        application.RequestInvocationCleanup(1, isCanceled: true);

        (await ownerCleanup).Should().Be(new ServerControlMessage(ServerControlKinds.RunInvocationCleanup, 1, true));
    }

    [TestMethod]
    public void AcceptedOwnerHandshake_AdvertisesADifferentControlPipeThanRetryChildren()
    {
        using TestApplication application = CreateApplication(new TestOptions(false, false, TestListFormat.Text));

        string ownerPipe = application.CreateHandshakeMessage("1.5.0", invocationLifetimeAccepted: true)
            .Properties[HandshakeMessagePropertyNames.ServerControlPipeName];
        string childPipe = application.CreateHandshakeMessage("1.5.0")
            .Properties[HandshakeMessagePropertyNames.ServerControlPipeName];

        ownerPipe.Should().NotBe(childPipe);
    }

    [TestMethod]
    [DataRow(ExitCode.Success, true)]
    [DataRow(ExitCode.ZeroTests, true)]
    [DataRow(ExitCode.MinimumExpectedTestsPolicyViolation, true)]
    [DataRow(ExitCode.Success, false)]
    public async Task CanceledOwnerHeldOnModuleTestsCompleted_IsReleasedWithoutWaitingForItsQueuedDataWrite(int aggregateExitCode, bool cleanupSucceeded)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var errors = new List<string>();
        using var coordinator = new InvocationLifetimeCoordinator(
            InvocationLifetimeOwnerSelectorTests.CreateModule("Owner", ["Sql"]),
            TimeSpan.FromSeconds(30),
            reportWarning: _ => { },
            reportError: errors.Add);
        TestApplication application = CreateApplication(
            new TestOptions(false, false, TestListFormat.Text),
            invocationLifetimeOwnerCoordinator: coordinator);
        Task pipeLoops = application.StartPipeConnectionLoops();
        var ownerRun = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var data = new NamedPipeClient(application.PipeName);
        data.RegisterAllSerializers();
        await data.ConnectAsync(timeout.Token);

        HandshakeMessage reply = await data.RequestReplyAsync<HandshakeMessage, HandshakeMessage>(
            new HandshakeMessage(new Dictionary<byte, string>
            {
                [HandshakeMessagePropertyNames.PID] = "1234",
                [HandshakeMessagePropertyNames.Architecture] = "x64",
                [HandshakeMessagePropertyNames.Framework] = ".NET 11.0.0",
                [HandshakeMessagePropertyNames.OS] = "Windows",
                [HandshakeMessagePropertyNames.SupportedProtocolVersions] = "1.5.0",
                [HandshakeMessagePropertyNames.HostType] = HandshakeMessageHostTypes.TestHost,
                [HandshakeMessagePropertyNames.ModulePath] = "test.dll",
                [HandshakeMessagePropertyNames.TargetFramework] = "net11.0",
                [HandshakeMessagePropertyNames.ExecutionId] = "e",
                [HandshakeMessagePropertyNames.InstanceId] = "i",
                [HandshakeMessagePropertyNames.InvocationLifetimeHandlers] = "[\"Sql\"]",
            }),
            timeout.Token);
        reply.Properties[HandshakeMessagePropertyNames.InvocationLifetimeCoordinationAccepted].Should().Be("true");
        var control = new NamedPipeClient(reply.Properties[HandshakeMessagePropertyNames.ServerControlPipeName]);
        control.RegisterAllSerializers();
        await control.ConnectAsync(timeout.Token);
        Task<ServerControlMessage> cancellation = control.RequestReplyAsync<WaitForServerControlRequest, ServerControlMessage>(
            WaitForServerControlRequest.CachedInstance, timeout.Token);
        await data.RequestReplyAsync<InvocationSetupCompleted, VoidResponse>(
            new InvocationSetupCompleted("e", "i", true, null, []), timeout.Token);

        Task<VoidResponse> heldReply = data.RequestReplyAsync<ModuleTestsCompleted, VoidResponse>(
            new ModuleTestsCompleted("e", "i", ExitCode.Success), timeout.Token);
        (await coordinator.ModuleTestsCompletedTask.WaitAsync(timeout.Token)).Should().Be(ExitCode.Success);
        coordinator.AttachDetachedOwner(application, ownerRun.Task);

        // Cancellation reaches the held owner, whose graceful-stop callback then queues a data write behind the held reply.
        application.RequestSessionCancellation();
        (await cancellation.WaitAsync(timeout.Token)).Should().Be(new ServerControlMessage(ServerControlKinds.CancelSession));
        Task<VoidResponse> callbackWrite = data.RequestReplyAsync<TestInProgressMessages, VoidResponse>(
            new TestInProgressMessages("e", "i", []), timeout.Token);
        Task<ServerControlMessage> cleanup = control.RequestReplyAsync<WaitForServerControlRequest, ServerControlMessage>(
            WaitForServerControlRequest.CachedInstance, timeout.Token);
        await Task.Delay(200, timeout.Token);
        heldReply.IsCompleted.Should().BeFalse();
        callbackWrite.IsCompleted.Should().BeFalse();
        cleanup.IsCompleted.Should().BeFalse();

        Task<int> completion = coordinator.CompleteAsync(aggregateExitCode, isCanceled: true);

        await heldReply.WaitAsync(timeout.Token);
        await callbackWrite.WaitAsync(timeout.Token);
        (await cleanup.WaitAsync(timeout.Token)).Should().Be(new ServerControlMessage(ServerControlKinds.RunInvocationCleanup, aggregateExitCode, true));
        await data.RequestReplyAsync<InvocationCleanupCompleted, VoidResponse>(
            new InvocationCleanupCompleted("e", "i", cleanupSucceeded, cleanupSucceeded ? null : "cleanup failed"), timeout.Token);
        data.Dispose();
        control.Dispose();
        await application.StopPipeConnectionLoopsAsync(pipeLoops).WaitAsync(timeout.Token);
        ownerRun.SetResult(ExitCode.Success);

        (await completion.WaitAsync(timeout.Token)).Should().Be(cleanupSucceeded ? aggregateExitCode : ExitCode.GenericFailure);
        coordinator.HasFailed.Should().Be(!cleanupSucceeded);
        if (cleanupSucceeded)
        {
            errors.Should().BeEmpty();
        }
        else
        {
            errors.Should().ContainSingle().Which.Should().Contain("cleanup failed");
        }
        application.HasFailureDuringDispose.Should().BeFalse();
    }

    [TestMethod]
    [DataRow("1.4.0", false)]
    [DataRow("1.5.0", true)]
    public async Task CoordinatedSiblingHandshakeRequiresProtocol15AndNeverRepliesWithFallback(string version, bool accepted)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var errors = new List<string>();
        using var coordinator = new InvocationLifetimeCoordinator(
            InvocationLifetimeOwnerSelectorTests.CreateModule("Owner", ["Sql"]),
            TimeSpan.FromSeconds(30),
            reportWarning: _ => { },
            reportError: errors.Add);
        coordinator.OnOwnerHandshake(new HandshakeMessage(new Dictionary<byte, string>
        {
            [HandshakeMessagePropertyNames.InvocationLifetimeHandlers] = "[\"Sql\"]",
        }), "1.5.0", controlPipeAvailable: true);
        coordinator.OnSetupCompleted(new InvocationSetupCompleted("e", "i", true, null, []));
        TestApplication application = CreateApplication(
            new TestOptions(false, false, TestListFormat.Text),
            invocationLifetimeSiblingLaunch: await coordinator.WaitForSiblingLaunchAsync(timeout.Token),
            invocationLifetimeSiblingCoordinator: coordinator);
        Task loops = application.StartPipeConnectionLoops();
        var data = new NamedPipeClient(application.PipeName);
        data.RegisterAllSerializers();
        await data.ConnectAsync(timeout.Token);
        Task<HandshakeMessage> handshake = data.RequestReplyAsync<HandshakeMessage, HandshakeMessage>(
            new HandshakeMessage(new Dictionary<byte, string>
            {
                [HandshakeMessagePropertyNames.PID] = "1234",
                [HandshakeMessagePropertyNames.Architecture] = "x64",
                [HandshakeMessagePropertyNames.Framework] = ".NET 11.0.0",
                [HandshakeMessagePropertyNames.OS] = "Windows",
                [HandshakeMessagePropertyNames.SupportedProtocolVersions] = version,
                [HandshakeMessagePropertyNames.HostType] = HandshakeMessageHostTypes.TestHost,
                [HandshakeMessagePropertyNames.ModulePath] = "test.dll",
                [HandshakeMessagePropertyNames.TargetFramework] = "net11.0",
                [HandshakeMessagePropertyNames.ExecutionId] = "e",
                [HandshakeMessagePropertyNames.InstanceId] = "i",
            }), timeout.Token);
        if (accepted)
        {
            (await handshake.WaitAsync(timeout.Token)).Properties[HandshakeMessagePropertyNames.SupportedProtocolVersions].Should().Be("1.5.0");
            coordinator.HasFailed.Should().BeFalse();
            errors.Should().BeEmpty();
        }
        else
        {
            await coordinator.SiblingAbort.WaitAsync(timeout.Token);
            coordinator.HasFailed.Should().BeTrue();
            handshake.IsCompleted.Should().BeFalse();
            errors.Should().ContainSingle().Which.Should().Contain("Coordinated execution is stopped");
        }

        data.Dispose();
        await application.StopPipeConnectionLoopsAsync(loops).WaitAsync(timeout.Token);
        application.HasFailureDuringDispose.Should().BeFalse();
    }

    internal static TestApplication CreateApplication(
        TestOptions testOptions,
        IEnumerable<string>? forwardedArguments = null,
        IReadOnlyDictionary<string, string>? environmentVariables = null,
        ProjectLaunchProfile? launchProfile = null,
        string runtimeIdentifier = "",
        ArtifactPostProcessingManager? artifactPostProcessingManager = null,
        bool contextualModuleOutput = false,
        InvocationLifetimeCoordinator? invocationLifetimeOwnerCoordinator = null,
        InvocationLifetimeSiblingLaunch? invocationLifetimeSiblingLaunch = null,
        InvocationLifetimeCoordinator? invocationLifetimeSiblingCoordinator = null)
    {
        var module = new TestModule(
            new RunProperties("dotnet", "test.dll", null, runtimeIdentifier, string.Empty, string.Empty),
            ProjectFullPath: "test.csproj",
            TargetFramework: "net11.0",
            IsTestingPlatformApplication: true,
            LaunchSettings: launchProfile,
            TargetPath: "test.dll",
            DotnetRootArchVariableName: null,
            EnvironmentVariables: environmentVariables ?? ImmutableDictionary<string, string>.Empty);
        var buildOptions = new BuildOptions(
            new PathOptions(null, null, null, null, ResultsDirectoryLayout.Flat, null, null),
            HasNoRestore: false,
            HasNoBuild: false,
            Verbosity: null,
            NoLaunchProfile: false,
            NoLaunchProfileArguments: false,
            TestApplicationArguments: forwardedArguments?.ToImmutableArray() ?? [],
            MSBuildArgs: [],
            Device: null,
            ListDevices: false,
            EnvironmentVariables: ImmutableDictionary<string, string>.Empty);
        var reporter = new TerminalTestReporter(
            new CapturingConsole(),
            new TerminalTestReporterOptions
            {
                AnsiMode = AnsiMode.SimpleAnsi,
                ShowProgress = false,
                ContextualModuleOutput = contextualModuleOutput,
            });

        return new TestApplication(
            module,
            buildOptions,
            testOptions,
            TestResultsDirectoryResolver.CreateShared(buildOptions.PathOptions, Directory.GetCurrentDirectory()),
            reporter,
            _ => { },
            artifactPostProcessingManager: artifactPostProcessingManager,
            artifactPostProcessingInvocation: testOptions.IsArtifactPostProcessing
                ? new ArtifactPostProcessingInvocation("manifest.json")
                : null,
            invocationLifetimeOwnerCoordinator: invocationLifetimeOwnerCoordinator,
            invocationLifetimeSiblingLaunch: invocationLifetimeSiblingLaunch,
            invocationLifetimeSiblingCoordinator: invocationLifetimeSiblingCoordinator);
    }
}
