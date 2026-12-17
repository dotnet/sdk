// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Immutable;
using System.Diagnostics;
using Microsoft.DotNet.Cli.Commands.Run;
using Microsoft.DotNet.Cli.Commands.Test;
using Microsoft.DotNet.Cli.Commands.Test.Terminal;
using Microsoft.DotNet.Cli.Utils;
using Microsoft.DotNet.ProjectTools;
using Microsoft.Testing.Platform.OutputDevice.Terminal;
using OpenTelemetry;
using OpenTelemetry.Trace;

namespace dotnet.Tests.CommandTests.Test;

[TestClass]
public sealed class TestApplicationLaunchTests
{
    [TestMethod]
    [DataRow(null, ActivityTraceFlags.None)]
    [DataRow(null, ActivityTraceFlags.Recorded)]
    [DataRow("00-30f1a2ed78f69d81d3b01c9377a5650c-55279f040a84c4c9-01", ActivityTraceFlags.Recorded)]
    public void CreateProcessStartInfo_PropagatesCurrentActivityContext(string? parentId, ActivityTraceFlags flags)
    {
        using var provider = Sdk.CreateTracerProviderBuilder().Build();
        using var activity = new Activity("dotnet test").SetIdFormat(ActivityIdFormat.W3C);
        if (parentId is not null)
        {
            activity.SetParentId(parentId);
        }
        activity.Start();
        activity.ActivityTraceFlags = flags;
        activity.TraceStateString = "vendor=value";
        using TestApplication application = CreateApplication(new TestOptions(false, false, TestListFormat.Text));

        ProcessStartInfo startInfo = application.CreateProcessStartInfo();

        startInfo.Environment[Activities.TRACEPARENT].Should().Be(activity.Id);
        startInfo.Environment[Activities.TRACESTATE].Should().Be("vendor=value");
    }

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(false, true)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void CreateProcessStartInfo_ExplicitTraceContextOverridesCurrentActivity(bool commandLine, bool withState)
    {
        using var provider = Sdk.CreateTracerProviderBuilder().Build();
        using var activity = new Activity("dotnet test").SetIdFormat(ActivityIdFormat.W3C).Start();
        activity.TraceStateString = "vendor=ambient";
        string parentName = OperatingSystem.IsWindows() && !withState ? "traceparent" : Activities.TRACEPARENT;
        var environment = new Dictionary<string, string>
        {
            [parentName] = "00-30f1a2ed78f69d81d3b01c9377a5650c-55279f040a84c4c9-01",
        };
        if (withState)
        {
            environment[Activities.TRACESTATE] = "vendor=explicit";
        }
        new ProcessStartInfo().Environment.TryGetValue(Activities.TRACESTATE, out string? inheritedState);
        using TestApplication application = CreateApplication(
            new TestOptions(false, false, TestListFormat.Text),
            environmentVariables: commandLine ? environment : null,
            launchProfile: commandLine ? null : new ProjectLaunchProfile
            {
                EnvironmentVariables = environment.ToImmutableDictionary(),
            });

        ProcessStartInfo startInfo = application.CreateProcessStartInfo();

        startInfo.Environment[Activities.TRACEPARENT].Should().Be(environment[parentName]);
        startInfo.Environment.TryGetValue(Activities.TRACESTATE, out string? traceState);
        traceState.Should().Be(withState ? "vendor=explicit" : inheritedState);
    }

    [TestMethod]
    public void CreateProcessStartInfo_WithoutCurrentActivityPreservesInheritedTraceContext()
    {
        Activity? previousActivity = Activity.Current;
        try
        {
            Activity.Current = null;
            var inheritedEnvironment = new ProcessStartInfo().Environment;
            using TestApplication application = CreateApplication(new TestOptions(false, false, TestListFormat.Text));

            ProcessStartInfo startInfo = application.CreateProcessStartInfo();

            foreach (string name in new[] { Activities.TRACEPARENT, Activities.TRACESTATE })
            {
                startInfo.Environment.TryGetValue(name, out string? actual).Should()
                    .Be(inheritedEnvironment.TryGetValue(name, out string? expected));
                actual.Should().Be(expected);
            }
        }
        finally
        {
            Activity.Current = previousActivity;
        }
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
    public void CreateProcessStartInfo_ContextualOutput_DisablesAzureDevOpsHostGroups()
    {
        using TestApplication application = CreateApplication(
            new TestOptions(false, false, TestListFormat.Text),
            contextualModuleOutput: true);

        ProcessStartInfo startInfo = application.CreateProcessStartInfo();

        startInfo.Environment["TESTINGPLATFORM_DOTNETTEST_DISABLE_AZDO_HOST_GROUPS"].Should().Be("1");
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
        }

        string loggedArguments = application.GetArgumentsForLogging(startInfo.Arguments);
        loggedArguments.Should().NotContain("http://127.0.0.1:");
        loggedArguments.Should().NotContain(CliConstants.DotNetTestHttpTokenOptionKey);
    }

    [TestMethod]
    public void Dispose_BrowserWasm_DeletesHttpTransportResponseFile()
    {
        string responseFilePath;
        using (TestApplication application = CreateApplication(
            new TestOptions(false, false, TestListFormat.Text),
            runtimeIdentifier: "browser-wasm"))
        {
            application.CreateProcessStartInfo();
            responseFilePath = application.HttpResponseFilePath!;
            File.Exists(responseFilePath).Should().BeTrue();
        }

        File.Exists(responseFilePath).Should().BeFalse();
    }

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
    [DataRow("1.0.0", true, true)]
    [DataRow("1.3.0", true, true)]
    [DataRow("1.3.0", false, false)]
    [DataRow("", true, false)]
    public void CreateHandshakeMessage_AdvertisesTestProgressOnlyWhenRequestedForAnAcceptedVersion(string version, bool includeTestProgress, bool expected)
    {
        using TestApplication application = CreateApplication(new TestOptions(false, false, TestListFormat.Text));

        Dictionary<byte, string> properties = application.CreateHandshakeMessage(version, includeTestProgress: includeTestProgress).Properties;

        properties.ContainsKey(HandshakeMessagePropertyNames.TestProgressSupported).Should().Be(expected);
        if (expected)
        {
            properties[HandshakeMessagePropertyNames.TestProgressSupported].Should().Be(bool.TrueString);
        }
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

    private static TestApplication CreateApplication(
        TestOptions testOptions,
        IEnumerable<string>? forwardedArguments = null,
        IReadOnlyDictionary<string, string>? environmentVariables = null,
        ProjectLaunchProfile? launchProfile = null,
        string runtimeIdentifier = "",
        bool contextualModuleOutput = false)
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
            _ => { });
    }
}
