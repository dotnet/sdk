// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Immutable;
using Microsoft.DotNet.Cli.Commands.Test;
using Microsoft.DotNet.Cli.Commands.Test.Terminal;
using Microsoft.DotNet.Cli.CommandLine;
using Microsoft.DotNet.Cli.Commands.Run;
using Microsoft.DotNet.Cli.Extensions;
using Microsoft.DotNet.Cli.Utils;
using Microsoft.DotNet.ProjectTools;
using MtpExitCode = Microsoft.DotNet.Cli.Commands.Test.ExitCode;
using TestCommand = Microsoft.DotNet.Cli.Commands.Test.TestCommand;

namespace Microsoft.DotNet.Cli.Test.Tests
{
    [TestClass]
    public class TestCommandDefinitionTests
    {
        [TestMethod]
        [DataRow("")]
        [DataRow("\"a\"")]
        [DataRow("\"aaa\"")]
        public void SurroundWithDoubleQuotesWhenAlreadySurroundedDoesNothing(string input)
        {
            var escapedInput = "\"" + input + "\"";
            var result = MSBuildPropertyParser.SurroundWithDoubleQuotes(escapedInput);
            result.Should().Be(escapedInput);
        }

        [TestMethod]
        [DataRow("")]
        [DataRow("a")]
        [DataRow("aaa")]
        [DataRow("\"a")]
        [DataRow("a\"")]
        public void SurroundWithDoubleQuotesWhenNotSurroundedSurrounds(string input)
        {
            var result = MSBuildPropertyParser.SurroundWithDoubleQuotes(input);
            result.Should().Be("\"" + input + "\"");
        }

        [TestMethod]
        [DataRow("\\\\")]
        [DataRow("\\\\\\\\")]
        [DataRow("/\\\\")]
        [DataRow("/\\/\\/\\\\")]
        public void SurroundWithDoubleQuotesHandlesCorrectlyEvenCountOfTrailingBackslashes(string input)
        {
            var result = MSBuildPropertyParser.SurroundWithDoubleQuotes(input);
            result.Should().Be("\"" + input + "\"");
        }

        [TestMethod]
        [DataRow("\\")]
        [DataRow("\\\\\\")]
        [DataRow("/\\")]
        [DataRow("/\\/\\/\\")]
        public void SurroundWithDoubleQuotesHandlesCorrectlyOddCountOfTrailingBackslashes(string input)
        {
            var result = MSBuildPropertyParser.SurroundWithDoubleQuotes(input);
            result.Should().Be("\"" + input + "\\\"");
        }

        [TestMethod]
        public void VSTestCommandIncludesPropertiesOption()
        {
            var command = TestCommandDefinition.Create();
            
            // Verify that the command includes a property option that supports the /p alias
            var propertyOption = command.Options.FirstOrDefault(o => 
                o.Aliases.Contains("/p") || o.Aliases.Contains("--property"));
            
            propertyOption.Should().NotBeNull("VSTest command should include CommonOptions.CreatePropertyOption to support /p Property=Value syntax");
            propertyOption.Aliases.Should().Contain("/p", "CreatePropertyOption should include /p alias for MSBuild compatibility");
        }

        [TestMethod]
        public void VSTestCommandIncludesNoDependenciesOption()
        {
            var command = new TestCommandDefinition.VSTest();
            var parseResult = command.Parse(["--no-dependencies"]);
            var forwarded = parseResult.OptionValuesToBeForwarded(command);

            forwarded.Should().Contain("-property:BuildProjectReferences=false",
                "--no-dependencies should be forwarded to MSBuild as BuildProjectReferences=false to skip building project-to-project references.");
        }

        [TestMethod]
        public void MTPCommandIncludesNoDependenciesOption()
        {
            var command = new TestCommandDefinition.MicrosoftTestingPlatform();
            var parseResult = command.Parse(["--no-dependencies"]);
            var forwarded = parseResult.OptionValuesToBeForwarded(command);

            forwarded.Should().Contain("--property:BuildProjectReferences=false",
                "--no-dependencies should be forwarded to MSBuild as BuildProjectReferences=false to skip building project-to-project references.");
        }

        [TestMethod]
        [DataRow("--no-logo")]
        [DataRow("--nologo")]
        [DataRow("-nologo")]
        [DataRow("/nologo")]
        [DataRow("--no-banner")]
        public void MTPCommandTranslatesNoLogoOptionToNoBanner(string optionAlias)
        {
            var command = new TestCommandDefinition.MicrosoftTestingPlatform();
            var parseResult = command.Parse([optionAlias]);

            var buildOptions = MSBuildUtility.GetBuildOptions(parseResult);

            parseResult.Errors.Should().BeEmpty();
            parseResult.UnmatchedTokens.Should().BeEmpty();
            buildOptions.TestApplicationArguments.Should().ContainSingle("--no-banner");
            buildOptions.MSBuildArgs.Should().NotContain("--no-banner");
            buildOptions.MSBuildArgs.Should().NotContain(optionAlias);
        }

        [TestMethod]
        public void MTPCommandUsesMicrosoftTestingPlatformNoLogoDescription()
        {
            var command = new TestCommandDefinition.MicrosoftTestingPlatform();

            command.NoLogoOption.Description.Should().Be("Run test(s), without displaying Microsoft.Testing.Platform (MTP) banner");
        }

        [TestMethod]
        public void VSTestCommandUsesMicrosoftTestPlatformNoLogoDescription()
        {
            var command = new TestCommandDefinition.VSTest();

            command.NoLogoOption.Description.Should().Be("Run test(s), without displaying the Microsoft Test Platform banner");
        }

        [TestMethod]
        public void MTPCommandDoesNotDuplicateNoBannerOption()
        {
            var command = new TestCommandDefinition.MicrosoftTestingPlatform();
            var parseResult = command.Parse(["--nologo", "--no-banner"]);

            var buildOptions = MSBuildUtility.GetBuildOptions(parseResult);

            buildOptions.TestApplicationArguments.Should().ContainSingle("--no-banner");
        }

        [TestMethod]
        [ResourceLock(WellKnownResources.EnvironmentVariables)]
        public void MTPCommandHonorsDotnetNoLogoEnvironmentVariable()
        {
            string? previousValue = Environment.GetEnvironmentVariable("DOTNET_NOLOGO");
            try
            {
                Environment.SetEnvironmentVariable("DOTNET_NOLOGO", "true");
                var enabledCommand = new TestCommandDefinition.MicrosoftTestingPlatform();
                var enabledBuildOptions = MSBuildUtility.GetBuildOptions(enabledCommand.Parse([]));

                enabledBuildOptions.TestApplicationArguments.Should().ContainSingle("--no-banner");

                Environment.SetEnvironmentVariable("DOTNET_NOLOGO", "false");
                var disabledCommand = new TestCommandDefinition.MicrosoftTestingPlatform();
                var disabledBuildOptions = MSBuildUtility.GetBuildOptions(disabledCommand.Parse([]));

                disabledBuildOptions.TestApplicationArguments.Should().NotContain("--no-banner");
            }
            finally
            {
                Environment.SetEnvironmentVariable("DOTNET_NOLOGO", previousValue);
            }
        }

        [TestMethod]
        [DataRow("--use-current-runtime")]
        [DataRow("--ucr")]
        public void MTPCommandForwardsUseCurrentRuntimeOption(string optionAlias)
        {
            var command = new TestCommandDefinition.MicrosoftTestingPlatform();
            var parseResult = command.Parse([optionAlias]);
            var forwarded = parseResult.OptionValuesToBeForwarded(command);

            forwarded.Should().Contain("--property:UseCurrentRuntimeIdentifier=True",
                $"{optionAlias} should be forwarded to MSBuild as UseCurrentRuntimeIdentifier=True so restore and build target the current runtime.");
        }

        [TestMethod]
        public void MTPCommandParsesGlobalMaximumFailedTests()
        {
            var command = new TestCommandDefinition.MicrosoftTestingPlatform();
            var parseResult = command.Parse(["--maximum-failed-tests", "5"]);

            parseResult.Errors.Should().BeEmpty();
            parseResult.GetValue(command.MaximumFailedTestsOption).Should().Be(5);
            parseResult.UnmatchedTokens.Should().BeEmpty();
        }

        [TestMethod]
        [DataRow("Minimal", (int)OutputOptions.Minimal)]
        [DataRow("Normal", (int)OutputOptions.Normal)]
        [DataRow("Detailed", (int)OutputOptions.Detailed)]
        public void MTPCommandParsesOutputPreset(string value, int expected)
        {
            var command = new TestCommandDefinition.MicrosoftTestingPlatform();
            var parseResult = command.Parse(["--output", value]);

            parseResult.Errors.Should().BeEmpty();
            parseResult.GetValue(command.OutputOption).Should().Be((OutputOptions)expected);
            parseResult.UnmatchedTokens.Should().BeEmpty();
        }

        [TestMethod]
        public void MTPCommandDefaultsToNormalOutputPreset()
        {
            var command = new TestCommandDefinition.MicrosoftTestingPlatform();
            var parseResult = command.Parse([]);

            parseResult.Errors.Should().BeEmpty();
            parseResult.GetValue(command.OutputOption).Should().Be(OutputOptions.Normal);
        }

        [TestMethod]
        [DataRow("--maximum-failed-tests=5")]
        [DataRow("--maximum-failed-tests:5")]
        public void MTPCommandParsesInlineGlobalMaximumFailedTests(string argument)
        {
            var command = new TestCommandDefinition.MicrosoftTestingPlatform();
            var parseResult = command.Parse([argument]);

            parseResult.Errors.Should().BeEmpty();
            parseResult.GetValue(command.MaximumFailedTestsOption).Should().Be(5);
        }

        [TestMethod]
        [DataRow("0")]
        [DataRow("-1")]
        public void MTPCommandRejectsNonPositiveGlobalMaximumFailedTests(string value)
        {
            var command = new TestCommandDefinition.MicrosoftTestingPlatform();
            var parseResult = command.Parse(["--maximum-failed-tests", value]);

            parseResult.Errors.Should().NotBeEmpty();
        }

        [TestMethod]
        [DataRow("0")]
        [DataRow("-1")]
        public void MTPCommandRejectsNonPositiveMaximumParallelTestModules(string value)
        {
            var command = new TestCommandDefinition.MicrosoftTestingPlatform();
            var parseResult = command.Parse(["--max-parallel-test-modules", value]);

            parseResult.Errors.Should().NotBeEmpty();
        }

        [TestMethod]
        public void MTPCommandCapsMaximumParallelTestModulesToTheModuleCount()
        {
            var command = new TestCommandDefinition.MicrosoftTestingPlatform();
            var parseResult = command.Parse(["--max-parallel-test-modules", int.MaxValue.ToString()]);

            parseResult.Errors.Should().BeEmpty();
            MicrosoftTestingPlatformTestCommand.GetDegreeOfParallelism(
                parseResult,
                collectTestMap: false,
                testModuleCount: 3).Should().Be(3);
        }

        [TestMethod]
        public void MTPCommandRejectsRootDirectoryWithoutTestModules()
        {
            var command = new TestCommandDefinition.MicrosoftTestingPlatform();
            var parseResult = command.Parse(["--root-directory", "artifacts"]);

            parseResult.Errors.Should().ContainSingle()
                .Which.Message.Should().Contain("--test-modules");
        }

        [TestMethod]
        public void MTPCommandAcceptsRootDirectoryWithTestModules()
        {
            var command = new TestCommandDefinition.MicrosoftTestingPlatform();
            var parseResult = command.Parse([
                "--test-modules", "**/*.dll",
                "--root-directory", "artifacts"]);

            parseResult.Errors.Should().BeEmpty();
        }

        [TestMethod]
        [DataRow("500ms", 500.0)]
        [DataRow("2s", 2_000.0)]
        [DataRow("1.5m", 90_000.0)]
        public void MTPCommandParsesGlobalTimeout(string value, double expectedMilliseconds)
        {
            var command = new TestCommandDefinition.MicrosoftTestingPlatform();
            var parseResult = command.Parse(["--timeout", value]);

            parseResult.Errors.Should().BeEmpty();
            parseResult.GetValue(command.TimeoutOption)!.Value.TotalMilliseconds.Should().Be(expectedMilliseconds);
            parseResult.UnmatchedTokens.Should().BeEmpty();
        }

        [TestMethod]
        [DataRow("--timeout=2s")]
        [DataRow("--timeout:2s")]
        public void MTPCommandParsesInlineGlobalTimeout(string argument)
        {
            var command = new TestCommandDefinition.MicrosoftTestingPlatform();
            var parseResult = command.Parse([argument]);

            parseResult.Errors.Should().BeEmpty();
            parseResult.GetValue(command.TimeoutOption).Should().Be(TimeSpan.FromSeconds(2));
        }

        [TestMethod]
        [DataRow("200")]
        [DataRow("0s")]
        [DataRow("-1s")]
        [DataRow("50d")]
        [DataRow("invalid")]
        public void MTPCommandRejectsInvalidGlobalTimeout(string value)
        {
            var command = new TestCommandDefinition.MicrosoftTestingPlatform();
            var parseResult = command.Parse(["--timeout", value]);

            parseResult.Errors.Should().NotBeEmpty();
        }

        [TestMethod]
        public void MTPCommandForwardsPolicyOptionsAfterSeparator()
        {
            var command = new TestCommandDefinition.MicrosoftTestingPlatform();
            var parseResult = command.Parse([
                "--maximum-failed-tests", "5",
                "--timeout", "1m",
                "--",
                "--maximum-failed-tests", "2",
                "--timeout", "10s"]);

            parseResult.Errors.Should().BeEmpty();
            parseResult.GetValue(command.MaximumFailedTestsOption).Should().Be(5);
            parseResult.GetValue(command.TimeoutOption).Should().Be(TimeSpan.FromMinutes(1));
            parseResult.UnmatchedTokens.Should().Equal(
                "--maximum-failed-tests", "2",
                "--timeout", "10s");
        }

        [TestMethod]
        [DataRow("--project", ".csproj", false)]
        [DataRow("--project", ".csproj", true)]
        [DataRow("--solution", ".sln", false)]
        [DataRow("--solution", ".sln", true)]
        [DataRow("--test-modules", ".dll", false)]
        [DataRow("--test-modules", ".dll", true)]
        public void MTPCommandDoesNotValidateForwardedPathsWhenBuildPathIsExplicit(
            string buildPathOption,
            string fileExtension,
            bool useArgumentSeparator)
        {
            using var temp = new TempDirectory();
            string selectedPath = Path.Combine(temp.Path, $"Selected{fileExtension}");
            string forwardedPath = Path.Combine(temp.Path, $"Forwarded{fileExtension}");
            File.WriteAllText(selectedPath, string.Empty);
            File.WriteAllText(forwardedPath, string.Empty);

            List<string> arguments =
            [
                buildPathOption, selectedPath,
            ];

            if (useArgumentSeparator)
            {
                arguments.Add("--");
            }

            arguments.AddRange(["--extension-option", forwardedPath]);

            var command = new TestCommandDefinition.MicrosoftTestingPlatform();
            var parseResult = command.Parse([.. arguments]);

            parseResult.Errors.Should().BeEmpty();
            MSBuildUtility.GetBuildOptions(parseResult).TestApplicationArguments.Should().Equal(
                "--extension-option",
                forwardedPath);
        }

        [TestMethod]
        [DataRow("text")]
        [DataRow("json")]
        public void MTPCommandAcceptsListTestsFormatValue(string format)
        {
            var command = new TestCommandDefinition.MicrosoftTestingPlatform();
            var parseResult = command.Parse(["--list-tests", format]);

            parseResult.Errors.Should().BeEmpty();
            parseResult.HasOption(command.ListTestsOption).Should().BeTrue();
            parseResult.GetValue(command.ListTestsOption).Should().Be(format);
        }

        [TestMethod]
        public void MTPCommandAcceptsBareListTestsWithoutValue()
        {
            var command = new TestCommandDefinition.MicrosoftTestingPlatform();
            var parseResult = command.Parse(["--list-tests", "-c", "Release"]);

            // A bare '--list-tests' (followed by another option) has no value; discovery defaults to text.
            parseResult.Errors.Should().BeEmpty();
            parseResult.HasOption(command.ListTestsOption).Should().BeTrue();
            parseResult.GetValue(command.ListTestsOption).Should().BeNull();
        }

        [TestMethod]
        [ResourceLock(WellKnownResources.EnvironmentVariables)]
        [DataRow("--collect-test-map")]
        [DataRow("--affected-tests")]
        public void MTPCommandAcceptsAffectedTestOptions(string option)
        {
            WithAffectedTestsFeature(enabled: true, () =>
            {
                var command = new TestCommandDefinition.MicrosoftTestingPlatform();
                var parseResult = command.Parse([option]);

                parseResult.Errors.Should().BeEmpty();
                parseResult.HasOption(
                    option == "--collect-test-map"
                        ? command.CollectTestMapOption
                        : command.AffectedTestsOption).Should().BeTrue();
            });
        }

        [TestMethod]
        [ResourceLock(WellKnownResources.EnvironmentVariables)]
        public void MTPCommandRejectsAffectedTestOptionsTogether()
        {
            WithAffectedTestsFeature(enabled: true, () =>
            {
                var command = new TestCommandDefinition.MicrosoftTestingPlatform();
                var parseResult = command.Parse(["--collect-test-map", "--affected-tests"]);

                parseResult.Errors.Should().ContainSingle()
                    .Which.Message.Should().Contain("cannot be used together");
            });
        }

        [TestMethod]
        [ResourceLock(WellKnownResources.EnvironmentVariables)]
        [DataRow("--collect-test-map")]
        [DataRow("--affected-tests")]
        public void MTPCommandRejectsAffectedTestOptionsWhenFeatureIsDisabled(string option)
        {
            WithAffectedTestsFeature(enabled: false, () =>
            {
                var command = new TestCommandDefinition.MicrosoftTestingPlatform();
                var parseResult = command.Parse([option]);

                parseResult.Errors.Should().ContainSingle()
                    .Which.Message.Should().Contain(TestCommandDefinition.MicrosoftTestingPlatform.EnableAffectedTestsEnvironmentVariable);
                command.CollectTestMapOption.Hidden.Should().BeTrue();
                command.AffectedTestsOption.Hidden.Should().BeTrue();
            });
        }

        [TestMethod]
        [ResourceLock(WellKnownResources.EnvironmentVariables)]
        public void MTPCommandRejectsCollectTestMapWithParallelModules()
        {
            WithAffectedTestsFeature(enabled: true, () =>
            {
                var command = new TestCommandDefinition.MicrosoftTestingPlatform();
                var parseResult = command.Parse(["--collect-test-map", "--max-parallel-test-modules", "2"]);

                parseResult.Errors.Should().ContainSingle()
                    .Which.Message.Should().Contain("--max-parallel-test-modules");
            });
        }

        [TestMethod]
        public void MTPCommandNormalizesAffectedOptionsForwardedAfterDoubleDash()
        {
            var buildOptions = new BuildOptions(
                new PathOptions(null, null, null, null, ResultsDirectoryLayout.Flat, null, null),
                HasNoRestore: false,
                HasNoBuild: false,
                Verbosity: null,
                NoLaunchProfile: false,
                NoLaunchProfileArguments: false,
                TestApplicationArguments: ImmutableArray.Create("--collect-test-map", "--other", "--affected-tests"),
                MSBuildArgs: [],
                Device: null,
                ListDevices: false,
                EnvironmentVariables: ImmutableDictionary<string, string>.Empty);

            (BuildOptions normalized, bool collectTestMap, bool affectedTests) =
                MicrosoftTestingPlatformTestCommand.NormalizeForwardedAffectedTestsOptions(buildOptions);

            collectTestMap.Should().BeTrue();
            affectedTests.Should().BeTrue();
            normalized.TestApplicationArguments.Should().Equal("--collect-test-map", "--other", "--affected-tests");
        }

        [DataRow("-affected-tests", true)]
        [DataRow("--Affected-Tests", true)]
        [DataRow("-AFFECTED-TESTS=true", false)]
        [DataRow("---affected-tests", false)]
        [DataRow("----affected-tests", false)]
        [TestMethod]
        public void MTPCommandNormalizesForwardedAffectedOptionSpellings(string option, bool expectedAffectedTests)
        {
            var buildOptions = new BuildOptions(
                new PathOptions(null, null, null, null, ResultsDirectoryLayout.Flat, null, null),
                HasNoRestore: false,
                HasNoBuild: false,
                Verbosity: null,
                NoLaunchProfile: false,
                NoLaunchProfileArguments: false,
                TestApplicationArguments: ImmutableArray.Create(option),
                MSBuildArgs: [],
                Device: null,
                ListDevices: false,
                EnvironmentVariables: ImmutableDictionary<string, string>.Empty);

            (BuildOptions normalized, _, bool affectedTests) =
                MicrosoftTestingPlatformTestCommand.NormalizeForwardedAffectedTestsOptions(buildOptions);

            affectedTests.Should().Be(expectedAffectedTests);
            normalized.TestApplicationArguments.Should().Equal(option);
        }

        [TestMethod]
        public void MTPCommandDetectsAffectedOptionInForwardedResponseFile()
        {
            using var temp = new TempDirectory();
            string responseFile = Path.Combine(temp.Path, "affected.rsp");
            File.WriteAllText(responseFile, "--affected-tests");
            var buildOptions = new BuildOptions(
                new PathOptions(null, null, null, null, ResultsDirectoryLayout.Flat, null, null),
                HasNoRestore: false,
                HasNoBuild: false,
                Verbosity: null,
                NoLaunchProfile: false,
                NoLaunchProfileArguments: false,
                TestApplicationArguments: ImmutableArray.Create($"@{responseFile}"),
                MSBuildArgs: [],
                Device: null,
                ListDevices: false,
                EnvironmentVariables: ImmutableDictionary<string, string>.Empty);

            (BuildOptions normalized, _, bool affectedTests) =
                MicrosoftTestingPlatformTestCommand.NormalizeForwardedAffectedTestsOptions(buildOptions);

            affectedTests.Should().BeFalse();
            normalized.TestApplicationArguments.Should().Equal($"@{responseFile}");

            (_, affectedTests, _) =
                MicrosoftTestingPlatformTestCommand.DetectAffectedTestsOptionsInForwardedResponseFiles(
                    normalized.TestApplicationArguments,
                    [null],
                    Directory.GetCurrentDirectory());

            affectedTests.Should().BeTrue();
        }

        [TestMethod]
        public void MTPCommandDoesNotEnableAffectedTestsForValuedResponseFileOption()
        {
            using var temp = new TempDirectory();
            string responseFile = Path.Combine(temp.Path, "affected.rsp");
            File.WriteAllText(responseFile, "--affected-tests=false");
            var buildOptions = new BuildOptions(
                new PathOptions(null, null, null, null, ResultsDirectoryLayout.Flat, null, null),
                HasNoRestore: false,
                HasNoBuild: false,
                Verbosity: null,
                NoLaunchProfile: false,
                NoLaunchProfileArguments: false,
                TestApplicationArguments: ImmutableArray.Create($"@{responseFile}"),
                MSBuildArgs: [],
                Device: null,
                ListDevices: false,
                EnvironmentVariables: ImmutableDictionary<string, string>.Empty);

            (_, _, bool affectedTests) =
                MicrosoftTestingPlatformTestCommand.NormalizeForwardedAffectedTestsOptions(buildOptions);

            affectedTests.Should().BeFalse();

            (_, affectedTests, _) =
                MicrosoftTestingPlatformTestCommand.DetectAffectedTestsOptionsInForwardedResponseFiles(
                    buildOptions.TestApplicationArguments,
                    [null],
                    Directory.GetCurrentDirectory());

            affectedTests.Should().BeFalse();
        }

        [TestMethod]
        public void MTPCommandDetectsAffectedOptionInQuotedNestedResponseFile()
        {
            using var temp = new TempDirectory();
            string inner = Path.Combine(temp.Path, "inner.rsp");
            string outer = Path.Combine(temp.Path, "outer.rsp");
            File.WriteAllText(inner, "\"--affected-tests\"");
            File.WriteAllText(outer, $"\"@{inner}\"");
            var buildOptions = new BuildOptions(
                new PathOptions(null, null, null, null, ResultsDirectoryLayout.Flat, null, null),
                HasNoRestore: false,
                HasNoBuild: false,
                Verbosity: null,
                NoLaunchProfile: false,
                NoLaunchProfileArguments: false,
                TestApplicationArguments: ImmutableArray.Create($"@{outer}"),
                MSBuildArgs: [],
                Device: null,
                ListDevices: false,
                EnvironmentVariables: ImmutableDictionary<string, string>.Empty);

            (_, _, bool affectedTests) =
                MicrosoftTestingPlatformTestCommand.NormalizeForwardedAffectedTestsOptions(buildOptions);

            affectedTests.Should().BeFalse();

            (_, affectedTests, _) =
                MicrosoftTestingPlatformTestCommand.DetectAffectedTestsOptionsInForwardedResponseFiles(
                    buildOptions.TestApplicationArguments,
                    [null],
                    Directory.GetCurrentDirectory());

            affectedTests.Should().BeTrue();
        }

        [TestMethod]
        public void MTPCommandRejectsDifferentAffectedOperationsAcrossWorkingDirectories()
        {
            using var temp = new TempDirectory();
            string affectedDirectory = Path.Combine(temp.Path, "affected");
            string ordinaryDirectory = Path.Combine(temp.Path, "ordinary");
            Directory.CreateDirectory(affectedDirectory);
            Directory.CreateDirectory(ordinaryDirectory);
            File.WriteAllText(Path.Combine(affectedDirectory, "options.rsp"), "--affected-tests");
            File.WriteAllText(Path.Combine(ordinaryDirectory, "options.rsp"), "--filter TestClass");

            Action action = () =>
                MicrosoftTestingPlatformTestCommand.DetectAffectedTestsOptionsInForwardedResponseFiles(
                    ImmutableArray.Create("@options.rsp"),
                    [ordinaryDirectory, affectedDirectory],
                    temp.Path);

            action.Should().Throw<GracefulException>()
                .WithMessage("*same affected-test operation*");
        }

        [TestMethod]
        public void MTPCommandMatchesMTPResponseFileQuoteBoundaries()
        {
            using var temp = new TempDirectory();
            string responseFile = Path.Combine(temp.Path, "affected.rsp");
            File.WriteAllText(responseFile, "\"--affected-tests\"\"--filter\"");

            (_, bool affectedTests, _) =
                MicrosoftTestingPlatformTestCommand.DetectAffectedTestsOptionsInForwardedResponseFiles(
                    ImmutableArray.Create("@affected.rsp"),
                    [null],
                    temp.Path);

            affectedTests.Should().BeTrue();
        }

        [TestMethod]
        public void MTPCommandDoesNotPartiallyActivateMalformedResponseFile()
        {
            using var temp = new TempDirectory();
            string responseFile = Path.Combine(temp.Path, "affected.rsp");
            File.WriteAllLines(responseFile, ["--affected-tests", "--filter \"unclosed"]);

            (bool collectTestMap, bool affectedTests, bool minimumExpectedTests) =
                MicrosoftTestingPlatformTestCommand.DetectAffectedTestsOptionsInForwardedResponseFiles(
                    ImmutableArray.Create("@affected.rsp"),
                    [null],
                    temp.Path);

            collectTestMap.Should().BeFalse();
            affectedTests.Should().BeFalse();
            minimumExpectedTests.Should().BeFalse();
        }

        [TestMethod]
        public void MTPCommandRejectsFeatureActivationWhenAnotherWorkingDirectoryCannotReadResponseFile()
        {
            using var temp = new TempDirectory();
            string affectedDirectory = Path.Combine(temp.Path, "affected");
            string missingDirectory = Path.Combine(temp.Path, "missing");
            Directory.CreateDirectory(affectedDirectory);
            Directory.CreateDirectory(missingDirectory);
            File.WriteAllText(Path.Combine(affectedDirectory, "options.rsp"), "--affected-tests");

            Action action = () =>
                MicrosoftTestingPlatformTestCommand.DetectAffectedTestsOptionsInForwardedResponseFiles(
                    ImmutableArray.Create("@options.rsp"),
                    [missingDirectory, affectedDirectory],
                    temp.Path);

            action.Should().Throw<GracefulException>()
                .WithMessage("*same affected-test operation*");
        }

        [TestMethod]
        public void MTPCommandDetectsMinimumExpectedTestsInResponseFile()
        {
            using var temp = new TempDirectory();
            File.WriteAllText(
                Path.Combine(temp.Path, "options.rsp"),
                "--collect-test-map --minimum-expected-tests=1");

            (bool collectTestMap, _, bool minimumExpectedTests) =
                MicrosoftTestingPlatformTestCommand.DetectAffectedTestsOptionsInForwardedResponseFiles(
                    ImmutableArray.Create("@options.rsp"),
                    [null],
                    temp.Path);

            collectTestMap.Should().BeTrue();
            minimumExpectedTests.Should().BeTrue();
        }

        [TestMethod]
        [DataRow(false, false, 0, 0, true)]
        [DataRow(true, false, 0, 0, false)]
        [DataRow(false, false, 2, 2, false)]
        [DataRow(false, true, 2, 2, true)]
        [DataRow(true, true, 2, 2, true)]
        [DataRow(true, false, 2, 2, false)]
        [DataRow(true, true, 2, 1, false)]
        public void MTPCommandFailsOnlyForDisallowedEmptyOrAllSkippedRuns(
            bool isAffectedTestsMode,
            bool failOnAllSkippedTests,
            int totalTests,
            int skippedTests,
            bool expectedFailure)
        {
            MicrosoftTestingPlatformTestCommand.ShouldFailForNoExecutedTests(
                isAffectedTestsMode,
                failOnAllSkippedTests,
                totalTests,
                skippedTests).Should().Be(expectedFailure);
        }

        [TestMethod]
        public void MTPCommandReadsForwardedTestPolicies()
        {
            MicrosoftTestingPlatformTestCommand.IsStrictZeroTestsPolicy(
                ["--zero-tests-policy", "strict"]).Should().BeTrue();
            MicrosoftTestingPlatformTestCommand.IsStrictZeroTestsPolicy(
                ["--zero-tests-policy=STRICT"]).Should().BeTrue();
            MicrosoftTestingPlatformTestCommand.IsStrictZeroTestsPolicy(
                ["-zero-tests-policy:strict"]).Should().BeTrue();
            MicrosoftTestingPlatformTestCommand.IsStrictZeroTestsPolicy(
                ["--zero-tests-policy", "allow-skipped"]).Should().BeFalse();

            MicrosoftTestingPlatformTestCommand.GetEffectiveIgnoredExitCodes(
                ["--ignore-exit-code", "8;9"],
                environmentValue: null).Should().Be("8;9");
            MicrosoftTestingPlatformTestCommand.GetEffectiveIgnoredExitCodes(
                ["--ignore-exit-code", "8"],
                environmentValue: "9").Should().Be("9");
            MicrosoftTestingPlatformTestCommand.GetEffectiveIgnoredExitCodes(
                ["-ignore-exit-code:8"],
                environmentValue: "").Should().Be("8");
            MicrosoftTestingPlatformTestCommand.GetEffectiveIgnoredExitCodes(
                [],
                environmentValue: null,
                configurationValue: "8").Should().Be("8");
            MicrosoftTestingPlatformTestCommand.GetEffectiveIgnoredExitCodes(
                ["--ignore-exit-code", "9"],
                environmentValue: null,
                configurationValue: "8").Should().Be("9");
            MicrosoftTestingPlatformTestCommand.GetEffectiveIgnoredExitCodes(
                ["--ignore-exit-code", "9"],
                environmentValue: "10",
                configurationValue: "8").Should().Be("10");
        }

        [TestMethod]
        [DataRow(8, null, 8)]
        [DataRow(8, "8", 0)]
        [DataRow(8, "2; +8 ;9", 0)]
        [DataRow(8, "2;9", 8)]
        [DataRow(9, "8", 9)]
        public void MTPCommandAppliesIgnoreExitCodePolicy(
            int exitCode,
            string? ignoredExitCodes,
            int expectedExitCode)
        {
            MicrosoftTestingPlatformTestCommand.ApplyExitCodeIgnorePolicy(
                exitCode,
                ignoredExitCodes).Should().Be(expectedExitCode);
        }

        [TestMethod]
        public void MTPCommandReadsReporterOptionsFromResponseFile()
        {
            using var temp = new TempDirectory();
            string responseFile = Path.Combine(temp.Path, "reporter.rsp");
            File.WriteAllText(
                responseFile,
                "--show-test-results passed --show-slowest-tests 7 --show-flaky-tests off --retry-failed-tests --show-stdout all --show-stderr none");
            BuildOptions buildOptions = CreateBuildOptions(
                ImmutableArray.Create($"@{responseFile}"));

            TestApplicationSettings settings =
                MicrosoftTestingPlatformTestCommand.GetEffectiveTestApplicationSettings(
                    module: null,
                    buildOptions,
                    OutputOptions.Minimal);

            settings.TestResultVisibility.Should().Be(TestResultVisibility.Passed);
            settings.SlowestTestsCount.Should().Be(7);
            settings.ShowFlakyTests.Should().BeFalse();
            settings.LegacyRetryEnabled.Should().BeTrue();
            settings.ShowStdout.Should().Be(OutputShowMode.All);
            settings.ShowStderr.Should().Be(OutputShowMode.None);
        }

        [TestMethod]
        [DataRow("invalid", "0", 0)]
        [DataRow("-1", "\"15\"", 15)]
        [DataRow("0", "15", 0)]
        [DataRow("invalid", "-1", 60)]
        public void MTPCommandResolvesSlowTestThreshold(string environment, string configuredJson, int expectedSeconds)
        {
            using var temp = new TempDirectory();
            string path = Path.Combine(temp.Path, "testconfig.json");
            File.WriteAllText(path, $$"""{"platformOptions":{"slowTestThresholdSeconds":{{configuredJson}} } }""");
            BuildOptions options = CreateBuildOptions([], configFilePath: path) with
            {
                EnvironmentVariables = new Dictionary<string, string> { ["MTP_PROGRESS_SLOW_TEST_SECONDS"] = environment },
            };

            var settings = MicrosoftTestingPlatformTestCommand.GetEffectiveTestApplicationSettings(null, options, OutputOptions.Normal);

            settings.SlowTestThreshold.Should().Be(TimeSpan.FromSeconds(expectedSeconds));
        }

        [TestMethod]
        public void MTPCommandReadsReporterOptionsFromConfigurationFile()
        {
            using var temp = new TempDirectory();
            string configurationFile = Path.Combine(temp.Path, "reporter.testconfig.json");
            File.WriteAllText(
                configurationFile,
                """
                {
                  "commandLineOptions": {
                    "show-test-results": ["passed", "skipped"],
                    "show-slowest-tests": 5,
                    "show-flaky-tests": "off",
                    "retry-failed-tests": true,
                    "show-stdout": "all",
                    "show-stderr": "none"
                  }
                }
                """);
            BuildOptions buildOptions = CreateBuildOptions(
                [],
                configFilePath: configurationFile);

            TestApplicationSettings settings =
                MicrosoftTestingPlatformTestCommand.GetEffectiveTestApplicationSettings(
                    module: null,
                    buildOptions,
                    OutputOptions.Minimal);

            settings.TestResultVisibility.Should().Be(
                TestResultVisibility.Passed | TestResultVisibility.Skipped);
            settings.SlowestTestsCount.Should().Be(5);
            settings.ShowFlakyTests.Should().BeFalse();
            settings.LegacyRetryEnabled.Should().BeTrue();
            settings.ShowStdout.Should().Be(OutputShowMode.All);
            settings.ShowStderr.Should().Be(OutputShowMode.None);
        }

        [TestMethod]
        [DataRow(new string[0], (int)OutputShowMode.Failed, (int)OutputShowMode.Failed)]
        [DataRow(new[] { "--show-stdout", "All" }, (int)OutputShowMode.All, (int)OutputShowMode.Failed)]
        [DataRow(new[] { "--show-stderr", "NoNe" }, (int)OutputShowMode.Failed, (int)OutputShowMode.None)]
        [DataRow(new[] { "--show-stdout=none", "--show-stderr:all" }, (int)OutputShowMode.None, (int)OutputShowMode.All)]
        public void MTPCommandResolvesCapturedOutputModes(string[] arguments, int stdoutMode, int stderrMode)
        {
            TestApplicationSettings settings =
                MicrosoftTestingPlatformTestCommand.GetEffectiveTestApplicationSettings(
                    module: null,
                    CreateBuildOptions([.. arguments]),
                    OutputOptions.Detailed);

            settings.ShowStdout.Should().Be((OutputShowMode)stdoutMode);
            settings.ShowStderr.Should().Be((OutputShowMode)stderrMode);
        }

        [TestMethod]
        [DataRow("commandLineOptions")]
        [DataRow("commandLineOptionDefaults")]
        public void MTPCommandReadsCapturedOutputFromConfiguration(string propertyName)
        {
            using var temp = new TempDirectory();
            string configurationFile = Path.Combine(temp.Path, "output.testconfig.json");
            File.WriteAllText(
                configurationFile,
                $$"""
                {
                  "{{propertyName}}": {
                    "show-stdout": ["all"],
                    "show-stderr": ["none"]
                  }
                }
                """);

            TestApplicationSettings settings =
                MicrosoftTestingPlatformTestCommand.GetEffectiveTestApplicationSettings(
                    module: null,
                    CreateBuildOptions([], configFilePath: configurationFile),
                    OutputOptions.Detailed);

            settings.ShowStdout.Should().Be(OutputShowMode.All);
            settings.ShowStderr.Should().Be(OutputShowMode.None);
        }

        [TestMethod]
        public void MTPCommandEmptyConfigurationArrayDoesNotEnableRetry()
        {
            using var temp = new TempDirectory();
            string configurationFile = Path.Combine(temp.Path, "reporter.testconfig.json");
            File.WriteAllText(
                configurationFile,
                """
                {
                  "commandLineOptions": {
                    "retry-failed-tests": []
                  }
                }
                """);
            BuildOptions buildOptions = CreateBuildOptions(
                [],
                configFilePath: configurationFile);

            TestApplicationSettings settings =
                MicrosoftTestingPlatformTestCommand.GetEffectiveTestApplicationSettings(
                    module: null,
                    buildOptions,
                    OutputOptions.Normal);

            settings.LegacyRetryEnabled.Should().BeFalse();
        }

        [TestMethod]
        public void MTPCommandReadsShowTestResultsFromConfigurationDefaults()
        {
            using var temp = new TempDirectory();
            string configurationFile = Path.Combine(temp.Path, "reporter-defaults.testconfig.json");
            File.WriteAllText(
                configurationFile,
                """
                {
                  "commandLineOptionDefaults": {
                    "show-test-results": ["failed"]
                  }
                }
                """);
            BuildOptions buildOptions = CreateBuildOptions(
                [],
                configFilePath: configurationFile);

            TestApplicationSettings settings =
                MicrosoftTestingPlatformTestCommand.GetEffectiveTestApplicationSettings(
                    module: null,
                    buildOptions,
                    OutputOptions.Detailed);

            settings.TestResultVisibility.Should().Be(TestResultVisibility.Failed);
            settings.SlowestTestsCount.Should().Be(0);
        }

        [TestMethod]
        public void MTPCommandReadsOutputPresetFromConfigurationFile()
        {
            using var temp = new TempDirectory();
            string configurationFile = Path.Combine(temp.Path, "output.testconfig.json");
            File.WriteAllText(
                configurationFile,
                """
                {
                  "commandLineOptions": {
                    "output": "detailed"
                  }
                }
                """);
            BuildOptions buildOptions = CreateBuildOptions(
                [],
                configFilePath: configurationFile);

            TestApplicationSettings settings =
                MicrosoftTestingPlatformTestCommand.GetEffectiveTestApplicationSettings(
                    module: null,
                    buildOptions,
                    OutputOptions.Minimal);

            settings.TestResultVisibility.Should().Be(TestResultVisibility.All);
        }

        [TestMethod]
        public void MTPCommandExplicitOutputPresetOverridesConfigurationFile()
        {
            using var temp = new TempDirectory();
            string configurationFile = Path.Combine(temp.Path, "output.testconfig.json");
            File.WriteAllText(
                configurationFile,
                """
                {
                  "commandLineOptions": {
                    "output": "detailed"
                  }
                }
                """);
            BuildOptions buildOptions = CreateBuildOptions(
                [],
                configFilePath: configurationFile);

            TestApplicationSettings settings =
                MicrosoftTestingPlatformTestCommand.GetEffectiveTestApplicationSettings(
                    module: null,
                    buildOptions,
                    OutputOptions.Minimal,
                    outputOptionSpecified: true);

            settings.TestResultVisibility.Should().Be(TestResultVisibility.Failed);
        }

        [TestMethod]
        public void MTPCommandReporterArgumentsOverrideConfigurationFile()
        {
            using var temp = new TempDirectory();
            string configurationFile = Path.Combine(temp.Path, "reporter.testconfig.json");
            File.WriteAllText(
                configurationFile,
                """
                {
                  "commandLineOptions": {
                    "show-test-results": ["passed"],
                    "show-slowest-tests": 5,
                    "show-flaky-tests": "off",
                    "show-stdout": "all",
                    "show-stderr": "none"
                  }
                }
                """);
            BuildOptions buildOptions = CreateBuildOptions(
                ImmutableArray.Create(
                    "--show-test-results", "failed",
                    "--show-slowest-tests", "2",
                    "--show-flaky-tests", "on",
                    "--show-stdout", "none",
                    "--show-stderr", "all"),
                configFilePath: configurationFile);

            TestApplicationSettings settings =
                MicrosoftTestingPlatformTestCommand.GetEffectiveTestApplicationSettings(
                    module: null,
                    buildOptions,
                    OutputOptions.Detailed);

            settings.TestResultVisibility.Should().Be(TestResultVisibility.Failed);
            settings.SlowestTestsCount.Should().Be(2);
            settings.ShowFlakyTests.Should().BeTrue();
            settings.ShowStdout.Should().Be(OutputShowMode.None);
            settings.ShowStderr.Should().Be(OutputShowMode.All);
        }

        [TestMethod]
        public void MTPCommandReadsReporterOptionsFromModuleAndLaunchProfileArguments()
        {
            BuildOptions buildOptions = CreateBuildOptions([]);
            var launchProfile = new ProjectLaunchProfile
            {
                CommandLineArgs = "--show-slowest-tests 4 --show-flaky-tests off --show-stderr all",
                EnvironmentVariables = ImmutableDictionary<string, string>.Empty,
            };
            var module = new TestModule(
                new RunProperties(
                    "dotnet",
                    "exec tests.dll --show-test-results passed --show-stdout none",
                    Directory.GetCurrentDirectory()),
                ProjectFullPath: "tests.csproj",
                TargetFramework: "net11.0",
                IsTestingPlatformApplication: true,
                LaunchSettings: launchProfile,
                TargetPath: "tests.dll",
                DotnetRootArchVariableName: null,
                EnvironmentVariables: ImmutableDictionary<string, string>.Empty);

            TestApplicationSettings settings =
                MicrosoftTestingPlatformTestCommand.GetEffectiveTestApplicationSettings(
                    module,
                    buildOptions,
                    OutputOptions.Minimal);

            settings.TestResultVisibility.Should().Be(TestResultVisibility.Passed);
            settings.SlowestTestsCount.Should().Be(4);
            settings.ShowFlakyTests.Should().BeFalse();
            settings.ShowStdout.Should().Be(OutputShowMode.None);
            settings.ShowStderr.Should().Be(OutputShowMode.All);
        }

        [TestMethod]
        public void MTPCommandReadsOutputPresetFromModuleArguments()
        {
            BuildOptions buildOptions = CreateBuildOptions([]);
            var module = new TestModule(
                new RunProperties(
                    "dotnet",
                    "exec tests.dll --output detailed",
                    Directory.GetCurrentDirectory()),
                ProjectFullPath: "tests.csproj",
                TargetFramework: "net11.0",
                IsTestingPlatformApplication: true,
                LaunchSettings: null,
                TargetPath: "tests.dll",
                DotnetRootArchVariableName: null,
                EnvironmentVariables: ImmutableDictionary<string, string>.Empty);

            TestApplicationSettings settings =
                MicrosoftTestingPlatformTestCommand.GetEffectiveTestApplicationSettings(
                    module,
                    buildOptions,
                    OutputOptions.Minimal);

            settings.TestResultVisibility.Should().Be(TestResultVisibility.All);
        }

        [TestMethod]
        [DataRow(0, true, (int)TestRunCancellationReason.None, 3)]
        [DataRow(8, true, (int)TestRunCancellationReason.None, 3)]
        [DataRow(0, false, (int)TestRunCancellationReason.MaximumFailedTests, 13)]
        [DataRow(0, false, (int)TestRunCancellationReason.Timeout, 3)]
        [DataRow(2, false, (int)TestRunCancellationReason.None, 2)]
        public void MTPCommandMapsCancellationToTheExpectedExitCode(
            int originalExitCode,
            bool ctrlCRequested,
            int cancellationReason,
            int expectedExitCode)
        {
            MicrosoftTestingPlatformTestCommand.GetCancellationExitCode(
                originalExitCode,
                ctrlCRequested,
                (TestRunCancellationReason)cancellationReason).Should().Be(expectedExitCode);
        }

        [TestMethod]
        public void MTPCommandReevaluatesCtrlCAfterPostProcessing()
        {
            int exitCodeBeforePostProcessing =
                MicrosoftTestingPlatformTestCommand.GetCancellationExitCode(
                    MtpExitCode.Success,
                    ctrlCRequested: false,
                    TestRunCancellationReason.None);

            int exitCodeAfterPostProcessing =
                MicrosoftTestingPlatformTestCommand.GetCancellationExitCode(
                    exitCodeBeforePostProcessing,
                    ctrlCRequested: true,
                    TestRunCancellationReason.None);

            exitCodeAfterPostProcessing.Should().Be(MtpExitCode.TestSessionAborted);
        }

        [TestMethod]
        [ResourceLock(WellKnownResources.EnvironmentVariables)]
        public void MTPCommandRejectsCollectTestMapWithMinimumExpectedTests()
        {
            WithAffectedTestsFeature(enabled: true, () =>
            {
                var command = new TestCommandDefinition.MicrosoftTestingPlatform();
                var parseResult = command.Parse(["--collect-test-map", "--minimum-expected-tests", "1"]);

                parseResult.Errors.Should().ContainSingle()
                    .Which.Message.Should().Contain("--minimum-expected-tests");
            });
        }

        [TestMethod]
        [DataRow("foo")]
        [DataRow("JSON")]
        [DataRow("TEXT")]
        public void MTPCommandRejectsInvalidListTestsFormatValue(string format)
        {
            var command = new TestCommandDefinition.MicrosoftTestingPlatform();
            var parseResult = command.Parse(["--list-tests", format]);

            // Accepted values are constrained to the lowercase 'text'/'json' keys matching MTP.
            parseResult.Errors.Should().NotBeEmpty();
        }

        [TestMethod]
        [DataRow(null, nameof(ResultsDirectoryLayout.Flat), false)]
        [DataRow("flat", nameof(ResultsDirectoryLayout.Flat), true)]
        [DataRow("per-module", nameof(ResultsDirectoryLayout.PerModule), true)]
        public void MTPCommandParsesResultsDirectoryLayout(string? value, string expected, bool expectedSpecified)
        {
            var command = new TestCommandDefinition.MicrosoftTestingPlatform();
            var parseResult = value is null
                ? command.Parse([])
                : command.Parse(["--results-directory-layout", value]);

            parseResult.Errors.Should().BeEmpty();
            PathOptions pathOptions = MSBuildUtility.GetBuildOptions(parseResult).PathOptions;
            pathOptions.ResultsDirectoryLayout.ToString().Should().Be(expected);
            pathOptions.ResultsDirectoryLayoutSpecified.Should().Be(expectedSpecified);
        }

        [TestMethod]
        public void MTPCommandRejectsInvalidResultsDirectoryLayout()
        {
            var command = new TestCommandDefinition.MicrosoftTestingPlatform();
            var parseResult = command.Parse(["--results-directory-layout", "invalid"]);

            parseResult.Errors.Should().NotBeEmpty();
        }

        private static BuildOptions CreateBuildOptions(
            ImmutableArray<string> testApplicationArguments,
            string? configFilePath = null)
            => new(
                new PathOptions(
                    ProjectOrSolutionPath: null,
                    SolutionPath: null,
                    TestModules: null,
                    ResultsDirectoryPath: null,
                    ResultsDirectoryLayout.Flat,
                    ConfigFilePath: configFilePath,
                    DiagnosticOutputDirectoryPath: null),
                HasNoRestore: false,
                HasNoBuild: false,
                Verbosity: null,
                NoLaunchProfile: false,
                NoLaunchProfileArguments: false,
                testApplicationArguments,
                MSBuildArgs: [],
                Device: null,
                ListDevices: false,
                EnvironmentVariables: ImmutableDictionary<string, string>.Empty);

        [TestMethod]
        public void DllDetectionShouldExcludeRunArgumentsAndGlobalProperties()
        {
            var parseResult = Parser.Parse("""test -p:"RunConfig=abd.dll" -- RunConfig=abd.dll -p:"RunConfig=abd.dll" --results-directory hey.dll""");
            var args = parseResult.GetArguments();

            (args, string[] settings) = TestCommand.SeparateSettingsFromArgs(args);
            int settingsCount = TestCommand.GetSettingsCount(settings);
            settingsCount.Should().Be(4);

            // Our unmatched tokens for this test case are only the settings (after the `--`).
            Assert.HasCount(settingsCount, parseResult.UnmatchedTokens);

            Assert.AreEqual("--", settings[0]);
            Assert.AreEqual(settings.Length, settingsCount + 1);
            for (int i = 1; i <= settingsCount; i++)
            {
                Assert.AreEqual(settings[^i], parseResult.UnmatchedTokens[^i]);
            }

            TestCommand.ContainsBuiltTestSources(parseResult, settingsCount).Should().Be(false);
        }

        [TestMethod]
        public void DllDetectionShouldBeTrueWhenPresentAloneEvenIfDuplicatedInSettings()
        {
            var parseResult = Parser.Parse("""test abd.dll -- abd.dll""");
            var args = parseResult.GetArguments();

            (args, string[] settings) = TestCommand.SeparateSettingsFromArgs(args);
            int settingsCount = TestCommand.GetSettingsCount(settings);
            settingsCount.Should().Be(1);

            // Our unmatched tokens here are all the settings, plus the abd.dll before the `--`.
            Assert.HasCount(settingsCount + 1, parseResult.UnmatchedTokens);

            Assert.AreEqual("--", settings[0]);
            Assert.AreEqual(settings.Length, settingsCount + 1);
            for (int i = 1; i <= settingsCount; i++)
            {
                Assert.AreEqual(settings[^i], parseResult.UnmatchedTokens[^i]);
            }

            TestCommand.ContainsBuiltTestSources(parseResult, settingsCount).Should().Be(true);
        }

        [TestMethod]
        [DataRow("abd.dll", true)]
        [DataRow("abd.dll --", true)]
        [DataRow("-dl:abd.dll", false)]
        [DataRow("-dl:abd.dll --", false)]
        [DataRow("-abcd:abd.dll", false)]
        [DataRow("-abcd:abd.dll --", false)]
        [DataRow("-p:abd.dll", false)]
        [DataRow("-p:abd.dll --", false)]
        public void DllDetectionShouldWorkWhenNoSettings(string testArgs, bool expectedContainsBuiltTestSource)
        {
            var parseResult = Parser.Parse($"test {testArgs}");
            var args = parseResult.GetArguments();

            (args, string[] settings) = TestCommand.SeparateSettingsFromArgs(args);
            int settingsCount = TestCommand.GetSettingsCount(settings);
            settingsCount.Should().Be(0);
            TestCommand.ContainsBuiltTestSources(parseResult, settingsCount).Should().Be(expectedContainsBuiltTestSource);
        }

        [TestMethod]
        public void Create_WhenGlobalJsonIsEmpty_FallsBackToVSTestInsteadOfThrowing()
        {
            using var temp = new TempDirectory();
            File.WriteAllText(Path.Combine(temp.Path, "global.json"), string.Empty);

            var command = TestCommandDefinition.Create(temp.Path, testRunnerEnvironmentValue: null);

            command.Should().BeOfType<TestCommandDefinition.VSTest>(
                "an empty global.json must not crash the CLI parser (regression for https://github.com/dotnet/sdk/issues/52384)");
        }

        private static void WithAffectedTestsFeature(bool enabled, Action action)
        {
            const string variable = TestCommandDefinition.MicrosoftTestingPlatform.EnableAffectedTestsEnvironmentVariable;
            string? previousValue = Environment.GetEnvironmentVariable(variable);
            try
            {
                Environment.SetEnvironmentVariable(variable, enabled ? "1" : null);
                action();
            }
            finally
            {
                Environment.SetEnvironmentVariable(variable, previousValue);
            }
        }

        [TestMethod]
        public void Create_WhenGlobalJsonIsMalformed_FallsBackToVSTestInsteadOfThrowing()
        {
            using var temp = new TempDirectory();
            File.WriteAllText(Path.Combine(temp.Path, "global.json"), "{ this is not valid json");

            var command = TestCommandDefinition.Create(temp.Path, testRunnerEnvironmentValue: null);

            command.Should().BeOfType<TestCommandDefinition.VSTest>();
        }

        [TestMethod]
        public void Create_WhenGlobalJsonHasMtpRunner_ReturnsMicrosoftTestingPlatform()
        {
            using var temp = new TempDirectory();
            File.WriteAllText(
                Path.Combine(temp.Path, "global.json"),
                """{ "test": { "runner": "Microsoft.Testing.Platform" } }""");

            var command = TestCommandDefinition.Create(temp.Path, testRunnerEnvironmentValue: null);

            command.Should().BeOfType<TestCommandDefinition.MicrosoftTestingPlatform>();
        }

        [TestMethod]
        public void Create_WhenGlobalJsonHasUnknownRunner_StillThrowsInvalidOperation()
        {
            // The "unknown runner" failure is intentional user-facing feedback for a typo in a
            // well-formed global.json and is preserved by the fix for #52384 (which only relaxes
            // the unreadable/malformed cases).
            using var temp = new TempDirectory();
            File.WriteAllText(
                Path.Combine(temp.Path, "global.json"),
                """{ "test": { "runner": "definitely-not-a-real-runner" } }""");

            // Pass an explicit null env value so the test cannot be silently disabled by a
            // DOTNET_TEST_RUNNER value that happens to be set in the developer/CI environment.
            Action act = () => TestCommandDefinition.Create(temp.Path, testRunnerEnvironmentValue: null);

            act.Should().Throw<InvalidOperationException>()
                .WithMessage("*definitely-not-a-real-runner*");
        }

        [TestMethod]
        public void Create_WhenEnvironmentVariableIsMtp_ReturnsMicrosoftTestingPlatform()
        {
            using var temp = new TempDirectory();

            var command = TestCommandDefinition.Create(temp.Path, "Microsoft.Testing.Platform");

            command.Should().BeOfType<TestCommandDefinition.MicrosoftTestingPlatform>(
                "DOTNET_TEST_RUNNER=Microsoft.Testing.Platform should select MTP without requiring a global.json (#51505).");
        }

        [TestMethod]
        public void Create_WhenEnvironmentVariableIsVSTest_ReturnsVSTest()
        {
            using var temp = new TempDirectory();

            var command = TestCommandDefinition.Create(temp.Path, "VSTest");

            command.Should().BeOfType<TestCommandDefinition.VSTest>();
        }

        [TestMethod]
        public void Create_EnvironmentVariableMatchIsCaseInsensitive()
        {
            using var temp = new TempDirectory();

            var command = TestCommandDefinition.Create(temp.Path, "microsoft.testing.platform");

            command.Should().BeOfType<TestCommandDefinition.MicrosoftTestingPlatform>();
        }

        [TestMethod]
        [DataRow(" VSTest ")]
        [DataRow("\tVSTest\n")]
        public void Create_TrimsWhitespaceAroundEnvironmentVariableValue_VSTest(string envValue)
        {
            using var temp = new TempDirectory();

            var command = TestCommandDefinition.Create(temp.Path, envValue);

            command.Should().BeOfType<TestCommandDefinition.VSTest>(
                "shell/editor mishaps that surround the env var with whitespace must not silently change the selected runner.");
        }

        [TestMethod]
        [DataRow(" Microsoft.Testing.Platform ")]
        [DataRow("\tMicrosoft.Testing.Platform\n")]
        public void Create_TrimsWhitespaceAroundEnvironmentVariableValue_MTP(string envValue)
        {
            using var temp = new TempDirectory();

            var command = TestCommandDefinition.Create(temp.Path, envValue);

            command.Should().BeOfType<TestCommandDefinition.MicrosoftTestingPlatform>();
        }

        [TestMethod]
        public void Create_EnvironmentVariableTakesPrecedenceOverGlobalJson_MtpOverridesVSTest()
        {
            using var temp = new TempDirectory();
            File.WriteAllText(
                Path.Combine(temp.Path, "global.json"),
                """{ "test": { "runner": "VSTest" } }""");

            var command = TestCommandDefinition.Create(temp.Path, "Microsoft.Testing.Platform");

            command.Should().BeOfType<TestCommandDefinition.MicrosoftTestingPlatform>(
                "DOTNET_TEST_RUNNER should override the runner configured in global.json (#51505).");
        }

        [TestMethod]
        public void Create_EnvironmentVariableTakesPrecedenceOverGlobalJson_VSTestOverridesMtp()
        {
            using var temp = new TempDirectory();
            File.WriteAllText(
                Path.Combine(temp.Path, "global.json"),
                """{ "test": { "runner": "Microsoft.Testing.Platform" } }""");

            var command = TestCommandDefinition.Create(temp.Path, "VSTest");

            command.Should().BeOfType<TestCommandDefinition.VSTest>(
                "DOTNET_TEST_RUNNER should override the runner configured in global.json (#51505).");
        }

        [TestMethod]
        [DataRow(null)]
        [DataRow("")]
        [DataRow("   ")]
        public void Create_WhenEnvironmentVariableIsEmptyOrWhitespace_FallsBackToGlobalJson(string? envValue)
        {
            using var temp = new TempDirectory();
            File.WriteAllText(
                Path.Combine(temp.Path, "global.json"),
                """{ "test": { "runner": "Microsoft.Testing.Platform" } }""");

            var command = TestCommandDefinition.Create(temp.Path, envValue);

            command.Should().BeOfType<TestCommandDefinition.MicrosoftTestingPlatform>(
                "an unset or whitespace-only DOTNET_TEST_RUNNER must not block the global.json runner from being honored.");
        }

        [TestMethod]
        public void Create_WhenEnvironmentVariableIsUnknown_FallsBackToGlobalJson()
        {
            // An unrecognized DOTNET_TEST_RUNNER value must NOT throw — TestCommandDefinition.Create
            // is invoked during CLI parser construction (i.e. for every `dotnet ...` invocation,
            // including `dotnet --version` and `dotnet build`). A stale or mistyped env var that
            // a user inadvertently left set must not crash every command on the box.
            using var temp = new TempDirectory();
            File.WriteAllText(
                Path.Combine(temp.Path, "global.json"),
                """{ "test": { "runner": "Microsoft.Testing.Platform" } }""");

            var command = TestCommandDefinition.Create(temp.Path, "definitely-not-a-real-runner");

            command.Should().BeOfType<TestCommandDefinition.MicrosoftTestingPlatform>(
                "an unrecognized env var value should be ignored so the global.json runner still wins.");
        }

        [TestMethod]
        public void Create_WhenEnvironmentVariableIsUnknownAndNoGlobalJson_DefaultsToVSTest()
        {
            using var temp = new TempDirectory();

            var command = TestCommandDefinition.Create(temp.Path, "definitely-not-a-real-runner");

            command.Should().BeOfType<TestCommandDefinition.VSTest>(
                "with no other configuration, an unrecognized env var value should fall back to the default runner instead of crashing the CLI.");
        }

        [TestMethod]
        public void Create_ValidEnvironmentVariableShieldsInvalidGlobalJson()
        {
            // When DOTNET_TEST_RUNNER is set to a recognized runner, it must take precedence
            // and prevent the throw that would otherwise come from an invalid global.json
            // runner name. This is the key escape hatch: a user with a broken global.json can
            // unblock themselves by setting the env var instead of editing the repo config.
            using var temp = new TempDirectory();
            File.WriteAllText(
                Path.Combine(temp.Path, "global.json"),
                """{ "test": { "runner": "definitely-not-a-real-runner" } }""");

            var command = TestCommandDefinition.Create(temp.Path, "Microsoft.Testing.Platform");

            command.Should().BeOfType<TestCommandDefinition.MicrosoftTestingPlatform>(
                "a valid DOTNET_TEST_RUNNER should shield users from an unsupported runner name in global.json.");
        }

        private sealed class TempDirectory : IDisposable
        {
            public string Path { get; } = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                "TestCommandDefinitionTests_" + Guid.NewGuid().ToString("N"));

            public TempDirectory() => Directory.CreateDirectory(Path);

            public void Dispose()
            {
                try
                {
                    Directory.Delete(Path, recursive: true);
                }
                catch
                {
                    // best-effort cleanup
                }
            }
        }
    }
}
