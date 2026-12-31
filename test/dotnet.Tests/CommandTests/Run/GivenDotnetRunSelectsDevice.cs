// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Security;
using Microsoft.Build.Framework;
using Microsoft.Build.Logging.StructuredLogger;
using Microsoft.DotNet.Cli.Commands;
using StructuredLoggerTarget = Microsoft.Build.Logging.StructuredLogger.Target;

namespace Microsoft.DotNet.Cli.Run.Tests;

/// <summary>
/// Integration tests for device selection in dotnet run
/// </summary>
[TestClass]
public class GivenDotnetRunSelectsDevice : SdkTest
{
    public GivenDotnetRunSelectsDevice()
    {
    }

    /// <summary>
    /// Helper method to assert conditions about MSBuild target execution in a binlog file
    /// </summary>
    private static void AssertTargetInBinlog(string binlogPath, string targetName, Action<IEnumerable<StructuredLoggerTarget>> assertion)
    {
        var build = BinaryLog.ReadBuild(binlogPath);
        var targets = build.FindChildrenRecursive<StructuredLoggerTarget>(
            target => target.Name == targetName);
        
        assertion(targets);
    }

    private TestDirectory CreateRunTargetsProject(string identifier)
    {
        TestDirectory directory = TestAssetsManager.CreateTestDirectory(identifier: identifier);
        File.WriteAllText(Path.Combine(directory.Path, "App.csproj"), $"""
            <Project DefaultTargets="Build">
              <PropertyGroup>
                <TargetFramework>{ToolsetInfo.CurrentTargetFramework}</TargetFramework>
              </PropertyGroup>
              <Target Name="Restore" />
              <Target Name="ComputeAvailableDevices" Returns="@(Devices)">
                <WriteLinesToFile File="$(MSBuildProjectDirectory)/target-ran.txt" Lines="ran" />
                <ItemGroup>
                  <Devices Include="test-device" />
                </ItemGroup>
              </Target>
              <Target Name="Build" />
              <Target Name="DeployToDevice" />
              <Target Name="ComputeRunArguments">
                <PropertyGroup>
                  <RunCommand>{SecurityElement.Escape(SdkTestContext.Current.ToolsetUnderTest.DotNetHostPath)}</RunCommand>
                  <RunArguments>--version</RunArguments>
                  <RunWorkingDirectory>$(MSBuildProjectDirectory)</RunWorkingDirectory>
                </PropertyGroup>
              </Target>
            </Project>
            """);
        return directory;
    }

    [TestMethod]
    [DataRow("-mt", false)]    [DataRow("-mt:false", false)]
    [DataRow(null, false)]
    [DataRow("-mt", true)]
    public void ItPassesMultiThreadingToRunTargets(string? argument, bool noBuild)
    {
        TestDirectory directory = CreateRunTargetsProject(Guid.NewGuid().ToString());


        List<string> args = ["run", "--no-launch-profile", "-bl"];
        if (argument is not null)
        {
            args.Add(argument);
        }
        if (noBuild)
        {
            args.Add("--no-build");
        }

        new DotnetCommand(Log, args.ToArray())
            .WithWorkingDirectory(directory.Path)
            .WithEnvironmentVariable("DOTNET_CLI_UI_LANGUAGE", "en-US")
            .WithEnvironmentVariable("MSBUILDFORCEMULTITHREADED", "0")
            .WithEnvironmentVariable("MSBUILDENABLEMULTITHREADED", "0")
            .WithEnvironmentVariable("MSBUILDDISABLEFEATURESFROMVERSION", "")
            .WithEnvironmentVariable("MSBUILDUSESERVER", "0")
            .Execute()
            .Should().Pass();

        string[] expectedTargets = noBuild
            ? ["ComputeAvailableDevices", "DeployToDevice", "ComputeRunArguments"]
            : ["Restore", "ComputeAvailableDevices", "DeployToDevice", "ComputeRunArguments"];
        var events = BinaryLog.ReadRecords(Path.Combine(directory.Path, "msbuild-dotnet-run.binlog"))
            .Select(record => record.Args).ToArray();

        events.OfType<TargetStartedEventArgs>().Select(target => target.TargetName).Should().Contain(expectedTargets);
        events.OfType<BuildMessageEventArgs>().Count(message => message.Message?.StartsWith(
            "Multi-threaded strict mode is enabled.", StringComparison.Ordinal) == true)
            .Should().Be(argument == "-mt" ? expectedTargets.Length : 0);
    }

    [TestMethod]
    [CombinatorialData]
    public void ItValidatesMultiThreadingBeforeRunningTargets(bool noBuild, bool forceMultiThreaded)
    {
        TestDirectory directory = CreateRunTargetsProject($"{noBuild}-{forceMultiThreaded}");
        string markerPath = Path.Combine(directory.Path, "target-ran.txt");

        var result = new DotnetCommand(Log, ["run", "--no-launch-profile", "-mt:yes", .. noBuild ? new[] { "--no-build" } : Array.Empty<string>()])
            .WithWorkingDirectory(directory.Path)
            .WithEnvironmentVariable("DOTNET_CLI_UI_LANGUAGE", "en-US")
            .WithEnvironmentVariable("MSBUILDFORCEMULTITHREADED", forceMultiThreaded ? "1" : "0")
            .Execute();

        if (forceMultiThreaded)
        {
            result.Should().Pass();
        }
        else
        {
            result.Should().Fail()
                .And.HaveStdErrContaining("yes")
                .And.HaveStdErrContaining("-mt");
        }
        File.Exists(markerPath).Should().Be(forceMultiThreaded);
    }

    [TestMethod]
    public void ItPreservesMSBuildMultiThreadingValidation()
    {
        TestDirectory directory = TestAssetsManager.CreateTestDirectory();
        File.WriteAllText(Path.Combine(directory.Path, "App.proj"), """<Project><Target Name="Build" /></Project>""");

        new DotnetCommand(Log, "msbuild", "App.proj", "-mt:yes")
            .WithWorkingDirectory(directory.Path)
            .WithEnvironmentVariable("DOTNET_CLI_UI_LANGUAGE", "en-US")
            .WithEnvironmentVariable("MSBUILDFORCEMULTITHREADED", "0")
            .Execute()
            .Should().Fail().And.HaveStdOutContaining("MSB1072");
    }

    [TestMethod]
    public void ItStopsPreparationTaskHostsBeforeLaunchingTheApp()
    {
        TestDirectory directory = TestAssetsManager.CreateTestDirectory();
        string taskDirectory = Directory.CreateDirectory(Path.Combine(directory.Path, "Task")).FullName;
        string msbuildDirectory = SdkTestContext.Current.ToolsetUnderTest.SdkFolderUnderTest;
        File.WriteAllText(Path.Combine(taskDirectory, "Task.csproj"), $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>{ToolsetInfo.CurrentTargetFramework}</TargetFramework>
                <OutputType>Exe</OutputType>
                <UseAppHost>false</UseAppHost>
              </PropertyGroup>
              <ItemGroup>
                <Reference Include="Microsoft.Build.Framework">
                  <HintPath>{SecurityElement.Escape(Path.Combine(msbuildDirectory, "Microsoft.Build.Framework.dll"))}</HintPath>
                  <Private>false</Private>
                </Reference>
              </ItemGroup>
            </Project>
            """);
        File.WriteAllText(Path.Combine(taskDirectory, "Program.cs"), """
            using System;
            using System.Diagnostics;
            using Microsoft.Build.Framework;

            public sealed class RecordProcess : ITask
            {
                public IBuildEngine BuildEngine { get; set; }
                public ITaskHost HostObject { get; set; }
                [Output]
                public int ProcessId { get; set; }
                public bool Execute()
                {
                    ProcessId = Environment.ProcessId;
                    return true;
                }
            }

            public static class Program
            {
                public static int Main(string[] args)
                {
                    try
                    {
                        using var taskHost = Process.GetProcessById(int.Parse(args[0]));
                        return taskHost.WaitForExit(10000) ? 0 : 1;
                    }
                    catch (ArgumentException)
                    {
                        return 0;
                    }
                }
            }
            """);
        new DotnetCommand(Log, "build", "Task.csproj")
            .WithWorkingDirectory(taskDirectory)
            .Execute()
            .Should().Pass();

        string taskAssembly = Path.Combine(taskDirectory, "bin", "Debug", ToolsetInfo.CurrentTargetFramework, "Task.dll");
        File.WriteAllText(Path.Combine(directory.Path, "App.proj"), $"""
            <Project>
              <PropertyGroup>
                <TargetFramework>{ToolsetInfo.CurrentTargetFramework}</TargetFramework>
              </PropertyGroup>
              <UsingTask TaskName="RecordProcess" AssemblyFile="{SecurityElement.Escape(taskAssembly)}" />
              <Target Name="ComputeRunArguments">
                <RecordProcess>
                  <Output TaskParameter="ProcessId" PropertyName="TaskHostPid" />
                </RecordProcess>
                <Error Condition="'$(TaskHostPid)' == '$([System.Environment]::ProcessId)'"
                       Text="The task did not run in a separate task host." />
                <PropertyGroup>
                  <RunCommand>{SecurityElement.Escape(SdkTestContext.Current.ToolsetUnderTest.DotNetHostPath)}</RunCommand>
                  <RunArguments>exec &quot;{SecurityElement.Escape(taskAssembly)}&quot; $(TaskHostPid)</RunArguments>
                  <RunWorkingDirectory>$(MSBuildProjectDirectory)</RunWorkingDirectory>
                </PropertyGroup>
              </Target>
            </Project>
            """);

        new DotnetCommand(Log, "run", "--project", "App.proj", "--no-build", "--no-launch-profile", "-mt")
            .WithWorkingDirectory(directory.Path)
            .WithEnvironmentVariable("MSBUILDDISABLENODEREUSE", "0")
            .WithEnvironmentVariable("MSBUILDENABLEALLPROPERTYFUNCTIONS", "1")
            .WithEnvironmentVariable("MSBUILDFORCEMULTITHREADED", "0")
            .WithEnvironmentVariable("MSBUILDENABLEMULTITHREADED", "0")
            .Execute()
            .Should().Pass();
    }

    [TestMethod]
    public void ItFailsInNonInteractiveMode_WhenMultipleDevicesAvailableAndNoneSpecified()
    {
        var testInstance = TestAssetsManager.CopyTestAsset("DotnetRunDevices")
            .WithSource();

        var result = new DotnetCommand(Log, "run")
            .WithWorkingDirectory(testInstance.Path)
            .WithEnvironmentVariable("DOTNET_CLI_UI_LANGUAGE", "en-US")
            .Execute("--framework", ToolsetInfo.CurrentTargetFramework, "--no-interactive");

        result.Should().Fail()
            .And.HaveStdErrContaining(string.Format(CliCommandStrings.RunCommandExceptionUnableToRunSpecifyDevice, "--device"));
    }

    [TestMethod]
    public void ItListsDevicesForSpecifiedFramework()
    {
        var testInstance = TestAssetsManager.CopyTestAsset("DotnetRunDevices")
            .WithSource();

        var result = new DotnetCommand(Log, "run")
            .WithWorkingDirectory(testInstance.Path)
            .Execute("--framework", ToolsetInfo.CurrentTargetFramework, "--list-devices");

        result.Should().Pass()
            .And.HaveStdOutContaining("test-device-1")
            .And.HaveStdOutContaining("test-device-2")
            .And.HaveStdOutContaining("Emulator");
    }

    [TestMethod]
    [DataRow("test-device-1")]
    [DataRow("test-device-2")]
    public void ItRunsDifferentDevicesInMultiTargetedApp(string deviceId)
    {
        var testInstance = TestAssetsManager.CopyTestAsset("DotnetRunDevices")
            .WithSource();

        new DotnetCommand(Log, "run")
            .WithWorkingDirectory(testInstance.Path)
            .Execute("--framework", ToolsetInfo.CurrentTargetFramework, "--device", deviceId)
            .Should().Pass()
            .And.HaveStdOutContaining($"Device: {deviceId}");
    }

    [TestMethod]
    public void ItShowsErrorMessageWithAvailableDevices_InNonInteractiveMode()
    {
        var testInstance = TestAssetsManager.CopyTestAsset("DotnetRunDevices")
            .WithSource();

        var result = new DotnetCommand(Log, "run")
            .WithWorkingDirectory(testInstance.Path)
            .WithEnvironmentVariable("DOTNET_CLI_UI_LANGUAGE", "en-US")
            .Execute("--framework", ToolsetInfo.CurrentTargetFramework, "--no-interactive");

        result.Should().Fail()
            .And.HaveStdErrContaining(string.Format(CliCommandStrings.RunCommandExceptionUnableToRunSpecifyDevice, "--device"))
            .And.HaveStdErrContaining("test-device-1")
            .And.HaveStdErrContaining("test-device-2");
    }

    [TestMethod]
    public void ItDoesNotPromptForDeviceWhenComputeAvailableDevicesTargetDoesNotExist()
    {
        var testInstance = TestAssetsManager.CopyTestAsset(
                "NETFrameworkReferenceNETStandard20",
                testAssetSubdirectory: TestAssetSubdirectories.DesktopTestProjects)
            .WithSource();

        string projectDirectory = Path.Combine(testInstance.Path, "MultiTFMTestApp");

        // This project doesn't have ComputeAvailableDevices target, so it should just run
        new DotnetCommand(Log, "run")
            .WithWorkingDirectory(projectDirectory)
            .Execute("--framework", ToolsetInfo.CurrentTargetFramework)
            .Should().Pass()
            .And.HaveStdOutContaining("This string came from the test library!");
    }

    [TestMethod]
    [DataRow("auto", false, false)]
    [DataRow("explicit", false, false)]
    [DataRow("explicit-without-framework", false, false)]
    [DataRow("list", false, false)]
    [DataRow("auto", true, true)]
    [DataRow("explicit", true, true)]
    [DataRow("auto", false, true)]
    [DataRow("explicit", false, true)]
    public void ItLoadsDeviceTargetsFromPackageAfterRestore(string mode, bool restoreFirst, bool noRestore)
    {
        TestDirectory directory = TestAssetsManager.CreateTestDirectory(identifier: $"{mode}-{restoreFirst}-{noRestore}");
        string packageDirectory = Directory.CreateDirectory(Path.Combine(directory.Path, "package")).FullName;
        string feed = Directory.CreateDirectory(Path.Combine(directory.Path, "feed")).FullName;
        string appDirectory = Directory.CreateDirectory(Path.Combine(directory.Path, "app")).FullName;
        string nuspecPath = Path.Combine(packageDirectory, "DeviceTargets.nuspec");
        File.WriteAllText(nuspecPath, """
            <package>
              <metadata>
                <id>DeviceTargets</id>
                <version>1.0.0</version>
                <authors>Test</authors>
                <description>Device targets imported by NuGet restore.</description>
              </metadata>
              <files>
                <file src="DeviceTargets.targets" target="buildTransitive" />
              </files>
            </package>
            """);
        File.WriteAllText(Path.Combine(packageDirectory, "DeviceTargets.targets"), """
            <Project>
              <Target Name="ComputeAvailableDevices" Returns="@(Devices)">
                <ItemGroup>
                  <Devices Include="package-device" />
                </ItemGroup>
                <WriteLinesToFile File="$(MSBuildProjectDirectory)/discovered.txt" Lines="discovered" Overwrite="true" />
              </Target>
              <Target Name="DeployToDevice">
                <Error Condition="'$(Device)' != 'package-device'" Text="Device was not selected." />
                <WriteLinesToFile File="$(MSBuildProjectDirectory)/deployed.txt" Lines="$(Device)" Overwrite="true" />
              </Target>
            </Project>
            """);
        new DotnetPackCommand(Log)
            .WithWorkingDirectory(packageDirectory)
            .Execute(nuspecPath, "--output", feed)
            .Should().Pass();

        File.WriteAllText(Path.Combine(appDirectory, "App.csproj"), $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <OutputType>Exe</OutputType>
                <TargetFramework>{ToolsetInfo.CurrentTargetFramework}</TargetFramework>
                <RestoreSources>$(MSBuildProjectDirectory)/../feed</RestoreSources>
                <RestorePackagesPath>$(MSBuildProjectDirectory)/../packages</RestorePackagesPath>
                <NuGetAudit>false</NuGetAudit>
                <BuildWithNetFrameworkHostedCompiler>false</BuildWithNetFrameworkHostedCompiler>
              </PropertyGroup>
              <ItemGroup>
                <PackageReference Include="DeviceTargets" Version="1.0.0" />
              </ItemGroup>
            </Project>
            """);
        File.WriteAllText(Path.Combine(appDirectory, "Program.cs"), """System.Console.WriteLine("App ran.");""");

        string assets = Path.Combine(appDirectory, "obj", "project.assets.json");
        string discovered = Path.Combine(appDirectory, "discovered.txt");
        string deployed = Path.Combine(appDirectory, "deployed.txt");
        if (restoreFirst)
        {
            new DotnetCommand(Log, "restore").WithWorkingDirectory(appDirectory).Execute().Should().Pass();
        }
        File.Exists(assets).Should().Be(restoreFirst);

        List<string> args = ["run", "--no-launch-profile", "--no-interactive"];
        bool explicitDevice = mode.StartsWith("explicit", StringComparison.Ordinal);
        if (explicitDevice)
        {
            args.AddRange(["--device", "package-device"]);
            if (mode == "explicit")
            {
                args.AddRange(["--framework", ToolsetInfo.CurrentTargetFramework]);
            }
        }
        if (mode == "list")
        {
            args.Add("--list-devices");
        }
        if (noRestore)
        {
            args.Add("--no-restore");
        }

        var result = new DotnetCommand(Log, args.ToArray()).WithWorkingDirectory(appDirectory).Execute();
        if (noRestore && !restoreFirst)
        {
            result.Should().Fail();
            File.Exists(assets).Should().BeFalse();
            File.Exists(discovered).Should().BeFalse();
            File.Exists(deployed).Should().BeFalse();
            return;
        }

        File.Exists(assets).Should().BeTrue();
        File.Exists(discovered).Should().Be(!explicitDevice);
        if (mode == "list")
        {
            result.Should().Pass().And.HaveStdOutContaining("package-device");
            File.Exists(deployed).Should().BeFalse();
            return;
        }
        result.Should().Pass().And.HaveStdOutContaining("App ran.");
        File.ReadAllText(deployed).Trim().Should().Be("package-device");
    }

    [TestMethod]
    public void ItTreatsEmptyDeviceSpecificationAsNotSpecified()
    {
        var testInstance = TestAssetsManager.CopyTestAsset("DotnetRunDevices")
            .WithSource();

        var result = new DotnetCommand(Log, "run")
            .WithWorkingDirectory(testInstance.Path)
            .WithEnvironmentVariable("DOTNET_CLI_UI_LANGUAGE", "en-US")
            .Execute("--framework", ToolsetInfo.CurrentTargetFramework, "-p:Device=", "--no-interactive");

        result.Should().Fail()
            .And.HaveStdErrContaining(string.Format(CliCommandStrings.RunCommandExceptionUnableToRunSpecifyDevice, "--device"));
    }

    [TestMethod]
    public void ItWorksWithDevicePropertySyntax()
    {
        var testInstance = TestAssetsManager.CopyTestAsset("DotnetRunDevices")
            .WithSource();

        string deviceId = "test-device-1";
        new DotnetCommand(Log, "run")
            .WithWorkingDirectory(testInstance.Path)
            .Execute("--framework", ToolsetInfo.CurrentTargetFramework, $"-p:Device={deviceId}")
            .Should().Pass()
            .And.HaveStdOutContaining($"Device: {deviceId}");
    }

    [TestMethod]
    public void ItWorksWithDeviceWithoutRuntimeIdentifier()
    {
        var testInstance = TestAssetsManager.CopyTestAsset("DotnetRunDevices")
            .WithSource();

        string deviceId = "test-device-2";
        new DotnetCommand(Log, "run")
            .WithWorkingDirectory(testInstance.Path)
            .Execute("--framework", ToolsetInfo.CurrentTargetFramework, "--device", deviceId)
            .Should().Pass()
            .And.HaveStdOutContaining($"Device: {deviceId}")
            .And.HaveStdOutContaining("RuntimeIdentifier:");
    }

    [TestMethod]
    [DataRow(true)]  // interactive
    [DataRow(false)] // non-interactive
    public void ItAutoSelectsSingleDeviceWithoutPrompting(bool interactive)
    {
        var testInstance = TestAssetsManager.CopyTestAsset("DotnetRunDevices")
            .WithSource();

        string binlogPath = Path.Combine(testInstance.Path, "msbuild-dotnet-run.binlog");

        var command = new DotnetCommand(Log, "run")
            .WithWorkingDirectory(testInstance.Path);

        var args = new List<string> { "--framework", ToolsetInfo.CurrentTargetFramework, "-p:SingleDevice=true", "-bl" };
        if (!interactive)
        {
            args.Add("--no-interactive");
        }

        var result = command.Execute(args.ToArray());

        // Should auto-select the single device and run successfully
        result.Should().Pass()
            .And.HaveStdOutContaining("Device: single-device")
            .And.HaveStdOutContaining($"RuntimeIdentifier: {RuntimeInformation.RuntimeIdentifier}");

        // Verify the binlog file was created and the ComputeAvailableDevices target ran
        File.Exists(binlogPath).Should().BeTrue("the binlog file should be created");
        AssertTargetInBinlog(binlogPath, "ComputeAvailableDevices", 
            targets => targets.Should().NotBeEmpty("ComputeAvailableDevices target should run to discover available devices"));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ItPreservesLiteralDeviceIds(bool explicitDevice)
    {
        const string DeviceId = "\"device (" + TestConstants.GB18030 + ")\";InjectedProperty=true,OtherProperty=value%3B";
        const string EscapedDeviceId = "%22device %28" + TestConstants.GB18030 + "%29%22%3bInjectedProperty=true%2COtherProperty=value%253B";

        var testInstance = TestAssetsManager.CopyTestAsset("DotnetRunDevices", identifier: explicitDevice.ToString())
            .WithSource();
        string projectPath = Path.Combine(testInstance.Path, "DotnetRunDevices.csproj");
        string projectContents = File.ReadAllText(projectPath).Replace(
            "</Project>",
            $"""
              <Target Name="ComputeAvailableDevices" Returns="@(Devices)">
                <ItemGroup>
                  <Devices Include="{EscapedDeviceId}" />
                </ItemGroup>
              </Target>
              <Target Name="GenerateDeviceInfo" />
            </Project>
            """);

        foreach (string target in new[] { "CoreCompile", "DeployToDevice", "ComputeRunArguments" })
        {
            projectContents = projectContents.Replace(
                "</Project>",
                $"""
                  <Target Name="_ValidateDeviceFor{target}" BeforeTargets="{target}">
                    <Error Condition="'$(InjectedProperty)' != '' Or '$(Device)' != '{EscapedDeviceId}'"
                           Text="Device ID was not preserved as a literal property value." />
                  </Target>
                </Project>
                """);
        }

        File.WriteAllText(projectPath, projectContents);
        File.WriteAllText(Path.Combine(testInstance.Path, "Program.cs"), """System.Console.WriteLine("Device escaping validated.");""");

        var args = new List<string> { "--framework", ToolsetInfo.CurrentTargetFramework, "--no-interactive", "-bl" };
        if (explicitDevice)
        {
            args.AddRange(["--device", DeviceId]);
        }

        new DotnetCommand(Log, "run")
            .WithWorkingDirectory(testInstance.Path)
            .Execute(args.ToArray())
            .Should().Pass()
            .And.HaveStdOutContaining("Device escaping validated.");

        AssertTargetInBinlog(Path.Combine(testInstance.Path, "msbuild.binlog"), "_ValidateDeviceForCoreCompile",
            targets => targets.Should().ContainSingle());
        foreach (string target in new[] { "DeployToDevice", "ComputeRunArguments" })
        {
            AssertTargetInBinlog(Path.Combine(testInstance.Path, "msbuild-dotnet-run.binlog"), $"_ValidateDeviceFor{target}",
                targets => targets.Should().ContainSingle());
        }
    }

    [TestMethod]
    public void ItCreatesBinlogWhenRequestedForDeviceSelection()
    {
        var testInstance = TestAssetsManager.CopyTestAsset("DotnetRunDevices")
            .WithSource();

        // When /bl:device-list.binlog is specified, the verb "dotnet-run" is appended
        string binlogPath = Path.Combine(testInstance.Path, "device-list-dotnet-run.binlog");

        var result = new DotnetCommand(Log, "run")
            .WithWorkingDirectory(testInstance.Path)
            .Execute("--framework", ToolsetInfo.CurrentTargetFramework, "--list-devices", "/bl:device-list.binlog");

        result.Should().Pass()
            .And.HaveStdOutContaining("test-device-1");

        // Verify the binlog file was created with the unified logger and the ComputeAvailableDevices target ran
        File.Exists(binlogPath).Should().BeTrue("the binlog file should be created when /bl: argument is provided");
        AssertTargetInBinlog(binlogPath, "ComputeAvailableDevices", 
            targets => targets.Should().NotBeEmpty("ComputeAvailableDevices target should have been executed"));
    }

    [TestMethod]
    public void ItFailsWhenNoDevicesAreAvailable()
    {
        var testInstance = TestAssetsManager.CopyTestAsset("DotnetRunDevices")
            .WithSource();

        var result = new DotnetCommand(Log, "run")
            .WithWorkingDirectory(testInstance.Path)
            .WithEnvironmentVariable("DOTNET_CLI_UI_LANGUAGE", "en-US")
            .Execute("--framework", ToolsetInfo.CurrentTargetFramework, "-p:NoDevices=true", "--no-interactive");

        result.Should().Fail()
            .And.HaveStdErrContaining(CliCommandStrings.RunCommandNoDevicesAvailable);
    }

    [TestMethod]
    [DataRow("--device")]
    [DataRow("-p:Device=")]
    public void ItDoesNotRunComputeAvailableDevicesWhenDeviceIsPreSpecified(string deviceArgPrefix)
    {
        string deviceId = "test-device-2";
        var testInstance = TestAssetsManager.CopyTestAsset("DotnetRunDevices")
            .WithSource();

        string binlogPath = Path.Combine(testInstance.Path, "msbuild-dotnet-run.binlog");

        var args = new List<string> { "--framework", ToolsetInfo.CurrentTargetFramework };
        if (deviceArgPrefix == "--device")
        {
            args.Add("--device");
            args.Add(deviceId);
        }
        else
        {
            args.Add($"{deviceArgPrefix}{deviceId}");
        }
        args.Add("-bl");

        var result = new DotnetCommand(Log, "run")
            .WithWorkingDirectory(testInstance.Path)
            .Execute(args.ToArray());

        // Should run successfully
        result.Should().Pass()
            .And.HaveStdOutContaining($"Device: {deviceId}");

        // Verify the binlog file was created and the ComputeAvailableDevices target did not run
        File.Exists(binlogPath).Should().BeTrue("the binlog file should be created");
        AssertTargetInBinlog(binlogPath, "ComputeAvailableDevices", 
            targets => targets.Should().BeEmpty("ComputeAvailableDevices target should not have been executed when device is pre-specified"));
    }

    [TestMethod]
    public void ItPromptsForTargetFrameworkEvenWhenDeviceIsSpecified()
    {
        var testInstance = TestAssetsManager.CopyTestAsset("DotnetRunDevices")
            .WithSource();

        string deviceId = "test-device-1";

        // Don't specify --framework, only specify --device
        // This should fail in non-interactive mode because framework selection is still needed
        var result = new DotnetCommand(Log, "run")
            .WithWorkingDirectory(testInstance.Path)
            .WithEnvironmentVariable("DOTNET_CLI_UI_LANGUAGE", "en-US")
            .Execute("--device", deviceId, "--no-interactive");

        // Should fail with framework selection error, not device selection error
        result.Should().Fail()
            .And.HaveStdErrContaining("Your project targets multiple frameworks. Specify which framework to run using '--framework'");
    }

    [TestMethod]
    public void ItCallsDeployToDeviceTargetWhenDeviceIsSpecified()
    {
        var testInstance = TestAssetsManager.CopyTestAsset("DotnetRunDevices")
            .WithSource();

        string deviceId = "test-device-1";
        string binlogPath = Path.Combine(testInstance.Path, "msbuild-dotnet-run.binlog");

        var result = new DotnetCommand(Log, "run")
            .WithWorkingDirectory(testInstance.Path)
            .Execute("--framework", ToolsetInfo.CurrentTargetFramework, "--device", deviceId, "-bl");

        // Should run successfully
        result.Should().Pass()
            .And.HaveStdOutContaining($"Device: {deviceId}");

        // Verify the binlog file was created and the DeployToDevice target ran with the correct Device property
        File.Exists(binlogPath).Should().BeTrue("the binlog file should be created");
        AssertTargetInBinlog(binlogPath, "DeployToDevice",
            targets =>
            {
                targets.Should().NotBeEmpty("DeployToDevice target should have been executed");
                var messages = targets.First().FindChildrenRecursive<Message>();
                var deployMessage = messages.FirstOrDefault(m => m.Text.Contains("DeployToDevice: Deployed to device"));
                deployMessage.Should().NotBeNull("the DeployToDevice target should have logged the device");
                deployMessage.Text.Should().Contain(deviceId, "the Device property should be passed to DeployToDevice");
            });
    }

    [TestMethod]
    public void ItCallsDeployToDeviceTargetEvenWithNoBuild()
    {
        var testInstance = TestAssetsManager.CopyTestAsset("DotnetRunDevices")
            .WithSource();

        string deviceId = "test-device-1";
        string binlogPath = Path.Combine(testInstance.Path, "msbuild-dotnet-run.binlog");

        // First build the project with the device so DeviceInfo gets generated
        // Note: dotnet build doesn't support --device flag, use -p:Device= instead
        new DotnetCommand(Log, "build")
            .WithWorkingDirectory(testInstance.Path)
            .Execute("--framework", ToolsetInfo.CurrentTargetFramework, $"-p:Device={deviceId}")
            .Should().Pass();

        // Now run with --no-build
        var result = new DotnetCommand(Log, "run")
            .WithWorkingDirectory(testInstance.Path)
            .Execute("--framework", ToolsetInfo.CurrentTargetFramework, "--device", deviceId, "--no-build", "-bl");

        // Should run successfully
        result.Should().Pass()
            .And.HaveStdOutContaining($"Device: {deviceId}");

        // Verify the binlog file was created and the DeployToDevice target ran
        File.Exists(binlogPath).Should().BeTrue("the binlog file should be created");
        AssertTargetInBinlog(binlogPath, "DeployToDevice",
            targets => targets.Should().NotBeEmpty("DeployToDevice target should have been executed even with --no-build"));
    }

    [TestMethod]
    public void ItCallsDeployToDeviceTargetWhenDeviceIsAutoSelected()
    {
        var testInstance = TestAssetsManager.CopyTestAsset("DotnetRunDevices")
            .WithSource();

        string binlogPath = Path.Combine(testInstance.Path, "msbuild-dotnet-run.binlog");

        // Run with auto-selection of single device
        var result = new DotnetCommand(Log, "run")
            .WithWorkingDirectory(testInstance.Path)
            .Execute("--framework", ToolsetInfo.CurrentTargetFramework, "-p:SingleDevice=true", "-bl");

        // Should run successfully
        result.Should().Pass()
            .And.HaveStdOutContaining("Device: single-device");

        // Verify the binlog file was created
        File.Exists(binlogPath).Should().BeTrue("the binlog file should be created");

        // DeployToDevice target should have been called with the correct Device and RuntimeIdentifier
        AssertTargetInBinlog(binlogPath, "DeployToDevice",
            targets =>
            {
                targets.Should().NotBeEmpty("DeployToDevice target should have been executed when a device is selected");
                var messages = targets.First().FindChildrenRecursive<Message>();
                var deployMessage = messages.FirstOrDefault(m => m.Text.Contains("DeployToDevice: Deployed to device"));
                deployMessage.Should().NotBeNull("the DeployToDevice target should have logged the device");
                deployMessage.Text.Should().Contain("single-device", "the auto-selected Device should be passed to DeployToDevice");
                // The single-device has RuntimeIdentifier="$(NETCoreSdkRuntimeIdentifier)" which resolves to the current SDK RID
                deployMessage.Text.Should().Contain(RuntimeInformation.RuntimeIdentifier, "the RuntimeIdentifier from the device should be passed to DeployToDevice");
            });
    }

    [TestMethod]
    public void ItSetsDotnetHostPathForDirectDeviceTargets()
    {
        var testInstance = TestAssetsManager.CopyTestAsset("DotnetRunDevices", identifier: "DotnetHostPath")
            .WithSource();

        var command = new DotnetCommand(Log, "run")
            .WithWorkingDirectory(testInstance.Path);
        command.EnvironmentToRemove.Add("DOTNET_HOST_PATH");

        command.Execute(
            "--framework",
            ToolsetInfo.CurrentTargetFramework,
            "-p:SingleDevice=true")
            .Should().Pass();
    }

    [TestMethod]
    public void ItPassesRuntimeIdentifierToDeployToDeviceTarget()
    {
        var testInstance = TestAssetsManager.CopyTestAsset("DotnetRunDevices")
            .WithSource();

        string deviceId = "test-device-1";
        string rid = RuntimeInformation.RuntimeIdentifier;

        var result = new DotnetCommand(Log, "run")
            .WithWorkingDirectory(testInstance.Path)
            .Execute("--framework", ToolsetInfo.CurrentTargetFramework, "--device", deviceId, "--runtime", rid);

        // Should run successfully and show the RuntimeIdentifier in the app output
        result.Should().Pass()
            .And.HaveStdOutContaining($"Device: {deviceId}")
            .And.HaveStdOutContaining($"RuntimeIdentifier: {rid}");
    }

    [TestMethod]
    public void ItPassesEnvironmentVariablesToTargets()
    {
        var testInstance = TestAssetsManager.CopyTestAsset("DotnetRunDevices", identifier: "EnvVarTargets")
            .WithSource();

        string deviceId = "test-device-1";
        string buildBinlogPath = Path.Combine(testInstance.Path, "msbuild.binlog");
        string runBinlogPath = Path.Combine(testInstance.Path, "msbuild-dotnet-run.binlog");

        var result = new DotnetCommand(Log, "run")
            .WithWorkingDirectory(testInstance.Path)
            .Execute("--framework", ToolsetInfo.CurrentTargetFramework, "--device", deviceId, 
                     "-e", "FOO=BAR", "-e", "ANOTHER=VALUE",
                     "-bl");

        result.Should().Pass();

        // Verify the binlog files were created
        File.Exists(buildBinlogPath).Should().BeTrue("the build binlog file should be created");
        File.Exists(runBinlogPath).Should().BeTrue("the run binlog file should be created");

        // Verify environment variables were passed to Build target (out-of-process build)
        AssertTargetInBinlog(buildBinlogPath, "_LogRuntimeEnvironmentVariableDuringBuild",
            targets => 
            {
                targets.Should().NotBeEmpty("_LogRuntimeEnvironmentVariableDuringBuild target should have executed");
                var messages = targets.First().FindChildrenRecursive<Message>();
                var envVarMessage = messages.FirstOrDefault(m => m.Text?.Contains("Build: RuntimeEnvironmentVariable=") == true);
                envVarMessage.Should().NotBeNull("the Build target should have logged the environment variables");
                envVarMessage.Text.Should().Contain("FOO=BAR").And.Contain("ANOTHER=VALUE");
            });

        // Verify environment variables were passed to ComputeRunArguments target (in-process)
        AssertTargetInBinlog(runBinlogPath, "_LogRuntimeEnvironmentVariableDuringComputeRunArguments",
            targets => 
            {
                targets.Should().NotBeEmpty("_LogRuntimeEnvironmentVariableDuringComputeRunArguments target should have executed");
                var messages = targets.First().FindChildrenRecursive<Message>();
                var envVarMessage = messages.FirstOrDefault(m => m.Text?.Contains("ComputeRunArguments: RuntimeEnvironmentVariable=") == true);
                envVarMessage.Should().NotBeNull("the ComputeRunArguments target should have logged the environment variables");
                envVarMessage.Text.Should().Contain("FOO=BAR").And.Contain("ANOTHER=VALUE");
            });

        // Verify environment variables were passed to DeployToDevice target (in-process)
        AssertTargetInBinlog(runBinlogPath, "DeployToDevice",
            targets => 
            {
                targets.Should().NotBeEmpty("DeployToDevice target should have executed");
                var messages = targets.First().FindChildrenRecursive<Message>();
                var envVarMessage = messages.FirstOrDefault(m => m.Text?.Contains("DeployToDevice: RuntimeEnvironmentVariable=") == true);
                envVarMessage.Should().NotBeNull("the DeployToDevice target should have logged the environment variables");
                envVarMessage.Text.Should().Contain("FOO=BAR").And.Contain("ANOTHER=VALUE");
            });

        // Verify the props file was created in the correct IntermediateOutputPath location
        string tempPropsFile = Path.Combine(testInstance.Path, "obj", "Debug", ToolsetInfo.CurrentTargetFramework, "dotnet-run-env.props");
        var build = BinaryLog.ReadBuild(buildBinlogPath);
        var propsFile = build.SourceFiles?.FirstOrDefault(f => f.FullPath.EndsWith("dotnet-run-env.props", StringComparison.OrdinalIgnoreCase));
        propsFile.Should().NotBeNull("dotnet-run-env.props should be embedded in the binlog");
        propsFile.FullPath.Should().Be(tempPropsFile, "the props file should be in the IntermediateOutputPath");
        File.Exists(tempPropsFile).Should().BeFalse("the temporary props file should be deleted after build");
    }

    [TestMethod]
    public void ItDoesNotPassEnvironmentVariablesToTargetsWithoutOptIn()
    {
        var testInstance = TestAssetsManager.CopyTestAsset("DotnetRunDevices", identifier: "EnvVarNoOptIn")
            .WithSource();

        string deviceId = "test-device-1";
        string buildBinlogPath = Path.Combine(testInstance.Path, "msbuild.binlog");
        string runBinlogPath = Path.Combine(testInstance.Path, "msbuild-dotnet-run.binlog");

        // Run with EnableRuntimeEnvironmentVariableSupport=false to opt out of the capability
        var result = new DotnetCommand(Log, "run")
            .WithWorkingDirectory(testInstance.Path)
            .Execute("--framework", ToolsetInfo.CurrentTargetFramework, "--device", deviceId,
                     "-e", "FOO=BAR", "-e", "ANOTHER=VALUE",
                     "-p:EnableRuntimeEnvironmentVariableSupport=false",
                     "-bl");

        result.Should().Pass();

        // Verify the binlog files were created
        File.Exists(buildBinlogPath).Should().BeTrue("the build binlog file should be created");
        File.Exists(runBinlogPath).Should().BeTrue("the run binlog file should be created");

        // Verify _LogRuntimeEnvironmentVariableDuringBuild target did NOT execute (condition failed due to no items)
        AssertTargetInBinlog(buildBinlogPath, "_LogRuntimeEnvironmentVariableDuringBuild",
            targets =>
            {
                // The target should either not execute, or execute with no environment variable message
                if (targets.Any())
                {
                    var messages = targets.First().FindChildrenRecursive<Message>();
                    var envVarMessage = messages.FirstOrDefault(m => m.Text?.Contains("Build: RuntimeEnvironmentVariable=") == true);
                    envVarMessage.Should().BeNull("the Build target should NOT have logged the environment variables when not opted in");
                }
            });

        // Verify _LogRuntimeEnvironmentVariableDuringComputeRunArguments target did NOT log env vars
        AssertTargetInBinlog(runBinlogPath, "_LogRuntimeEnvironmentVariableDuringComputeRunArguments",
            targets =>
            {
                if (targets.Any())
                {
                    var messages = targets.First().FindChildrenRecursive<Message>();
                    var envVarMessage = messages.FirstOrDefault(m => m.Text?.Contains("ComputeRunArguments: RuntimeEnvironmentVariable=") == true);
                    envVarMessage.Should().BeNull("the ComputeRunArguments target should NOT have logged the environment variables when not opted in");
                }
            });

        // Verify DeployToDevice target did NOT log actual env var values
        AssertTargetInBinlog(runBinlogPath, "DeployToDevice",
            targets =>
            {
                targets.Should().NotBeEmpty("DeployToDevice target should have executed");
                var messages = targets.First().FindChildrenRecursive<Message>();
                // The message may appear (target has no condition) but should NOT contain actual env var values
                var envVarMessage = messages.FirstOrDefault(m => m.Text?.Contains("FOO=BAR") == true || m.Text?.Contains("ANOTHER=VALUE") == true);
                envVarMessage.Should().BeNull("the DeployToDevice target should NOT have logged the actual environment variable values when not opted in");
            });

        // Verify no props file was created (since opt-in is false)
        var build = BinaryLog.ReadBuild(buildBinlogPath);
        var propsFile = build.SourceFiles?.FirstOrDefault(f => f.FullPath.EndsWith("dotnet-run-env.props", StringComparison.OrdinalIgnoreCase));
        propsFile.Should().BeNull("dotnet-run-env.props should NOT be created when not opted in");
    }

    [TestMethod]
    public void ItHonorsRuntimeEnvironmentVariableChangesFromTargetsWhenRunningApp()
    {
        var testInstance = TestAssetsManager.CopyTestAsset("DotnetRunDevices", identifier: "EnvVarRunHonored")
            .WithSource();

        string deviceId = "test-device-1";

        // A target (_ModifyRuntimeEnvironmentVariable) changes RUNE_FOO and injects RUNE_INJECTED
        // before ComputeRunArguments. The launched app should observe those changes.
        var result = new DotnetCommand(Log, "run")
            .WithWorkingDirectory(testInstance.Path)
            .Execute("--framework", ToolsetInfo.CurrentTargetFramework, "--device", deviceId,
                     "-e", "RUNE_FOO=original",
                     "-p:ModifyRuntimeEnvironmentVariable=true");

        result.Should().Pass()
            // The value changed by the target wins over the original -e value.
            .And.HaveStdOutContaining("EnvVar: RUNE_FOO=modified-by-target")
            // A variable added by the target is passed to the app.
            .And.HaveStdOutContaining("EnvVar: RUNE_INJECTED=injected-by-target");

        result.Should().NotHaveStdOutContaining("EnvVar: RUNE_FOO=original");
    }
}
