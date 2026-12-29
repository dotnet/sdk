// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.CommandLine;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.DotNet.Cli.Commands;
using Microsoft.DotNet.Cli.Commands.Run;
using Microsoft.DotNet.Cli.Utils;
using Microsoft.DotNet.FileBasedPrograms;
using Microsoft.DotNet.ProjectTools;
using Microsoft.VisualStudio.TestTools.UnitTesting.Combinatorial;

namespace Microsoft.DotNet.Cli.Tests;

/// <summary>
/// Tests Native AOT file-based run planning and launch invocation construction.
/// </summary>
[TestClass]
public class AotRunCommandTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public void PreCanceledTokenDoesNotCallLauncher()
    {
        var fixture = CreateFixture();
        try
        {
            var parseResult = Parser.Parse([
                "run",
                "--file", fixture.EntryPointPath,
                "--no-build",
                "--no-launch-profile",
            ]);
            using var cancellationSource = new CancellationTokenSource();
            cancellationSource.Cancel();
            bool launcherCalled = false;

            Assert.ThrowsExactly<OperationCanceledException>(() =>
                AotRunCommand.Execute(
                    parseResult,
                    _ =>
                    {
                        launcherCalled = true;
                        return (0, false);
                    },
                    cancellationSource.Token,
                    fixture.TestDirectory));

            Assert.IsFalse(launcherCalled);
        }
        finally
        {
            DeleteFixture(fixture);
        }
    }

    [TestMethod]
    [CombinatorialData]
    public void PostLaunchCancellationPreservesOnlySignalOwningChildExitCode(bool handledCooperativeSignal)
    {
        var fixture = CreateFixture();
        try
        {
            WriteLaunchSettings(fixture, """
                {
                    "profiles": {
                        "ExecutableProfile": {
                            "commandName": "Executable",
                            "executablePath": "fixture-app"
                        }
                    }
                }
                """);
            var parseResult = Parser.Parse([
                "run",
                "--file", fixture.EntryPointPath,
                "--no-build",
                "--launch-profile", "ExecutableProfile",
            ]);
            using var cancellationSource = new CancellationTokenSource();

            int Execute() => AotRunCommand.Execute(
                parseResult,
                _ =>
                {
                    cancellationSource.Cancel();
                    return (3, handledCooperativeSignal);
                },
                cancellationSource.Token,
                fixture.TestDirectory);

            if (handledCooperativeSignal)
            {
                Assert.AreEqual(3, Execute());
            }
            else
            {
                var exception = Assert.ThrowsExactly<OperationCanceledException>(() => Execute());
                Assert.AreEqual(cancellationSource.Token, exception.CancellationToken);
            }
        }
        finally
        {
            DeleteFixture(fixture);
        }
    }

    /// <summary>Verifies that an explicit no-build invocation reaches the launcher without prevalidating output.</summary>
    [TestMethod]
    public void EligibleSyntheticNoBuildProducesLaunchInvocation()
    {
        var fixture = CreateFixture();
        File.WriteAllText(Path.Join(fixture.TestDirectory, "App.csproj"), "<Project />");
        File.Delete(fixture.LaunchArtifacts.AppHost);
        File.Delete(fixture.LaunchArtifacts.Assembly);
        File.Delete(fixture.LaunchArtifacts.RuntimeConfig);
        string? originalDotnetRoot = NativeEntryPoint.DotnetRoot;
        string? rootVariableName = EnvironmentVariableNames.TryGetDotNetRootVariableName(
            RuntimeInformation.RuntimeIdentifier,
            RuntimeInformation.RuntimeIdentifier,
            $"v{Product.TargetFrameworkVersion}");
        string? originalRootVariable = rootVariableName is null ? null : Environment.GetEnvironmentVariable(rootVariableName);
        try
        {
            NativeEntryPoint.DotnetRoot = fixture.TestDirectory;
            if (rootVariableName is not null)
            {
                Environment.SetEnvironmentVariable(rootVariableName, null);
            }
            DateTime oldArtifactsTime = DateTime.UtcNow.AddDays(-1);
            Directory.SetLastWriteTimeUtc(fixture.ArtifactsPath, oldArtifactsTime);
            var parseResult = Parser.Parse([
                "run",
                "--file", fixture.EntryPointPath,
                "--no-build",
                "--no-launch-profile",
                "-e", "TEST_AOT_RUN=value",
                "--", "arg one", "--flag",
            ]);
            AotRunInvocation? invocation = null;

            int exitCode = AotRunCommand.Execute(
                parseResult,
                value =>
                {
                    invocation = value;
                    return (17, false);
                },
                TestContext.CancellationToken,
                fixture.TestDirectory);

            Assert.AreEqual(17, exitCode);
            Assert.IsNotNull(invocation);
            Assert.AreEqual(fixture.LaunchArtifacts.AppHost, invocation.Command);
            Assert.AreEqual("\"arg one\" --flag", invocation.CommandArguments);
            Assert.AreEqual("value", invocation.EnvironmentVariables["TEST_AOT_RUN"]);
            if (rootVariableName is not null)
            {
                Assert.AreEqual(fixture.TestDirectory, invocation.EnvironmentVariables[rootVariableName]);
            }
            Assert.AreEqual(fixture.TestDirectory, invocation.WorkingDirectory);
            Assert.IsGreaterThan(oldArtifactsTime, Directory.GetLastWriteTimeUtc(fixture.ArtifactsPath));
        }
        finally
        {
            NativeEntryPoint.DotnetRoot = originalDotnetRoot;
            if (rootVariableName is not null)
            {
                Environment.SetEnvironmentVariable(rootVariableName, originalRootVariable);
            }
            DeleteFixture(fixture);
        }
    }

    /// <summary>Verifies that a positional no-build invocation reuses a synthetic CSC cache.</summary>
    [TestMethod]
    public void EligiblePositionalNoBuildProducesLaunchInvocation()
    {
        var fixture = CreateFixture();
        string? originalDotnetRoot = NativeEntryPoint.DotnetRoot;
        try
        {
            NativeEntryPoint.DotnetRoot = fixture.TestDirectory;
            var parseResult = Parser.Parse([
                "run",
                fixture.EntryPointPath,
                "--no-build",
                "--no-launch-profile",
                "--", "arg one", "--flag",
            ]);
            AotRunInvocation? invocation = null;

            int exitCode = AotRunCommand.Execute(
                parseResult,
                value =>
                {
                    invocation = value;
                    return (17, false);
                },
                TestContext.CancellationToken,
                fixture.TestDirectory);

            Assert.AreEqual(17, exitCode);
            Assert.IsNotNull(invocation);
            Assert.AreEqual(fixture.LaunchArtifacts.AppHost, invocation.Command);
            Assert.AreEqual("\"arg one\" --flag", invocation.CommandArguments);
            Assert.AreEqual(fixture.TestDirectory, invocation.WorkingDirectory);
        }
        finally
        {
            NativeEntryPoint.DotnetRoot = originalDotnetRoot;
            DeleteFixture(fixture);
        }
    }

    /// <summary>Verifies that standard-input source code defers to the managed run implementation.</summary>
    [TestMethod]
    public void StandardInputFallsBackBeforePlanning()
    {
        var fixture = CreateFixture();
        try
        {
            DateTime oldArtifactsTime = DateTime.UtcNow.AddDays(-1);
            Directory.SetLastWriteTimeUtc(fixture.ArtifactsPath, oldArtifactsTime);
            var parseResult = Parser.Parse(["run", "-"]);

            Assert.ThrowsExactly<CommandNotAvailableInAotException>(() =>
                AotRunCommand.Execute(
                    parseResult,
                    static _ => throw new InvalidOperationException("Launcher should not be called."),
                    TestContext.CancellationToken,
                    fixture.TestDirectory));

            Assert.AreEqual(oldArtifactsTime, Directory.GetLastWriteTimeUtc(fixture.ArtifactsPath));
        }
        finally
        {
            DeleteFixture(fixture);
        }
    }

    /// <summary>Verifies that positional file discovery defers when the current directory contains a project.</summary>
    [TestMethod]
    public void PositionalFileWithProjectInCurrentDirectoryFallsBackBeforePlanning()
    {
        var fixture = CreateFixture();
        try
        {
            File.WriteAllText(Path.Join(fixture.TestDirectory, "App.csproj"), "<Project />");
            DateTime oldArtifactsTime = DateTime.UtcNow.AddDays(-1);
            Directory.SetLastWriteTimeUtc(fixture.ArtifactsPath, oldArtifactsTime);
            var parseResult = Parser.Parse([
                "run",
                fixture.EntryPointPath,
                "--no-build",
                "--no-launch-profile",
            ]);

            Assert.ThrowsExactly<CommandNotAvailableInAotException>(() =>
                AotRunCommand.Execute(
                    parseResult,
                    static _ => throw new InvalidOperationException("Launcher should not be called."),
                    TestContext.CancellationToken,
                    fixture.TestDirectory));

            Assert.AreEqual(oldArtifactsTime, Directory.GetLastWriteTimeUtc(fixture.ArtifactsPath));
        }
        finally
        {
            DeleteFixture(fixture);
        }
    }

    /// <summary>Verifies that missing project and file input reports the managed run error in-process.</summary>
    [TestMethod]
    public void NoProjectOrFileReportsManagedError()
    {
        var fixture = CreateFixture();
        try
        {
            var parseResult = Parser.Parse(["run"]);

            GracefulException exception = Assert.ThrowsExactly<GracefulException>(() =>
                AotRunCommand.Execute(
                    parseResult,
                    static _ => throw new InvalidOperationException("Launcher should not be called."),
                    TestContext.CancellationToken,
                    fixture.TestDirectory));

            Assert.AreEqual(
                string.Format(CliCommandStrings.RunCommandExceptionNoProjects, fixture.TestDirectory, "--project"),
                exception.Message);
        }
        finally
        {
            DeleteFixture(fixture);
        }
    }

    /// <summary>Verifies that multiple projects report the managed run error in-process.</summary>
    [TestMethod]
    public void MultipleProjectsReportManagedError()
    {
        var fixture = CreateFixture();
        try
        {
            File.WriteAllText(Path.Join(fixture.TestDirectory, "App1.csproj"), "<Project />");
            File.WriteAllText(Path.Join(fixture.TestDirectory, "App2.csproj"), "<Project />");
            var parseResult = Parser.Parse(["run"]);

            GracefulException exception = Assert.ThrowsExactly<GracefulException>(() =>
                AotRunCommand.Execute(
                    parseResult,
                    static _ => throw new InvalidOperationException("Launcher should not be called."),
                    TestContext.CancellationToken,
                    fixture.TestDirectory));

            Assert.AreEqual(
                string.Format(CliCommandStrings.RunCommandExceptionMultipleProjects, fixture.TestDirectory),
                exception.Message);
        }
        finally
        {
            DeleteFixture(fixture);
        }
    }

    /// <summary>Verifies that a Project launch profile decorates a synthetic launch.</summary>
    [TestMethod]
    public void ProjectLaunchProfileDecoratesSyntheticLaunch()
    {
        var fixture = CreateFixture();
        string? originalDotnetRoot = NativeEntryPoint.DotnetRoot;
        try
        {
            NativeEntryPoint.DotnetRoot = fixture.TestDirectory;
            WriteLaunchSettings(fixture, $$"""
                {
                    "profiles": {
                        "ProjectProfile": {
                            "commandName": "Project",
                            "commandLineArgs": "profileArg1 profileArg2",
                            "applicationUrl": "https://localhost:5001",
                            "environmentVariables": {
                                "PROFILE_ONLY": "profile-value",
                                "OVERRIDE": "profile-value"
                            }
                        }
                    }
                }
                """);
            var parseResult = Parser.Parse([
                "run",
                "--file", fixture.EntryPointPath,
                "--no-build",
                "-e", "OVERRIDE=cli-value",
            ]);
            AotRunInvocation? invocation = null;

            int exitCode = AotRunCommand.Execute(
                parseResult,
                value =>
                {
                    invocation = value;
                    return (17, false);
                },
                TestContext.CancellationToken,
                fixture.TestDirectory);

            Assert.AreEqual(17, exitCode);
            Assert.IsNotNull(invocation);
            Assert.AreEqual(fixture.LaunchArtifacts.AppHost, invocation.Command);
            Assert.AreEqual("profileArg1 profileArg2", invocation.CommandArguments);
            Assert.AreEqual(fixture.TestDirectory, invocation.WorkingDirectory);
            Assert.AreEqual(fixture.ArtifactsPath, invocation.ArtifactsPath);
            Assert.AreEqual("ProjectProfile", invocation.EnvironmentVariables["DOTNET_LAUNCH_PROFILE"]);
            Assert.AreEqual("https://localhost:5001", invocation.EnvironmentVariables["ASPNETCORE_URLS"]);
            Assert.AreEqual("profile-value", invocation.EnvironmentVariables["PROFILE_ONLY"]);
            Assert.AreEqual("cli-value", invocation.EnvironmentVariables["OVERRIDE"]);
        }
        finally
        {
            NativeEntryPoint.DotnetRoot = originalDotnetRoot;
            DeleteFixture(fixture);
        }
    }

    /// <summary>Verifies that launch profile arguments requiring MSBuild defer to the managed CLI.</summary>
    [TestMethod]
    [DataRow("Project", "ProjectProfile")]
    [DataRow("Executable", "ExecutableProfile")]
    public void LaunchProfileWithMSBuildPropertiesFallsBackToManaged(string commandName, string profileName)
    {
        var fixture = CreateFixture();
        try
        {
            WriteLaunchSettings(fixture, $$"""
                {
                    "profiles": {
                        "{{profileName}}": {
                            "commandName": "{{commandName}}",
                            "executablePath": "profile-executable",
                            "commandLineArgs": "$(MSBuildProjectDirectory)"
                        }
                    }
                }
                """);
            var parseResult = Parser.Parse([
                "run",
                "--file", fixture.EntryPointPath,
                "--no-build",
                "--launch-profile", profileName,
            ]);

            Assert.ThrowsExactly<CommandNotAvailableInAotException>(() =>
                AotRunCommand.Execute(
                    parseResult,
                    static _ => throw new InvalidOperationException("Launcher should not be called."),
                    TestContext.CancellationToken,
                    fixture.TestDirectory));
        }
        finally
        {
            DeleteFixture(fixture);
        }
    }

    /// <summary>Verifies that launch profile fields requiring MSBuild defer to the managed CLI.</summary>
    [TestMethod]
    [DataRow("Executable", "\"executablePath\": \"$(MSBuildProjectDirectory)\"")]
    [DataRow("Executable", "\"executablePath\": \"profile-executable\", \"workingDirectory\": \"$(MSBuildProjectDirectory)\"")]
    [DataRow("Executable", "\"executablePath\": \"profile-executable\", \"environmentVariables\": { \"VALUE\": \"$(MSBuildProjectDirectory)\" }")]
    [DataRow("Project", "\"applicationUrl\": \"$(MSBuildProjectDirectory)\"")]
    [DataRow("Project", "\"environmentVariables\": { \"VALUE\": \"$(MSBuildProjectDirectory)\" }")]
    public void LaunchProfileFieldWithMSBuildPropertyFallsBackToManaged(string commandName, string settings)
    {
        var fixture = CreateFixture();
        try
        {
            WriteLaunchSettings(fixture, $$"""
                {
                    "profiles": {
                        "Profile": {
                            "commandName": "{{commandName}}",
                            {{settings}}
                        }
                    }
                }
                """);
            var parseResult = Parser.Parse([
                "run",
                "--file", fixture.EntryPointPath,
                "--no-build",
                "--launch-profile", "Profile",
            ]);

            Assert.ThrowsExactly<CommandNotAvailableInAotException>(() =>
                AotRunCommand.Execute(
                    parseResult,
                    static _ => throw new InvalidOperationException("Launcher should not be called."),
                    TestContext.CancellationToken,
                    fixture.TestDirectory));
        }
        finally
        {
            DeleteFixture(fixture);
        }
    }

    /// <summary>Verifies that a no-build Executable launch profile bypasses the synthetic build cache.</summary>
    [TestMethod]
    public void ExecutableLaunchProfileBypassesSyntheticCache()
    {
        var fixture = CreateFixture();
        try
        {
            string profileDirectory = Path.Join(fixture.TestDirectory, "profile-working-directory");
            Directory.CreateDirectory(profileDirectory);
            WriteLaunchSettings(fixture, """
                {
                    "profiles": {
                        "ExecutableProfile": {
                            "commandName": "Executable",
                            "executablePath": "profile-executable",
                            "workingDirectory": "profile-working-directory",
                            "commandLineArgs": "$(MSBuildProjectDirectory)",
                            "environmentVariables": {
                                "PROFILE_ONLY": "profile-value",
                                "OVERRIDE": "profile-value"
                            }
                        }
                    }
                }
                """);
            File.WriteAllText(fixture.EntryPointPath, "#:package Example@1.0.0\nConsole.WriteLine(42);");
            Directory.Delete(fixture.ArtifactsPath, recursive: true);
            var parseResult = Parser.Parse([
                "run",
                "--file", fixture.EntryPointPath,
                "--no-build",
                "--launch-profile", "ExecutableProfile",
                "-e", "OVERRIDE=cli-value",
                "--", "cli arg", "--flag",
            ]);
            AotRunInvocation? invocation = null;

            int exitCode = AotRunCommand.Execute(
                parseResult,
                value =>
                {
                    invocation = value;
                    return (17, false);
                },
                TestContext.CancellationToken,
                fixture.TestDirectory);

            Assert.AreEqual(17, exitCode);
            Assert.IsNotNull(invocation);
            Assert.AreEqual("profile-executable", invocation.Command);
            Assert.AreEqual("\"cli arg\" --flag", invocation.CommandArguments);
            Assert.AreEqual(profileDirectory, invocation.WorkingDirectory);
            Assert.IsNull(invocation.ArtifactsPath);
            Assert.AreEqual("ExecutableProfile", invocation.EnvironmentVariables["DOTNET_LAUNCH_PROFILE"]);
            Assert.AreEqual("profile-value", invocation.EnvironmentVariables["PROFILE_ONLY"]);
            Assert.AreEqual("cli-value", invocation.EnvironmentVariables["OVERRIDE"]);
            string? rootVariableName = EnvironmentVariableNames.TryGetDotNetRootVariableName(
                RuntimeInformation.RuntimeIdentifier,
                RuntimeInformation.RuntimeIdentifier,
                $"v{Product.TargetFrameworkVersion}");
            if (rootVariableName is not null)
            {
                Assert.DoesNotContain(rootVariableName, invocation.EnvironmentVariables.Keys);
            }
            Assert.IsFalse(Directory.Exists(fixture.ArtifactsPath));
        }
        finally
        {
            DeleteFixture(fixture);
        }
    }

    /// <summary>Verifies that no-build launches existing synthetic output after the source changes.</summary>
    [TestMethod]
    public void ChangedSourceWithDirectiveStillLaunchesNoBuildOutput()
    {
        var fixture = CreateFixture();
        string? originalDotnetRoot = NativeEntryPoint.DotnetRoot;
        try
        {
            NativeEntryPoint.DotnetRoot = fixture.TestDirectory;
            File.WriteAllText(fixture.EntryPointPath, "#:package Example@1.0.0\nConsole.WriteLine(42);");
            File.SetLastWriteTimeUtc(fixture.EntryPointPath, File.GetLastWriteTimeUtc(fixture.SuccessCachePath).AddSeconds(1));
            var parseResult = Parser.Parse([
                "run",
                "--file", fixture.EntryPointPath,
                "--no-build",
                "--no-launch-profile",
            ]);
            AotRunInvocation? invocation = null;

            int exitCode = AotRunCommand.Execute(
                parseResult,
                value =>
                {
                    invocation = value;
                    return (17, false);
                },
                cancellationToken: TestContext.CancellationToken);

            Assert.AreEqual(17, exitCode);
            Assert.IsNotNull(invocation);
            Assert.AreEqual(fixture.LaunchArtifacts.AppHost, invocation.Command);
        }
        finally
        {
            NativeEntryPoint.DotnetRoot = originalDotnetRoot;
            DeleteFixture(fixture);
        }
    }

    /// <summary>Verifies that only the SDK's default bare 'dotnet' cached run command is replaced with the muxer beside the selected SDK.</summary>
    /// <param name="isDefaultDotnetHostCommand">Whether the cached run command is the SDK default.</param>
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void CachedDefaultDotnetRunCommandUsesMuxerBesideSelectedSdk(bool isDefaultDotnetHostCommand)
    {
        var fixture = CreateFixture();
        string? originalDotnetRoot = NativeEntryPoint.DotnetRoot;
        string? rootVariableName = EnvironmentVariableNames.TryGetDotNetRootVariableName(
            RuntimeInformation.RuntimeIdentifier,
            RuntimeInformation.RuntimeIdentifier,
            $"v{Product.TargetFrameworkVersion}");
        string? originalRootVariable = rootVariableName is null ? null : Environment.GetEnvironmentVariable(rootVariableName);
        try
        {
            string hostRoot = Path.Join(fixture.TestDirectory, "host");
            string sdkInstallationRoot = Path.Join(fixture.TestDirectory, "sdk-installation");
            string sdkDirectory = Path.Join(sdkInstallationRoot, "sdk", "11.0.100-test");
            string sdkMuxerPath = Path.Join(sdkInstallationRoot, Muxer.MuxerName + Constants.ExeSuffix);
            Directory.CreateDirectory(hostRoot);
            Directory.CreateDirectory(sdkDirectory);
            File.WriteAllText(sdkMuxerPath, string.Empty);
            File.WriteAllText(
                Path.Join(sdkDirectory, "dotnet.runtimeconfig.json"),
                """{ "runtimeOptions": { "framework": { "name": "Microsoft.NETCore.App", "version": "11.0.0-test" } } }""");
            NativeEntryPoint.DotnetRoot = hostRoot;
            if (rootVariableName is not null)
            {
                Environment.SetEnvironmentVariable(rootVariableName, null);
            }

            Dictionary<string, string> globalProperties = CommonRunHelpers.CreateFileBasedRunGlobalProperties();
            globalProperties["NuGetInteractive"] = "false";
            var cacheEntry = new RunFileBuildCacheEntry(globalProperties)
            {
                BuildLevel = BuildLevel.All,
                SdkVersion = Product.Version,
                RuntimeVersion = "11.0.0-test",
                Run = new RunProperties(
                    "dotnet",
                    "exec app.dll",
                    fixture.TestDirectory,
                    RuntimeInformation.RuntimeIdentifier,
                    RuntimeInformation.RuntimeIdentifier,
                    $"v{Product.TargetFrameworkVersion}",
                    isDefaultDotnetHostCommand),
            };
            string startCachePath = Path.Join(fixture.ArtifactsPath, FileBasedAppRunPlan.BuildStartCacheFileName);
            File.WriteAllText(startCachePath, fixture.EntryPointPath);
            using (var stream = File.Create(fixture.SuccessCachePath))
            {
                JsonSerializer.Serialize(stream, cacheEntry, RunFileBuildCacheJsonSerializerContext.Default.RunFileBuildCacheEntry);
            }
            DateTime buildTimeUtc = DateTime.UtcNow.AddSeconds(-2);
            File.SetLastWriteTimeUtc(fixture.EntryPointPath, buildTimeUtc.AddSeconds(-2));
            File.SetLastWriteTimeUtc(startCachePath, buildTimeUtc.AddSeconds(-1));
            File.SetLastWriteTimeUtc(fixture.SuccessCachePath, buildTimeUtc);

            using var _ = new SdkDirectoryScope(sdkDirectory);
            var parseResult = Parser.Parse([
                "run",
                "--file", fixture.EntryPointPath,
                "--no-launch-profile",
            ]);
            AotRunInvocation? invocation = null;

            int exitCode = AotRunCommand.Execute(
                parseResult,
                value =>
                {
                    invocation = value;
                    return (17, false);
                },
                TestContext.CancellationToken,
                fixture.TestDirectory);

            Assert.AreEqual(17, exitCode);
            Assert.IsNotNull(invocation);
            Assert.AreEqual(isDefaultDotnetHostCommand ? sdkMuxerPath : "dotnet", invocation.Command);
            Assert.AreEqual("exec app.dll", invocation.CommandArguments);
            if (rootVariableName is not null)
            {
                Assert.AreEqual(sdkInstallationRoot, invocation.EnvironmentVariables[rootVariableName]);
            }
        }
        finally
        {
            NativeEntryPoint.DotnetRoot = originalDotnetRoot;
            if (rootVariableName is not null)
            {
                Environment.SetEnvironmentVariable(rootVariableName, originalRootVariable);
            }
            DeleteFixture(fixture);
        }
    }

    /// <summary>Verifies that run properties append application arguments without introducing a leading separator.</summary>
    /// <param name="cachedArguments">The cached run arguments.</param>
    /// <param name="expectedArguments">The expected final command arguments.</param>
    [TestMethod]
    [DataRow("cached-argument", "cached-argument \"app arg\"")]
    [DataRow(null, "\"app arg\"")]
    public void RunPropertiesApplicationArgumentsDoNotStartWithSeparator(string? cachedArguments, string expectedArguments)
    {
        var runProperties = new RunProperties("test-command", cachedArguments, workingDirectory: null);
        string? actualArguments = runProperties.WithApplicationArguments(["app arg"]).Arguments;

        Assert.AreEqual(expectedArguments, actualArguments);
    }

    /// <summary>Verifies that unsupported options defer before cache planning or launch side effects.</summary>
    [TestMethod]
    public void UnsupportedOptionFallsBackBeforePlanning()
    {
        var fixture = CreateFixture();
        try
        {
            DateTime oldArtifactsTime = DateTime.UtcNow.AddDays(-1);
            Directory.SetLastWriteTimeUtc(fixture.ArtifactsPath, oldArtifactsTime);
            var parseResult = Parser.Parse([
                "run",
                "--file", fixture.EntryPointPath,
                "--no-build",
                "--no-launch-profile",
                "--configuration", "Release",
            ]);

            IReadOnlyList<string> messages = CaptureVerboseMessages(() =>
                Assert.Throws<CommandNotAvailableInAotException>(() =>
                    AotRunCommand.Execute(
                        parseResult,
                        static _ => throw new InvalidOperationException("Launcher should not be called."),
                        cancellationToken: TestContext.CancellationToken)));

            Assert.AreEqual(oldArtifactsTime, Directory.GetLastWriteTimeUtc(fixture.ArtifactsPath));
            Assert.Contains("--configuration", string.Join(Environment.NewLine, messages));
        }
        finally
        {
            DeleteFixture(fixture);
        }
    }

    /// <summary>Verifies that a newly added explicit run option defaults to managed fallback.</summary>
    [TestMethod]
    public void ExplicitOptionOutsideAllowlistFallsBackBeforePlanning()
    {
        var fixture = CreateFixture();
        try
        {
            DateTime oldArtifactsTime = DateTime.UtcNow.AddDays(-1);
            Directory.SetLastWriteTimeUtc(fixture.ArtifactsPath, oldArtifactsTime);
            var definition = new RunCommandDefinition();
            var futureOption = new Option<bool>("--future-option");
            definition.Options.Add(futureOption);
            var parseResult = definition.Parse([
                "--file", fixture.EntryPointPath,
                "--no-build",
                "--no-launch-profile",
                "--future-option",
            ]);
            Assert.IsEmpty(parseResult.Errors);

            Assert.Throws<CommandNotAvailableInAotException>(() =>
                AotRunCommand.Execute(
                    parseResult,
                    static _ => throw new InvalidOperationException("Launcher should not be called."),
                    cancellationToken: TestContext.CancellationToken));

            Assert.AreEqual(oldArtifactsTime, Directory.GetLastWriteTimeUtc(fixture.ArtifactsPath));
        }
        finally
        {
            DeleteFixture(fixture);
        }
    }

    private static AotRunCommandTestFixture CreateFixture()
    {
        string testDirectory = Path.Join(Path.GetTempPath(), $"dotnet-aot-run-{Guid.NewGuid():N}");
        Directory.CreateDirectory(testDirectory);
        string entryPointPath = Path.Join(testDirectory, "Program.cs");
        File.WriteAllText(entryPointPath, "Console.WriteLine(42);");
        string artifactsPath = VirtualProjectBuilder.GetArtifactsPath(entryPointPath);
        Directory.CreateDirectory(artifactsPath);
        var previousEntry = new RunFileBuildCacheEntry
        {
            BuildLevel = BuildLevel.Csc,
            SdkVersion = "11.0.100-test",
            RuntimeVersion = "11.0.0-test",
        };
        string successCachePath = Path.Join(artifactsPath, FileBasedAppRunPlan.BuildSuccessCacheFileName);
        using (var stream = File.Create(successCachePath))
        {
            JsonSerializer.Serialize(stream, previousEntry, RunFileBuildCacheJsonSerializerContext.Default.RunFileBuildCacheEntry);
        }
        var launchArtifacts = FileBasedAppRunPlan.GetCscBuiltProgramLaunchArtifacts(entryPointPath, artifactsPath);
        foreach (string path in new[] { launchArtifacts.AppHost, launchArtifacts.Assembly, launchArtifacts.RuntimeConfig })
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, string.Empty);
        }
        DateTime buildTimeUtc = DateTime.UtcNow.AddSeconds(-2);
        File.SetLastWriteTimeUtc(entryPointPath, buildTimeUtc.AddSeconds(-1));
        File.SetLastWriteTimeUtc(successCachePath, buildTimeUtc);

        return new AotRunCommandTestFixture(testDirectory, entryPointPath, artifactsPath, successCachePath, launchArtifacts);
    }

    private static void WriteLaunchSettings(AotRunCommandTestFixture fixture, string contents)
        => File.WriteAllText(Path.Join(fixture.TestDirectory, "Program.run.json"), contents);

    private static IReadOnlyList<string> CaptureVerboseMessages(Action action)
    {
        bool originalVerbose = CommandLoggingContext.IsVerbose;
        var reporter = new BufferedReporter();
        try
        {
            CommandLoggingContext.SetVerbose(true);
            Reporter.SetVerbose(reporter);
            action();
            return reporter.Lines.ToArray();
        }
        finally
        {
            Reporter.SetVerbose(Reporter.ConsoleOutReporter);
            CommandLoggingContext.SetVerbose(originalVerbose);
            Reporter.Reset();
        }
    }

    private static void DeleteFixture(AotRunCommandTestFixture fixture)
    {
        Directory.Delete(fixture.TestDirectory, recursive: true);
        if (Directory.Exists(fixture.ArtifactsPath))
        {
            Directory.Delete(fixture.ArtifactsPath, recursive: true);
        }
    }

    }
