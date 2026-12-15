// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.DotNet.Cli.Commands.Hidden.Complete;
using Microsoft.DotNet.Cli.NuGetPackageDownloader;

namespace Microsoft.DotNet.Tests.Commands
{
    [TestClass]
    public class CompleteCommandTests : SdkTest
    {
        public CompleteCommandTests()
        {
        }

        [TestMethod]
        public void GivenOnlyDotnetItSuggestsTopLevelCommandsAndOptions()
        {
            var expected = new[] {
                "--diagnostics",
                "--help",
                "--info",
                "--list-runtimes",
                "--list-sdks",
                "--version",
                "-?",
                "-d",
                "-h",
                "/?",
                "/h",
                "build",
                "build-server",
                "clean",
                "completions",
                "format",
                "sdk",
                "fsi",
                "help",
                "msbuild",
                "new",
                "nuget",
                "pack",
                "package",
                "project",
                "publish",
                "reference",
                "restore",
                "run",
                "sln",
                "solution",
                "store",
                "test",
                "tool",
                "vstest",
                "workload"
            };

            var reporter = new BufferedReporter();
            CompleteCommand.RunWithReporter(new[] { "dotnet " }, reporter).Should().Be(0);
            reporter.Lines.OrderBy(c => c).Should().Equal(expected.OrderBy(c => c));
        }

        [TestMethod]
        public void GivenASlashItSuggestsTopLevelOptions()
        {
            var expected = new[] {
                "--diagnostics",
                "--help",
                "--info",
                "--list-runtimes",
                "--list-sdks",
                "--version",
                "-?",
                "-d",
                "-h",
                "build-server", // These should be removed when completion is based on "starts with" rather than "contains".
                                // See https://github.com/dotnet/cli/issues/8958.
            };

            var reporter = new BufferedReporter();
            CompleteCommand.RunWithReporter(new[] { "dotnet -" }, reporter).Should().Be(0);
            reporter.Lines.OrderBy(c => c).Should().Equal(expected.OrderBy(c => c));
        }

        // this test in helix errors accessing the template hive  but this test doesn't work with the ephemeral hive
        [TestMethod]
        [OSCondition(OperatingSystems.Windows)]
        public void GivenNewCommandItDisplaysCompletions()
        {
            var expected = new[] {
                "--help",
                "-?",
                "-h",
                "/?",
                "/h",
                "install",
                "list",
                "search",
                "uninstall",
                "update"
            };

            var reporter = new BufferedReporter();
            CompleteCommand.RunWithReporter(new[] { "dotnet new " }, reporter).Should().Be(0);
            reporter.Lines.OrderBy(c => c).Should().Contain(expected.OrderBy(c => c));
        }

        [TestMethod]
        public void GivenNuGetCommandItDisplaysCompletions()
        {
            var expected = new[] {
                "--help",
                "--verbosity",
                "--version",
                "-?",
                "-h",
                "-v",
                "/?",
                "/h",
                "delete",
                "locals",
                "push",
                "verify",
                "trust",
                "sign",
                "why"
            };

            var reporter = new BufferedReporter();
            CompleteCommand.RunWithReporter(new[] { "dotnet nuget " }, reporter).Should().Be(0);
            reporter.Lines.OrderBy(c => c).Should().Equal(expected.OrderBy(c => c));
        }

        [TestMethod]
        public void GivenNuGetDeleteCommandItDisplaysCompletions()
        {
            var expected = new[] {
                "--api-key",
                "--force-english-output",
                "--help",
                "--no-service-endpoint",
                "--non-interactive",
                "--source",
                "--interactive",
                "-?",
                "-h",
                "-k",
                "-s",
                "/?",
                "/h",
            };

            var reporter = new BufferedReporter();
            CompleteCommand.RunWithReporter(new[] { "dotnet nuget delete " }, reporter).Should().Be(0);
            reporter.Lines.OrderBy(c => c).Should().Equal(expected.OrderBy(c => c));
        }

        [TestMethod]
        public void GivenNuGetLocalsCommandItDisplaysCompletions()
        {
            var expected = new[] {
                "--clear",
                "--force-english-output",
                "--help",
                "--list",
                "-?",
                "-c",
                "-h",
                "-l",
                "/?",
                "/h",
                "all",
                "global-packages",
                "http-cache",
                "temp",
                "plugins-cache"
            };

            var reporter = new BufferedReporter();
            CompleteCommand.RunWithReporter(new[] { "dotnet nuget locals " }, reporter).Should().Be(0);
            reporter.Lines.OrderBy(c => c).Should().Equal(expected.OrderBy(c => c));
        }

        [TestMethod]
        public void GivenNuGetPushCommandItDisplaysCompletions()
        {
            var expected = new[] {
                "--api-key",
                "--configfile",
                "--disable-buffering",
                "--force-english-output",
                "--help",
                "--no-service-endpoint",
                "--no-symbols",
                "--skip-duplicate",
                "--source",
                "--symbol-api-key",
                "--symbol-source",
                "--timeout",
                "--interactive",
                "-?",
                "-d",
                "-h",
                "-k",
                "-n",
                "-s",
                "-sk",
                "-ss",
                "-t",
                "/?",
                "/h",
            };

            var reporter = new BufferedReporter();
            CompleteCommand.RunWithReporter(new[] { "dotnet nuget push " }, reporter).Should().Be(0);
            reporter.Lines.OrderBy(c => c).Should().Equal(expected.OrderBy(c => c));
        }

        [TestMethod]
        public void GivenNuGetVerifyCommandItDisplaysCompletions()
        {
            var expected = new[] {
                "--all",
                "--certificate-fingerprint",
                "--verbosity",
                "--help",
                "-v",
                "-?",
                "-h",
                "/?",
                "/h",
            };

            var reporter = new BufferedReporter();
            CompleteCommand.RunWithReporter(new[] { "dotnet nuget verify " }, reporter).Should().Be(0);
            reporter.Lines.OrderBy(c => c).Should().Equal(expected.OrderBy(c => c));
        }

        [TestMethod]
        public void GivenNuGetTrustCommandItDisplaysCompletions()
        {
            var expected = new[] {
                "--configfile",
                "--verbosity",
                "--help",
                "-v",
                "-?",
                "-h",
                "/?",
                "/h",
                "author",
                "certificate",
                "list",
                "remove",
                "repository",
                "source",
                "sync"
            };

            var reporter = new BufferedReporter();
            CompleteCommand.RunWithReporter(new[] { "dotnet nuget trust " }, reporter).Should().Be(0);
            reporter.Lines.OrderBy(c => c).Should().Equal(expected.OrderBy(c => c));
        }

        [TestMethod]
        public void GivenNuGetSignCommandItDisplaysCompletions()
        {
            var expected = new[] {
                "--certificate-fingerprint",
                "--certificate-path",
                "--certificate-store-name",
                "--certificate-store-location",
                "--certificate-subject-name",
                "--certificate-password",
                "--hash-algorithm",
                "--timestamper",
                "--timestamp-hash-algorithm",
                "--verbosity",
                "--output",
                "--overwrite",
                "-o",
                "--help",
                "-v",
                "-?",
                "-h",
                "/?",
                "/h"
            };

            var reporter = new BufferedReporter();
            CompleteCommand.RunWithReporter(new[] { "dotnet nuget sign " }, reporter).Should().Be(0);
            reporter.Lines.OrderBy(c => c).Should().Equal(expected.OrderBy(c => c));
        }

        [TestMethod]
        public void GivenNuGetWhyCommandItDisplaysCompletions()
        {
            var expected = new[] {
                "--framework",
                "--help",
                "-?",
                "-f",
                "-h",
                "/?",
                "/h"
            };

            var reporter = new BufferedReporter();
            CompleteCommand.RunWithReporter(new[] { "dotnet nuget why " }, reporter).Should().Be(0);
            reporter.Lines.OrderBy(c => c).Should().Equal(expected.OrderBy(c => c));
        }

        [TestMethod]
        public void GivenDotnetAddPackWithPosition()
        {
            var expected = new[] {
                "package"
            };

            var reporter = new BufferedReporter();
            CompleteCommand.RunWithReporter(GetArguments("dotnet add pack$ abc"), reporter).Should().Be(0);
            reporter.Lines.OrderBy(c => c).Should().Equal(expected.OrderBy(c => c));
        }

        [TestMethod]
        public void GivenDotnetToolInWithPosition()
        {
            var expected = new[] {
                "install",
                "uninstall",
            };

            var reporter = new BufferedReporter();
            CompleteCommand.RunWithReporter(GetArguments("dotnet tool in$ abc"), reporter).Should().Be(0);
            reporter.Lines.OrderBy(c => c).Should().Equal(expected.OrderBy(c => c));
        }

        [TestMethod]
        [DataRow("build")]
        [DataRow("reference add")]
        public void CompletesTargetFrameworkNamesWithoutEvaluatingAliases(string command)
        {
            var testDirectory = TestAssetsManager.CreateTestDirectory(identifier: command).Path;
            File.WriteAllText(Path.Combine(testDirectory, "App.csproj"), $"""
                <Project Sdk="Microsoft.NET.Sdk">
                    <PropertyGroup>
                        <TargetFrameworks>{ToolsetInfo.CurrentTargetFramework};PortableLib;portablelib</TargetFrameworks>
                    </PropertyGroup>
                    <Import Project="UnavailableAlias.targets" Condition="'$(TargetFramework)' == 'PortableLib'" />
                </Project>
                """);

            var result = new DotnetCommand(Log, "complete", $"dotnet {command} --framework ")
                .WithWorkingDirectory(testDirectory)
                .Execute();

            result.Should().Pass();
            result.StdErr.Should().BeEmpty();
            result.StdOut!.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries)
                .Should().BeEquivalentTo([ToolsetInfo.CurrentTargetFramework, "PortableLib"]);
        }

        [TestMethod]
        // CurrentDirectory and CliCompletionsTimeout are process-wide and are used by code that cannot participate in a resource lock.
        [DoNotParallelize]
        public void CompletesNugetPackageIds()
        {
            var testAsset = TestAssetsManager.CopyTestAsset("NugetCompletion").WithSource();
            var originalTimeout = NuGetPackageDownloader.CliCompletionsTimeout;

            string[] expected = ["Newtonsoft.Json"];
            var reporter = new BufferedReporter();
            var currentDirectory = Directory.GetCurrentDirectory();
            try
            {
                NuGetPackageDownloader.CliCompletionsTimeout = TimeSpan.FromDays(1);
                Directory.SetCurrentDirectory(testAsset.Path);
                CompleteCommand.RunWithReporter(GetArguments("dotnet add package Newt$"), reporter).Should().Be(0);
                reporter.Lines.Should().Contain(expected);
            }
            finally
            {
                Directory.SetCurrentDirectory(currentDirectory);
                NuGetPackageDownloader.CliCompletionsTimeout = originalTimeout;
            }
        }

        [TestMethod]
        // CurrentDirectory and CliCompletionsTimeout are process-wide and are used by code that cannot participate in a resource lock.
        [DoNotParallelize]
        public void CompletesNugetPackageVersions()
        {
            var testAsset = TestAssetsManager.CopyTestAsset("NugetCompletion").WithSource();
            var originalTimeout = NuGetPackageDownloader.CliCompletionsTimeout;

            string knownPackage = "Newtonsoft.Json";
            string knownVersion = "13.0.1"; // not exhaustive
            var reporter = new BufferedReporter();
            var currentDirectory = Directory.GetCurrentDirectory();
            try
            {
                NuGetPackageDownloader.CliCompletionsTimeout = TimeSpan.FromDays(1);
                Directory.SetCurrentDirectory(testAsset.Path);
                CompleteCommand.RunWithReporter(GetArguments($"dotnet add package {knownPackage} --version $"), reporter).Should().Be(0);
                reporter.Lines.Should().Contain(knownVersion);
            }
            finally
            {
                Directory.SetCurrentDirectory(currentDirectory);
                NuGetPackageDownloader.CliCompletionsTimeout = originalTimeout;
            }
        }

        [TestMethod]
        // CurrentDirectory and CliCompletionsTimeout are process-wide and are used by code that cannot participate in a resource lock.
        [DoNotParallelize]
        public void CompletesNugetPackageVersionsWithStem()
        {
            var testAsset = TestAssetsManager.CopyTestAsset("NugetCompletion").WithSource();
            var originalTimeout = NuGetPackageDownloader.CliCompletionsTimeout;

            string knownPackage = "Newtonsoft.Json";
            string knownVersion = "13.0"; // not exhaustive
            string[] expectedVersions = ["13.0.1", "13.0.2", "13.0.3"]; // not exhaustive
            var reporter = new BufferedReporter();
            var currentDirectory = Directory.GetCurrentDirectory();
            try
            {
                NuGetPackageDownloader.CliCompletionsTimeout = TimeSpan.FromDays(1);
                Directory.SetCurrentDirectory(testAsset.Path);
                CompleteCommand.RunWithReporter(GetArguments($"dotnet add package {knownPackage} --version {knownVersion}$"), reporter).Should().Be(0);
                reporter.Lines.Should().Contain(expectedVersions);
                // by default only stable versions should be shown
                reporter.Lines.Should().AllSatisfy(v => v.Should().NotContain("-"));

            }
            finally
            {
                Directory.SetCurrentDirectory(currentDirectory);
                NuGetPackageDownloader.CliCompletionsTimeout = originalTimeout;
            }
        }

        [TestMethod]
        // CurrentDirectory and CliCompletionsTimeout are process-wide and are used by code that cannot participate in a resource lock.
        [DoNotParallelize]
        public void CompletesNugetPackageVersionsWithPrereleaseVersionsWhenSpecified()
        {
            var testAsset = TestAssetsManager.CopyTestAsset("NugetCompletion").WithSource();
            var originalTimeout = NuGetPackageDownloader.CliCompletionsTimeout;

            string knownPackage = "Spectre.Console";
            string knownVersion = "0.49.1";
            string[] expectedVersions = ["0.49.1", "0.49.1-preview.0.2", "0.49.1-preview.0.5"]; // exhaustive for this specific version
            var reporter = new BufferedReporter();
            var currentDirectory = Directory.GetCurrentDirectory();
            try
            {
                NuGetPackageDownloader.CliCompletionsTimeout = TimeSpan.FromDays(1);
                Directory.SetCurrentDirectory(testAsset.Path);
                CompleteCommand.RunWithReporter(GetArguments($"dotnet add package {knownPackage} --prerelease --version {knownVersion}$"), reporter).Should().Be(0);
                reporter.Lines.Should().Equal(expectedVersions);
            }
            finally
            {
                Directory.SetCurrentDirectory(currentDirectory);
                NuGetPackageDownloader.CliCompletionsTimeout = originalTimeout;
            }
        }

        /// <summary>
        /// Converts command annotated with dollar sign($) into string array with "--position" option pointing at dollar sign location.
        /// </summary>
        private string[] GetArguments(string command)
        {
            var indexOfDollar = command.IndexOf("$");
            if (indexOfDollar == -1)
            {
                throw new ArgumentException("Does not contain $", nameof(command));
            }
            return new[] { command.Replace("$", ""), "--position", indexOfDollar.ToString() };
        }
    }
}
