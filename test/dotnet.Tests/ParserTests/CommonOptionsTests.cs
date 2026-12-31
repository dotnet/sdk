// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.CommandLine;
using Microsoft.DotNet.Cli;
using Microsoft.DotNet.Cli.CommandLine;
using Microsoft.DotNet.Cli.Commands.Restore;
using Microsoft.DotNet.Cli.Commands.Run;
using Microsoft.DotNet.Cli.Commands.Test;
using Microsoft.DotNet.Cli.MSBuild.Tests;
using Microsoft.DotNet.Cli.Utils;
using BuildCommand = Microsoft.DotNet.Cli.Commands.Build.BuildCommand;
using PackCommand = Microsoft.DotNet.Cli.Commands.Pack.PackCommand;
using PublishCommand = Microsoft.DotNet.Cli.Commands.Publish.PublishCommand;

namespace Microsoft.DotNet.Tests.ParserTests;

[TestClass]
public class CommonOptionsTests : SdkTest
{
    [TestMethod]
    [DoNotParallelize] // Child dotnet processes in other classes inherit Configuration without acquiring an environment lock.
    public void ConfigurationDefaultsToEnvironmentVariable()
    {
        string? originalConfiguration = Environment.GetEnvironmentVariable("Configuration");

        try
        {
            Environment.SetEnvironmentVariable("Configuration", "EnvironmentConfiguration");
            var command = new RootCommand();
            var option = CommonOptions.CreateConfigurationOption("Configuration");
            command.Options.Add(option);

            var result = command.Parse([]);

            result.GetValue(option).Should().Be("EnvironmentConfiguration");
            result.OptionValuesToBeForwarded(command).Should().ContainSingle()
                .Which.Should().Be("--property:Configuration=EnvironmentConfiguration");
        }
        finally
        {
            Environment.SetEnvironmentVariable("Configuration", originalConfiguration);
        }
    }

    [TestMethod]
    [DoNotParallelize] // Child dotnet processes in other classes inherit Configuration without acquiring an environment lock.
    public void ExplicitConfigurationOverridesEnvironmentVariable()
    {
        string? originalConfiguration = Environment.GetEnvironmentVariable("Configuration");

        try
        {
            Environment.SetEnvironmentVariable("Configuration", "EnvironmentConfiguration");
            var command = new RootCommand();
            var option = CommonOptions.CreateConfigurationOption("Configuration");
            command.Options.Add(option);

            var result = command.Parse(["--configuration", "ExplicitConfiguration"]);

            result.GetValue(option).Should().Be("ExplicitConfiguration");
            result.OptionValuesToBeForwarded(command).Should().ContainSingle()
                .Which.Should().Be("--property:Configuration=ExplicitConfiguration");
        }
        finally
        {
            Environment.SetEnvironmentVariable("Configuration", originalConfiguration);
        }
    }

    [TestMethod]
    [DataRow("build")]
    [DataRow("publish")]
    [DoNotParallelize] // Child dotnet processes in other classes inherit Configuration without acquiring an environment lock.
    public void ConfigurationPropertyOverridesEnvironmentVariable(string command)
    {
        string? originalConfiguration = Environment.GetEnvironmentVariable("Configuration");

        try
        {
            Environment.SetEnvironmentVariable("Configuration", "EnvironmentConfiguration");

            string[][] propertyArguments =
            [
                ["-p:Configuration=Debug"],
                ["--property", "Configuration=Debug"],
                ["-property:configuration=Debug"],
                ["/property:CONFIGURATION=Debug"],
                ["/p:Configuration=Debug"],
                ["--p:Configuration=Debug"],
                ["-p:Other=Value;configuration=Debug"],
                ["-p:Configuration=Release", "-p:configuration=Debug"],
                ["-p:Configuration=Debug", "-p:Other=Value"]
            ];

            foreach (var arguments in propertyArguments)
            {
                var result = Parser.Parse([command, .. arguments]);

                result.Errors.Should().BeEmpty();
                result.GetValue<string?>("--configuration").Should().Be("EnvironmentConfiguration");
                var forwarded = result.OptionValuesToBeForwarded().ToArray();
                forwarded.First().Should().Be("--property:Configuration=EnvironmentConfiguration");
                MSBuildArgs.AnalyzeMSBuildArguments(forwarded, CommonOptions.CreatePropertyOption())
                    .GlobalProperties!["Configuration"].Should().Be("Debug", string.Join(" ", arguments));
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable("Configuration", originalConfiguration);
        }
    }

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(false, true)]
    [DataRow(true, true)]
    [DoNotParallelize] // Child dotnet processes in other classes inherit Configuration without acquiring an environment lock.
    public void ConfigurationForwardingPreservesExplicitOrderAndOnlyMovesItsDefault(bool configurationFirst, bool explicitConfiguration)
    {
        string? originalConfiguration = Environment.GetEnvironmentVariable("Configuration");
        try
        {
            Environment.SetEnvironmentVariable("Configuration", "Release");
            var command = new RootCommand();
            var configuration = CommonOptions.CreateConfigurationOption("Configuration");
            var property = CommonOptions.CreatePropertyOption();
            var otherDefault = new Option<string>("--other") { DefaultValueFactory = _ => "Default" }
                .ForwardAsSingle(value => $"other:{value}");
            command.Options.Add(otherDefault);
            command.Options.Add(configurationFirst ? configuration : property);
            command.Options.Add(configurationFirst ? property : configuration);
            string[] arguments = explicitConfiguration ? ["-p:Configuration=Debug", "-c", "Explicit"] : ["-p:Configuration=Debug"];
            var result = command.Parse(arguments);
            string[] expected = explicitConfiguration
                ? configurationFirst
                    ? ["other:Default", "--property:Configuration=Explicit", "--property:Configuration=Debug"]
                    : ["other:Default", "--property:Configuration=Debug", "--property:Configuration=Explicit"]
                : ["--property:Configuration=Release", "other:Default", "--property:Configuration=Debug"];

            result.Errors.Should().BeEmpty();
            result.OptionValuesToBeForwarded().Should().Equal(expected);
            result.OptionValuesToBeForwarded(command.Options).Should().Equal(expected);
        }
        finally
        {
            Environment.SetEnvironmentVariable("Configuration", originalConfiguration);
        }
    }

    [TestMethod]
    [DataRow("build", false)]
    [DataRow("publish", false)]
    [DataRow("pack", false)]
    [DataRow("build", true)]
    [DataRow("publish", true)]
    [DataRow("pack", true)]
    [DoNotParallelize] // Child dotnet processes in other classes inherit Configuration without acquiring an environment lock.
    public void FinalMSBuildArgumentsRespectConfigurationPrecedence(string command, bool explicitConfiguration)
    {
        string? originalConfiguration = Environment.GetEnvironmentVariable("Configuration");
        try
        {
            Environment.SetEnvironmentVariable("Configuration", "Release");
            var asset = TestAssetsManager.CopyTestAsset("HelloWorld", identifier: command + explicitConfiguration).WithSource();
            string[] arguments = explicitConfiguration
                ? [Path.Combine(asset.Path, "HelloWorld.csproj"), "--no-restore", "-p:Other=Value;configuration=Debug", "-c", "OptionConfiguration"]
                : [Path.Combine(asset.Path, "HelloWorld.csproj"), "-p:Other=Value;configuration=Debug"];
            const string msbuildPath = "<msbuildpath>";
            var services = TestCommandServices.CreateNonLLM();
            var restoringCommand = (RestoringCommand)(command switch
            {
                "build" => BuildCommand.FromArgs(arguments, msbuildPath, services),
                "publish" => PublishCommand.FromArgs(arguments, TestContext.CancellationToken, msbuildPath, services),
                _ => PackCommand.FromArgs(arguments, TestContext.CancellationToken, msbuildPath, services)
            });
            var finalArgs = MSBuildArgs.AnalyzeMSBuildArguments(restoringCommand.MSBuildArguments,
                CommonOptions.CreatePropertyOption(), CommonOptions.CreateRestorePropertyOption());
            var expected = explicitConfiguration && command != "pack" ? "OptionConfiguration" : "Debug";

            finalArgs.GlobalProperties!["Configuration"].Should().Be(expected);
            if (!explicitConfiguration)
            {
                finalArgs.RestoreGlobalProperties!["Configuration"].Should().Be(expected);
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable("Configuration", originalConfiguration);
        }
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    [DoNotParallelize] // Child dotnet processes in other classes inherit Configuration without acquiring an environment lock.
    public void RunAndMTPBuildOptionsRespectConfigurationPrecedence(bool explicitConfiguration)
    {
        string? originalConfiguration = Environment.GetEnvironmentVariable("Configuration");
        try
        {
            Environment.SetEnvironmentVariable("Configuration", "Release");
            var asset = TestAssetsManager.CopyTestAsset("HelloWorld", identifier: explicitConfiguration.ToString()).WithSource();
            string[] arguments = explicitConfiguration
                ? ["-p:configuration=Debug", "-c", "OptionConfiguration"]
                : ["-p:configuration=Debug"];
            var runCommand = RunCommand.FromArgs(["--project", Path.Combine(asset.Path, "HelloWorld.csproj"), .. arguments]);
            var mtpDefinition = new TestCommandDefinition.MicrosoftTestingPlatform();
            var mtpResult = mtpDefinition.Parse(arguments);
            mtpResult.Errors.Should().BeEmpty();
            var mtpOptions = MSBuildUtility.GetBuildOptions(mtpResult);
            var mtpArgs = MSBuildArgs.AnalyzeMSBuildArguments(mtpOptions.MSBuildArgs, CommonOptions.CreatePropertyOption());
            var expected = explicitConfiguration ? "OptionConfiguration" : "Debug";

            runCommand.MSBuildArgs.GlobalProperties!["Configuration"].Should().Be("Debug");
            mtpArgs.GlobalProperties!["Configuration"].Should().Be(expected);
        }
        finally
        {
            Environment.SetEnvironmentVariable("Configuration", originalConfiguration);
        }
    }

    [TestMethod]
    [DataRow("build", false)]
    [DataRow("publish", false)]
    [DataRow("build", true)]
    [DataRow("publish", true)]
    [DoNotParallelize] // Child dotnet processes in other classes inherit Configuration without acquiring an environment lock.
    public void ConfigurationEnvironmentDefaultAndExplicitOptionArePreserved(string command, bool explicitConfiguration)
    {
        string? originalConfiguration = Environment.GetEnvironmentVariable("Configuration");

        try
        {
            Environment.SetEnvironmentVariable("Configuration", "EnvironmentConfiguration");
            string[] arguments = explicitConfiguration
                ? ["-p:Configuration=PropertyConfiguration", "-c", "OptionConfiguration"]
                : ["-p:Other=Value"];

            var result = Parser.Parse([command, .. arguments]);
            var expectedConfiguration = explicitConfiguration ? "OptionConfiguration" : "EnvironmentConfiguration";

            result.Errors.Should().BeEmpty();
            result.GetValue<string?>("--configuration").Should().Be(expectedConfiguration);
            result.OptionValuesToBeForwarded().Should().Contain($"--property:Configuration={expectedConfiguration}");
        }
        finally
        {
            Environment.SetEnvironmentVariable("Configuration", originalConfiguration);
        }
    }

    [TestMethod]
    [DataRow("")]
    [DataRow(" ")]
    [DataRow("\t")]
    [DoNotParallelize] // Child dotnet processes in other classes inherit Configuration without acquiring an environment lock.
    public void EmptyOrWhitespaceConfigurationEnvironmentVariableIsIgnored(string configuration)
    {
        string? originalConfiguration = Environment.GetEnvironmentVariable("Configuration");

        try
        {
            Environment.SetEnvironmentVariable("Configuration", configuration);
            var command = new RootCommand();
            var option = CommonOptions.CreateConfigurationOption("Configuration");
            command.Options.Add(option);

            var result = command.Parse([]);

            result.GetValue(option).Should().BeNull();
            result.OptionValuesToBeForwarded(command).Should().BeEmpty();
        }
        finally
        {
            Environment.SetEnvironmentVariable("Configuration", originalConfiguration);
        }
    }

    [TestMethod]
    public void Duplicates()
    {
        var command = new RootCommand();
        var option = CommonOptions.CreateEnvOption();

        command.Options.Add(option);

        var result = command.Parse(["-e", "A=1", "-e", "A=2"]);

        result.GetValue(option)
            .Should()
            .BeEquivalentTo(new Dictionary<string, string> { ["A"] = "2" });

        result.Errors.Should().BeEmpty();
    }

    [TestMethod]
    public void Duplicates_CasingDifference()
    {
        var command = new RootCommand();
        var option = CommonOptions.CreateEnvOption();
        command.Options.Add(option);

        var result = command.Parse(["-e", "A=1", "-e", "a=2"]);

        var expected = new Dictionary<string, string>();
        
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            expected.Add("A", "2");
        }
        else
        {
            expected.Add("A", "1");
            expected.Add("a", "2");
        }

        result.GetValue(option)
            .Should()
            .BeEquivalentTo(expected);

        result.Errors.Should().BeEmpty();
    }

    [TestMethod]
    public void MultiplePerToken()
    {
        var command = new RootCommand();
        var option = CommonOptions.CreateEnvOption();
        command.Options.Add(option);

        var result = command.Parse(["-e", "A=1;B=2,C=3 D=4", "-e", "B==Y=", "-e", "C;=;"]);

        result.GetValue(option)
            .Should()
            .BeEquivalentTo(new Dictionary<string, string>
            {
                ["A"] = "1;B=2,C=3 D=4",
                ["B"] = "=Y=",
                ["C;"] = ";"
            });

        result.Errors.Should().BeEmpty();
    }

    [TestMethod]
    public void NoValue()
    {
        var command = new RootCommand();
        var option = CommonOptions.CreateEnvOption();
        command.Options.Add(option);

        var result = command.Parse(["-e", "A"]);

        result.GetValue(option)
            .Should()
            .BeEquivalentTo(new Dictionary<string, string> { ["A"] = "" });

        result.Errors.Should().BeEmpty();
    }

    [TestMethod]
    public void WhitespaceTrimming()
    {
        var command = new RootCommand();
        var option = CommonOptions.CreateEnvOption();
        command.Options.Add(option);

        var result = command.Parse(["-e", " A \t\n\r\u2002 = X Y \t\n\r\u2002"]);

        result.GetValue(option)
            .Should()
            .BeEquivalentTo(new Dictionary<string, string> { ["A"] = " X Y \t\n\r\u2002" });

        result.Errors.Should().BeEmpty();
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("=")]
    [DataRow("= X")]
    [DataRow("  \u2002 = X")]
    public void Errors(string token)
    {
        var command = new RootCommand();
        var option = CommonOptions.CreateEnvOption();
        command.Options.Add(option);

        var result = command.Parse(["-e", token]);

        result.Errors.Select(e => e.Message).Should().BeEquivalentTo(
        [
            string.Format(CliStrings.IncorrectlyFormattedEnvironmentVariables, $"'{token}'")
        ]);
    }
}
