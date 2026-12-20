// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.CommandLine;
using Microsoft.DotNet.Cli.CommandLine;

namespace Microsoft.DotNet.Cli.MSBuild.Tests;

[TestClass]
public class MSBuildOptionExtensionsTests : SdkTest
{
    [TestMethod]
    [DataRow("out;put", "out%3bput")]
    [DataRow("out%3Bput", "out%253Bput")]
    [DataRow("out$(Configuration)", "out%24%28Configuration%29")]
    [DataRow("out@(Items)", "out%40%28Items%29")]
    [DataRow("out'put", "out%27put")]
    [DataRow("out,put", "out%2Cput")]
    public void OutputPathEscapesLiteralValue(string directoryName, string escapedDirectoryName)
        => VerifyOutputPathEscaping(directoryName, escapedDirectoryName);

    [TestMethod]
    [OSCondition(ConditionMode.Exclude, OperatingSystems.Windows)]
    [DataRow("out\"put", "out%22put")]
    [DataRow("out*put", "out%2aput")]
    [DataRow("out?put", "out%3fput")]
    public void OutputPathEscapesUnixLiteralValue(string directoryName, string escapedDirectoryName)
        => VerifyOutputPathEscaping(directoryName, escapedDirectoryName);

    [TestMethod]
    [OSCondition(OperatingSystems.Windows)]
    [DataRow("out\"")]
    [DataRow("out\"\"")]
    public void OutputPathRestoresTrailingSeparatorOnWindows(string directoryName)
        // Windows argument parsing turns `-o "out\"` into `out"`; restore the separator consumed by parsing.
        => VerifyOutputPathEscaping(directoryName, "out");

    [TestMethod]
    [OSCondition(ConditionMode.Exclude, OperatingSystems.Windows)]
    public void OutputPathKeepsTrailingQuoteOnUnix()
        => VerifyOutputPathEscaping("out\"", "out%22");

    [TestMethod]
    [OSCondition(OperatingSystems.Windows)]
    public void PathPropertyRestoresTrailingSeparatorOnWindows()
    {
        string basePath = TestPathUtilities.FormatAbsolutePath("base");
        CommandDirectoryContext.PerformActionWithBasePath(basePath, () =>
        {
            var pathOption = new Option<string>("--artifacts-path").ForwardAsLiteralPathProperty("ArtifactsPath");
            var command = new Command("build") { pathOption };
            command.Parse(["--artifacts-path", "artifacts\""]).OptionValuesToBeForwarded()
                .Should().BeEquivalentTo([$"--property:ArtifactsPath={Path.Combine(basePath, "artifacts")}{Path.DirectorySeparatorChar}"]);
        });
    }

    [TestMethod]
    [OSCondition(OperatingSystems.Windows)]
    public void PathForwardersPreserveRootsWhenRestoringTrailingSeparator()
    {
        string basePath = TestPathUtilities.FormatAbsolutePath("base");
        string driveRoot = Path.GetPathRoot(basePath)!;
        CommandDirectoryContext.PerformActionWithBasePath(basePath, () =>
        {
            foreach (string rootArgument in new[] { $"{driveRoot}\"", "\"" })
            {
                var outputOption = new Option<string>("--output").ForwardAsLiteralOutputPath("OutputPath");
                var outputCommand = new Command("build") { outputOption };
                outputCommand.Parse(["--output", rootArgument]).OptionValuesToBeForwarded()
                    .Should().BeEquivalentTo([
                        $"--property:OutputPath={driveRoot}",
                        "--property:_CommandLineDefinedOutputPath=true"
                    ]);

                var pathOption = new Option<string>("--artifacts-path").ForwardAsLiteralPathProperty("ArtifactsPath");
                var pathCommand = new Command("build") { pathOption };
                pathCommand.Parse(["--artifacts-path", rootArgument]).OptionValuesToBeForwarded()
                    .Should().BeEquivalentTo([$"--property:ArtifactsPath={driveRoot}"]);
            }
        });
    }

    private static void VerifyOutputPathEscaping(string directoryName, string escapedDirectoryName)
    {
        string basePath = TestPathUtilities.FormatAbsolutePath("base");
        CommandDirectoryContext.PerformActionWithBasePath(basePath, () =>
        {
            var outputOption = new Option<string>("--output").ForwardAsLiteralOutputPath("OutputPath");
            var command = new Command("build") { outputOption };
            command.Parse(["--output", directoryName]).OptionValuesToBeForwarded()
                .Should().BeEquivalentTo([
                    $"--property:OutputPath={Path.Combine(basePath, escapedDirectoryName)}{Path.DirectorySeparatorChar}",
                    "--property:_CommandLineDefinedOutputPath=true"
                ]);
        });
    }

    [TestMethod]
    public void AbsentOutputPathDoesNotForwardProperties()
    {
        var outputOption = new Option<string>("--output").ForwardAsLiteralOutputPath("OutputPath");
        var command = new Command("build") { outputOption };
        command.Parse([]).OptionValuesToBeForwarded().Should().BeEmpty();
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void OutputPathPreservesTrailingSeparatorAndQuoting(bool trailingSeparator)
    {
        string basePath = TestPathUtilities.FormatAbsolutePath("base");
        CommandDirectoryContext.PerformActionWithBasePath(basePath, () =>
        {
            var outputOption = new Option<string>("--output").ForwardAsLiteralOutputPath("OutputPath", surroundWithDoubleQuotes: true);
            var command = new Command("test") { outputOption };
            string directoryName = "out;put" + (trailingSeparator ? Path.DirectorySeparatorChar : "");
            string expectedPath = Path.Combine(basePath, "out%3bput") + Path.DirectorySeparatorChar;

            command.Parse(["--output", directoryName]).OptionValuesToBeForwarded()
                .Should().Contain($"--property:OutputPath={MSBuildPropertyParser.SurroundWithDoubleQuotes(expectedPath)}");
        });
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void PathPropertyEscapesLiteralValueBeforeQuoting(bool surroundWithDoubleQuotes)
    {
        string basePath = TestPathUtilities.FormatAbsolutePath("base");
        CommandDirectoryContext.PerformActionWithBasePath(basePath, () =>
        {
            var pathOption = new Option<string>("--settings").ForwardAsLiteralPathProperty("VSTestSetting", surroundWithDoubleQuotes);
            var command = new Command("test") { pathOption };
            string expectedValue = Path.Combine(basePath, "run%3bsettings%2520%24%28x%29");
            if (surroundWithDoubleQuotes)
            {
                expectedValue = MSBuildPropertyParser.SurroundWithDoubleQuotes(expectedValue);
            }

            command.Parse(["--settings", "run;settings%20$(x)"]).OptionValuesToBeForwarded()
                .Should().BeEquivalentTo([$"--property:VSTestSetting={expectedValue}"]);
        });
    }

    [TestMethod]
    public void LiteralPropertyEscapesValueWithoutNormalizingItAsAPath()
    {
        CommandDirectoryContext.PerformActionWithBasePath(TestPathUtilities.FormatAbsolutePath("base"), () =>
        {
            var lockFilePathOption = new Option<string>("--lock-file-path").ForwardAsLiteralProperty("NuGetLockFilePath");
            var command = new Command("restore") { lockFilePathOption };
            command.Parse(["--lock-file-path", "lock;CustomBeforeMicrosoftCommonTargets=relative.props"]).OptionValuesToBeForwarded()
                .Should().BeEquivalentTo([$"--property:NuGetLockFilePath=lock%3bCustomBeforeMicrosoftCommonTargets=relative.props"]);
        });
    }

    [TestMethod]
    [DataRow("A=one%3Btwo", new string[] { "--property:A=one%3Btwo" })]
    [DataRow("A=$(Configuration)", new string[] { "--property:A=$(Configuration)" })]
    [DataRow("A=\"one;two\"", new string[] { "--property:A=\"one;two\"" })]
    [DataRow("A=one;B=two", new string[] { "--property:A=one", "--property:B=two" })]
    public void ExplicitMSBuildPropertiesRetainTheirSyntax(string properties, string[] expectedArguments)
    {
        var propertyOption = CommonOptions.CreatePropertyOption();
        var command = new Command("build") { propertyOption };
        command.Parse([$"-p:{properties}"]).OptionValuesToBeForwarded()
            .Should().BeEquivalentTo(expectedArguments);
    }
}
