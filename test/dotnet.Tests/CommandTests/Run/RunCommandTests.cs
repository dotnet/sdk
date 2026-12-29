// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.DotNet.Cli.Commands;
using Microsoft.DotNet.Cli.Commands.Run;
using Microsoft.DotNet.Cli.MSBuild.Tests;
using Microsoft.DotNet.Cli.Utils;
using Microsoft.DotNet.ProjectTools;

namespace Microsoft.DotNet.Cli.Run.Tests;

[TestClass]
public sealed class RunCommandTests : SdkTest
{
    [TestMethod]
    [DataRow(null)]
    [DataRow("explicit-extensions-path")]
    public void EvaluationPreservesMSBuildExtensionsPathProperty(string? extensionsPath)
    {
        var properties = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (extensionsPath is not null)
        {
            properties["MSBuildExtensionsPath"] = extensionsPath;
        }

        var result = CommonRunHelpers.GetGlobalPropertiesFromArgs(MSBuildArgs.FromProperties(new(properties)));

        result.TryGetValue("MSBuildExtensionsPath", out string? actual).Should().Be(extensionsPath is not null);
        actual.Should().Be(extensionsPath);
    }

    // The same syntax works on Windows and Unix ($VAR does not get expanded Unix).
    private static string EnvironmentVariableReference(string name)
        => $"%{name}%";

    private static RunCommand CreateRunCommand(
        string projectPath,
        bool noLaunchProfileArguments = false,
        string[]? applicationArgs = null)
        => new(
            noBuild: true,
            projectFileFullPath: projectPath,
            entryPointFileFullPath: null,
            launchProfile: null,
            noLaunchProfile: false,
            noLaunchProfileArguments: noLaunchProfileArguments,
            device: null,
            listDevices: false,
            noRestore: false,
            noCache: false,
            interactive: false,
            msbuildArgs: MSBuildArgs.FromOtherArgs([]),
            applicationArgs: applicationArgs ?? [],
            readCodeFromStdin: false,
            environmentVariables: new Dictionary<string, string>());

    [TestMethod]
    public void VirtualProjectBuildRejectsCancellationBeforeStarting()
    {
        var testDirectory = TestAssetsManager.CreateTestDirectory();
        var sourceFile = Path.Join(testDirectory.Path, "Program.cs");
        File.WriteAllText(sourceFile, "Console.WriteLine();");
        var command = new VirtualProjectBuildingCommand(
            sourceFile,
            MSBuildArgs.FromOtherArgs([]));
        using var cancellationSource = CancellationTokenSource.CreateLinkedTokenSource(TestContext.CancellationToken);
        cancellationSource.Cancel();

        Assert.ThrowsExactly<OperationCanceledException>(() => command.Execute(cancellationSource.Token));
    }

    [TestMethod]
    public void EnvironmentVariableExpansion_Project()
    {
        var testAppName = "AppThatOutputsDotnetLaunchProfile";
        var testInstance = TestAssetsManager.CopyTestAsset(testAppName)
            .WithSource();

        var testProjectDirectory = testInstance.Path;
        var launchSettingsPath = Path.Combine(testProjectDirectory, "Properties", "launchSettings.json");

        File.WriteAllText(launchSettingsPath, $$"""
            {
              "profiles": {
                "First": {
                  "commandName": "Project",
                  "commandLineArgs": "arg1 arg2 arg3",
                  "environmentVariables": {
                    "TEST_VAR1": "{{EnvironmentVariableReference("VAR1")}}"
                  }
                }
              }
            }
            """);

        var cmd = new DotnetCommand(Log, "run")
            .WithWorkingDirectory(testProjectDirectory)
            .WithEnvironmentVariable("VAR1", "VALUE1")
            .Execute();

        cmd.Should().Pass()
            .And.HaveStdOutContaining("DOTNET_LAUNCH_PROFILE=<<<First>>>")
            .And.HaveStdOutContaining("TEST_VAR1=<<<VALUE1>>>")
            .And.HaveStdOutContaining("ARGS=arg1,arg2,arg3");

        cmd.StdErr.Should().Contain(string.Format(CliCommandStrings.UsingLaunchSettingsFromMessage, launchSettingsPath));
    }

    [TestMethod]
    public void MSBuildPropertyExpansion_Project()
    {
        var testAppName = "AppThatOutputsDotnetLaunchProfile";
        var testInstance = TestAssetsManager.CopyTestAsset(testAppName)
            .WithSource();

        var testProjectDirectory = testInstance.Path;
        var launchSettingsPath = Path.Combine(testProjectDirectory, "Properties", "launchSettings.json");

        File.WriteAllText(launchSettingsPath, """
            {
              "profiles": {
                "First": {
                  "commandName": "Project",
                  "commandLineArgs": "\"$(MSBuildProjectDirectory)\" \"$([System.Int32]::MaxValue)\" \"@(Items)\" \"%(Identity)\"",
                  "environmentVariables": {
                    "TEST_VAR1": "$(MSBuildProjectDirectory)"
                  }
                }
              }
            }
            """);

        new DotnetCommand(Log, "run")
        {
            EnvironmentToRemove = { "MSBUILD_EXE_PATH", "MSBuildSDKsPath", "MSBuildExtensionsPath" }
        }
            .WithWorkingDirectory(testProjectDirectory)
            .Execute()
            .Should().Pass()
            .And.HaveStdOutContaining($"ARGS={testProjectDirectory},{int.MaxValue},@(Items),%(Identity)")
            .And.HaveStdOutContaining($"TEST_VAR1=<<<{testProjectDirectory}>>>");
    }

    [TestMethod]
    public void MSBuildPropertyExpansion_Project_UsesPostComputeRunArgumentsValue()
    {
        TestAsset testInstance = TestAssetsManager.CopyTestAsset("AppThatOutputsDotnetLaunchProfile")
            .WithSource();

        File.WriteAllText(Path.Combine(testInstance.Path, "Properties", "launchSettings.json"), """
            {
              "profiles": {
                "First": {
                  "commandName": "Project",
                  "environmentVariables": {
                    "TEST_VAR1": "$(LaunchEnvironment)"
                  }
                }
              }
            }
            """);
        File.WriteAllText(Path.Combine(testInstance.Path, "Directory.Build.targets"), """
            <Project>
              <Target Name="SetLaunchEnvironment" BeforeTargets="ComputeRunArguments">
                <PropertyGroup>
                  <LaunchEnvironment>post-target</LaunchEnvironment>
                </PropertyGroup>
              </Target>
            </Project>
            """);

        new DotnetCommand(Log, "run")
            .WithWorkingDirectory(testInstance.Path)
            .Execute()
            .Should().Pass()
            .And.HaveStdOutContaining("TEST_VAR1=<<<post-target>>>");
    }

    [TestMethod]
    public void MSBuildPropertyExpansion_Project_IgnoresCommandLineArgsWhenRunArgumentsAreSet()
    {
        TestAsset testInstance = TestAssetsManager.CopyTestAsset("AppThatOutputsDotnetLaunchProfile")
            .WithSource();

        File.WriteAllText(Path.Combine(testInstance.Path, "Properties", "launchSettings.json"), """
            {
              "profiles": {
                "First": {
                  "commandName": "Project",
                  "commandLineArgs": "$([)",
                  "environmentVariables": {
                    "TEST_VAR1": "profile-environment"
                  }
                }
              }
            }
            """);
        File.WriteAllText(Path.Combine(testInstance.Path, "Directory.Build.targets"), """
            <Project>
              <Target Name="SetRunArguments" AfterTargets="ComputeRunArguments">
                <PropertyGroup>
                  <RunArguments>target-argument</RunArguments>
                </PropertyGroup>
              </Target>
            </Project>
            """);

        new DotnetCommand(Log, "run")
            .WithWorkingDirectory(testInstance.Path)
            .Execute()
            .Should().Pass()
            .And.HaveStdOutContaining("ARGS=target-argument")
            .And.HaveStdOutContaining("TEST_VAR1=<<<profile-environment>>>")
            .And.NotHaveStdErrContaining("could not be applied");
    }

    [TestMethod]
    public void InvalidMSBuildExpressionInLaunchSettingsDoesNotPreventRun()
    {
        TestAsset testInstance = TestAssetsManager.CopyTestAsset("AppThatOutputsDotnetLaunchProfile")
            .WithSource();

        string launchSettingsPath = Path.Combine(testInstance.Path, "Properties", "launchSettings.json");
        File.WriteAllText(launchSettingsPath, """
            {
              "profiles": {
                "First": {
                  "commandName": "Project",
                  "commandLineArgs": "$([)"
                }
              }
            }
            """);

        new DotnetCommand(Log, "run")
            .WithWorkingDirectory(testInstance.Path)
            .Execute()
            .Should().Pass()
            .And.HaveStdErrContaining(string.Format(
                CliCommandStrings.RunCommandExceptionCouldNotApplyLaunchSettings,
                LaunchProfileParser.GetLaunchProfileDisplayName(launchProfile: null),
                "").Trim());
    }

    [TestMethod]
    public void Executable_DefaultWorkingDirectory()
    {
        var root = TestAssetsManager.CreateTestDirectory().Path;
        var dir = Path.Combine(root, "dir");

        var launchSettingsPath = Path.Combine(dir, "launchSettings.json");
        var projectPath = Path.Combine(dir, "myproj.csproj");

        var model = new ExecutableLaunchProfile()
        {
            LaunchProfileName = "MyProfile",
            ExecutablePath = "executable",
            EnvironmentVariables = []
        };

        var runCommand = CreateRunCommand(projectPath);
        var command = runCommand.GetTargetCommand(model, projectFactory: null, cachedRunProperties: null, runPropertiesFromEvaluation: false, logger: null);

        Assert.AreEqual("executable", command.StartInfo.FileName);
        Assert.AreEqual(dir, command.StartInfo.WorkingDirectory);
        Assert.AreEqual("", command.StartInfo.Arguments);
    }

    [TestMethod]
    public void Executable_NoLaunchProfileArguments()
    {
        var root = TestAssetsManager.CreateTestDirectory().Path;
        var dir = Path.Combine(root, "dir");

        var launchSettingsPath = Path.Combine(dir, "launchSettings.json");
        var projectPath = Path.Combine(dir, "myproj.csproj");

        var model = new ExecutableLaunchProfile()
        {
            LaunchProfileName = "MyProfile",
            CommandLineArgs = "arg1 arg2",
            ExecutablePath = "executable",
            EnvironmentVariables = []
        };

        var runCommand = CreateRunCommand(projectPath, noLaunchProfileArguments: true);
        var command = runCommand.GetTargetCommand(model, projectFactory: null, cachedRunProperties: null, runPropertiesFromEvaluation: false, logger: null);

        Assert.AreEqual("", command.StartInfo.Arguments);
    }

    [TestMethod]
    public void Executable_ApplicationArguments()
    {
        var root = TestAssetsManager.CreateTestDirectory().Path;
        var dir = Path.Combine(root, "dir");

        var launchSettingsPath = Path.Combine(dir, "launchSettings.json");
        var projectPath = Path.Combine(dir, "myproj.csproj");

        var model = new ExecutableLaunchProfile()
        {
            LaunchProfileName = "MyProfile",
            CommandLineArgs = "arg1 arg2",
            ExecutablePath = "executable",
            EnvironmentVariables = []
        };

        var runCommand = CreateRunCommand(projectPath, applicationArgs: ["app 1", "app 2"]);
        var command = runCommand.GetTargetCommand(model, projectFactory: null, cachedRunProperties: null, runPropertiesFromEvaluation: false, logger: null);

        Assert.AreEqual("\"app 1\" \"app 2\"", command.StartInfo.Arguments);
    }

    [TestMethod]
    public void Executable_MSBuildPropertyExpansion()
    {
        var root = TestAssetsManager.CreateTestDirectory().Path;
        var projectPath = Path.Combine(root, "myproj.csproj");
        var launchSettingsDirectory = Path.Combine(root, "Properties");
        Directory.CreateDirectory(launchSettingsDirectory);
        File.WriteAllText(projectPath, """
            <Project>
              <PropertyGroup>
                <LaunchExecutable>executable</LaunchExecutable>
                <LaunchArgument>expanded-argument</LaunchArgument>
                <LaunchWorkingDirectory>working</LaunchWorkingDirectory>
                <LaunchEnvironment>expanded-environment</LaunchEnvironment>
              </PropertyGroup>
            </Project>
            """);
        File.WriteAllText(Path.Combine(launchSettingsDirectory, "launchSettings.json"), """
            {
              "profiles": {
                "MyProfile": {
                  "commandName": "Executable",
                  "executablePath": "$(LaunchExecutable)",
                  "commandLineArgs": "$(LaunchArgument)",
                  "workingDirectory": "$(LaunchWorkingDirectory)",
                  "environmentVariables": {
                    "VALUE": "$(LaunchEnvironment)"
                  }
                }
              }
            }
            """);

        var runCommand = CreateRunCommand(projectPath);
        var result = runCommand.ReadLaunchProfileSettings(
            projectFactory: null,
            expandExecutableProfile: true,
            out _);

        var model = Assert.IsExactInstanceOfType<ExecutableLaunchProfile>(result.Profile);
        Assert.AreEqual("executable", model.ExecutablePath);
        Assert.AreEqual("expanded-argument", model.CommandLineArgs);
        Assert.AreEqual(Path.Combine(launchSettingsDirectory, "working"), model.WorkingDirectory);
        Assert.AreEqual("expanded-environment", model.EnvironmentVariables["VALUE"]);
    }

    [TestMethod]
    public void Executable_MSBuildPropertyExpansion_UsesPostBuildEvaluation()
    {
        TestAsset testInstance = TestAssetsManager.CopyTestAsset("AppThatOutputsDotnetLaunchProfile")
            .WithSource();

        string launchSettingsPath = Path.Combine(testInstance.Path, "Properties", "launchSettings.json");
        File.WriteAllText(launchSettingsPath, """
            {
              "profiles": {
                "First": {
                  "commandName": "Executable",
                  "executablePath": "dotnet",
                  "commandLineArgs": "$(GeneratedArgument)"
                }
              }
            }
            """);
        string projectPath = Directory.GetFiles(testInstance.Path, "*.csproj").Single();
        string runJsonPath = Path.ChangeExtension(projectPath, ".run.json");
        File.WriteAllText(runJsonPath, "{}");
        File.WriteAllText(Path.Combine(testInstance.Path, "Directory.Build.targets"), """
            <Project>
              <Import Project="$(BaseIntermediateOutputPath)launch-profile.props"
                      Condition="Exists('$(BaseIntermediateOutputPath)launch-profile.props')" />
              <Target Name="GenerateLaunchProfileProperties" BeforeTargets="Build">
                <WriteLinesToFile
                  File="$(BaseIntermediateOutputPath)launch-profile.props"
                  Lines="&lt;Project&gt;&lt;PropertyGroup&gt;&lt;GeneratedArgument&gt;--version&lt;/GeneratedArgument&gt;&lt;/PropertyGroup&gt;&lt;/Project&gt;"
                  Overwrite="true" />
              </Target>
            </Project>
            """);

        CommandResult result = new DotnetCommand(Log, "run")
            .WithWorkingDirectory(testInstance.Path)
            .Execute();

        result.Should().Pass()
            .And.HaveStdOutContaining(SdkTestContext.Current.ToolsetUnderTest.SdkVersion);
        string usingLaunchSettingsMessage = string.Format(
            CliCommandStrings.UsingLaunchSettingsFromMessage,
            launchSettingsPath);
        string ignoredRunJsonWarning = string.Format(
            CliCommandStrings.RunCommandWarningRunJsonNotUsed,
            runJsonPath,
            launchSettingsPath);
        Assert.IsNotNull(result.StdErr);
        Assert.IsNotNull(result.StdOut);
        Assert.AreEqual(1, result.StdErr.Split(usingLaunchSettingsMessage, StringSplitOptions.None).Length - 1);
        Assert.AreEqual(1, result.StdOut.Split(ignoredRunJsonWarning, StringSplitOptions.None).Length - 1);
    }

    [TestMethod]
    [DataRow("cached-argument", "cached-argument \"app arg\"")]
    [DataRow(null, "\"app arg\"")]
    public void Project_CachedRunPropertiesApplicationArguments(string? cachedArguments, string expectedArguments)
    {
        string root = TestAssetsManager.CreateTestDirectory().Path;
        string projectPath = Path.Combine(root, "myproj.csproj");
        var runCommand = CreateRunCommand(projectPath, applicationArgs: ["app arg"]);
        var runProperties = new RunProperties(
            Command: "executable",
            Arguments: cachedArguments,
            WorkingDirectory: root,
            RuntimeIdentifier: string.Empty,
            DefaultAppHostRuntimeIdentifier: string.Empty,
            TargetFrameworkVersion: string.Empty);

        var command = runCommand.GetTargetCommand(
            launchSettings: null,
            projectFactory: null,
            cachedRunProperties: runProperties,
            runPropertiesFromEvaluation: false,
            logger: null);

        Assert.AreEqual(expectedArguments, command.StartInfo.Arguments);
    }

    [TestMethod]
    [DataRow(true, true)]
    [DataRow(false, false)]
    public void Project_CachedDotnetRunCommandUsesCurrentMuxerOnlyForSdkDefault(bool isSdkDefault, bool expectCurrentMuxer)
    {
        string root = TestAssetsManager.CreateTestDirectory().Path;
        var runCommand = CreateRunCommand(Path.Combine(root, "myproj.csproj"));

        var command = runCommand.GetTargetCommand(
            launchSettings: null,
            projectFactory: null,
            cachedRunProperties: CreateDotnetRunProperties("dotnet", isSdkDefault) with { WorkingDirectory = root },
            runPropertiesFromEvaluation: false,
            logger: null);

        Assert.AreEqual(expectCurrentMuxer ? new Muxer().MuxerPath : "dotnet", command.StartInfo.FileName);
        Assert.AreEqual("exec \"app.dll\"", command.StartInfo.Arguments);
    }

    [TestMethod]
    [DataRow("dotnet", true, true)]
    [DataRow("dotnet", false, false)]
    [DataRow("./dotnet", true, false)]
    [DataRow("custom-host", true, false)]
    [DataRow("", true, false)]
    public void RunProperties_WithCurrentMuxerReplacesOnlySdkDefaultBareDotnet(string command, bool isSdkDefault, bool expectReplaced)
    {
        string muxerPath = Path.Combine(TestAssetsManager.CreateTestDirectory().Path, "dotnet");
        string rootedCommand = Path.Combine(Path.GetTempPath(), "dotnet");

        Assert.AreEqual(expectReplaced ? muxerPath : command, CreateDotnetRunProperties(command, isSdkDefault).WithCurrentMuxer(() => muxerPath).Command);
        Assert.AreEqual(rootedCommand, CreateDotnetRunProperties(rootedCommand, isSdkDefault).WithCurrentMuxer(() => muxerPath).Command);
        Assert.AreEqual(command, CreateDotnetRunProperties(command, isSdkDefault).WithCurrentMuxer(() => null).Command);
    }

    private static RunProperties CreateDotnetRunProperties(string command, bool isSdkDefault)
        => new(command, "exec \"app.dll\"", null, string.Empty, string.Empty, string.Empty, isSdkDefault);

    [TestMethod]
    [DataRow("dotnet.exe")]
    [DataRow("DOTNET")]
    public void RunProperties_IsBareMuxerCommandMatchesWindowsHostNames(string command)
        => Assert.AreEqual(OperatingSystem.IsWindows(), RunProperties.IsBareMuxerCommand(command));
}
