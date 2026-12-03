// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#nullable disable

using System.IO.Compression;
using System.Reflection;
using Microsoft.Deployment.DotNet.Releases;
using Microsoft.DotNet.Cli.Commands.Workload.Install;
using Microsoft.DotNet.Cli.Commands.Workload.Search;
using Microsoft.DotNet.Cli.NuGetPackageDownloader;
using Microsoft.DotNet.Cli.Workload.Install.Tests;
using Microsoft.Extensions.EnvironmentAbstractions;
using Microsoft.NET.Sdk.WorkloadManifestReader;
using NuGet.Versioning;

namespace Microsoft.DotNet.Cli.Workload.Search.Tests
{
    [TestClass]
    public class GivenDotnetWorkloadSearch : SdkTest
    {
        private readonly BufferedReporter _reporter;
        private readonly IEnumerable<WorkloadResolver.WorkloadInfo> _availableWorkloads =
            new List<WorkloadResolver.WorkloadInfo>()
            {
                CreateWorkloadInfo("mock-workload-1"),
                CreateWorkloadInfo("mock-workload-2"),
                CreateWorkloadInfo("mock-workload-3"),
                CreateWorkloadInfo("fake-workload-1"),
                CreateWorkloadInfo("fake-workload-2", "Fake description 2")
            };

        static WorkloadResolver.WorkloadInfo CreateWorkloadInfo(string id, string description = null)
            => new(new WorkloadId(id), description);

        public GivenDotnetWorkloadSearch()
        {
            _reporter = new BufferedReporter();
        }

        [TestMethod]
        [DataRow("--invalidArgument")]
        [DataRow("-foo bar")]
        [DataRow("notAVersion")]
        [DataRow("1.2")] // too short
        [DataRow("1.2.3.4.5")] // too long
        [DataRow("1.2-3.4")] // numbers after [-, +] don't count
        public void GivenInvalidArgumentToWorkloadSearchVersionItFailsCleanly(string argument)
        {
            _reporter.Clear();
            var parseResult = Parser.Parse($"dotnet workload search version {argument}");
            var workloadResolver = new MockWorkloadResolver(Enumerable.Empty<WorkloadResolver.WorkloadInfo>());
            var workloadResolverFactory = new MockWorkloadResolverFactory(dotnetPath: null, "9.0.100", workloadResolver);
            var command = () => new WorkloadSearchVersionsCommand(parseResult, _reporter, workloadResolverFactory);
            command.Should().Throw<CommandParsingException>()
                .WithMessage(string.Format(CommandDefinitionStrings.UnrecognizedCommandOrArgument, argument));
        }

        [TestMethod]
        public void GivenNoWorkloadsAreInstalledSearchIsEmpty()
        {
            _reporter.Clear();
            var parseResult = Parser.Parse("dotnet workload search");
            var workloadResolver = new MockWorkloadResolver(Enumerable.Empty<WorkloadResolver.WorkloadInfo>());
            var workloadResolverFactory = new MockWorkloadResolverFactory(dotnetPath: null, "6.0.100", workloadResolver);
            var command = new WorkloadSearchCommand(parseResult, _reporter, workloadResolverFactory);
            command.Execute(CancellationToken.None);

            _reporter.Lines.Count.Should().Be(4, because: "Output should have header and no values.");
        }

        [TestMethod]
        public void GivenWorkloadSearchWithComponentsItFindsHighestMatchingSet()
        {
            string workloadSet1 = @"{
""Microsoft.NET.Sdk.Android"": ""17.5.9/9.0.100"",
""Microsoft.NET.Sdk.macOS"": ""14.5.92/9.0.100""
}
";
            string workloadSet2 = @"{
""Microsoft.NET.Sdk.Android"": ""17.5.9/9.0.100"",
""Microsoft.NET.Sdk.macOS"": ""14.5.92/9.0.100""
}
";
            string workloadSet3 = @"{
""Microsoft.NET.Sdk.Android"": ""17.5.9/9.0.100"",
""Microsoft.NET.Sdk.Maui"": ""14.5.92/9.0.100""
}
";
            string workloadSet4 = @"{
""Microsoft.NET.Sdk.Android"": ""17.5.9/9.0.100"",
""Microsoft.NET.Sdk.macOS"": ""14.5.93/9.0.100""
}
";
            Dictionary<string, string> workloadSets = new()
            {
                { "9.0.100", workloadSet1 },
                { "9.0.101", workloadSet2 },
                { "9.0.102", workloadSet3 },
                { "9.0.103", workloadSet4 }
            };

            MockPackWorkloadInstaller installer = new(workloadSetContents: workloadSets);
            MockNuGetPackageDownloader nugetPackageDownloader = new(packageVersions: [new NuGetVersion("9.103.0"), new NuGetVersion("9.102.0"), new NuGetVersion("9.101.0"), new NuGetVersion("9.100.0")]);
            var parseResult = Parser.Parse("dotnet workload search version android@17.5.9 macos@14.5.92 --take 1");
            MockWorkloadResolver resolver = new(
                [new WorkloadResolver.WorkloadInfo(new WorkloadId("Microsoft.NET.Sdk.Android"), null),
                 new WorkloadResolver.WorkloadInfo(new WorkloadId("Microsoft.NET.Sdk.macOS"), null),
                 new WorkloadResolver.WorkloadInfo(new WorkloadId("Microsoft.NET.Sdk.Maui"), null)],
                getManifest: id => id.Equals(new WorkloadId("android")) ? WorkloadManifest.CreateForTests("Microsoft.NET.Sdk.Android") :
                                   id.Equals(new WorkloadId("macos")) ? WorkloadManifest.CreateForTests("Microsoft.NET.Sdk.macOS") :
                                   WorkloadManifest.CreateForTests("Microsoft.NET.Sdk.Maui"));
            var command = new WorkloadSearchVersionsCommand(parseResult, _reporter, installer: installer, nugetPackageDownloader: nugetPackageDownloader, resolver: resolver, sdkVersion: new ReleaseVersion(9, 0, 100));
            _reporter.Clear();
            command.Execute(CancellationToken.None);
            _reporter.Lines.Count.Should().Be(1);
            _reporter.Lines.Single().Should().Be("9.0.101");
        }

        [TestMethod]
        public void GivenWorkloadSearchVersionWithNuGetOptionsItPassesThemToTheDownloader()
        {
            MockPackWorkloadInstaller installer = new(workloadSetContents: new Dictionary<string, string>());
            MockNuGetPackageDownloader nugetPackageDownloader = new(packageVersions: [new NuGetVersion("9.101.0")]);
            var configFile = Path.Combine(TestAssetsManager.CreateTestDirectory().Path, "mynuget.config");
            File.WriteAllText(configFile, "<configuration />");
            var parseResult = Parser.Parse($"dotnet workload search version --source myfeed --configfile \"{configFile}\" --disable-parallel --ignore-failed-sources --no-http-cache --interactive");
            MockWorkloadResolver resolver = new(Enumerable.Empty<WorkloadResolver.WorkloadInfo>());
            var command = new WorkloadSearchVersionsCommand(parseResult, _reporter, installer: installer, nugetPackageDownloader: nugetPackageDownloader, resolver: resolver, sdkVersion: new ReleaseVersion(9, 0, 100));
            _reporter.Clear();
            command.Execute(CancellationToken.None);

            var packageSourceLocation = nugetPackageDownloader.GetLatestPackageVersionsCallParams.Should().ContainSingle().Subject.packageSourceLocation;
            packageSourceLocation.Should().NotBeNull();
            packageSourceLocation.SourceFeedOverrides.Should().ContainSingle().Which.Should().EndWith("myfeed");
            packageSourceLocation.NugetConfig.Value.Value.Should().Contain("mynuget.config");
        }

        [TestMethod]
        public void GivenWorkloadSearchVersionForASpecificVersionItDeletesTheDownloadedWorkloadSet()
        {
            var feedDirectory = TestAssetsManager.CreateTestDirectory().Path;
            CreateWorkloadSetPackage(feedDirectory, featureBand: "9.0.100", packageVersion: "9.100.0", workloadSetJson: """{ "Microsoft.NET.Sdk.Android": "35.0.7/9.0.100" }""");
            var parseResult = Parser.Parse(["dotnet", "workload", "search", "version", "9.0.100", "--source", feedDirectory]);
            MockWorkloadResolver resolver = new(Enumerable.Empty<WorkloadResolver.WorkloadInfo>());

            // No installer is passed, so the command uses a real FileBasedInstaller, which downloads and extracts the
            // workload set package into its temp directory.
            var command = new WorkloadSearchVersionsCommand(parseResult, _reporter, resolver: resolver, sdkVersion: new ReleaseVersion(9, 0, 100));
            const BindingFlags InstanceFields = BindingFlags.Instance | BindingFlags.NonPublic;
            var installer = (FileBasedInstaller)typeof(WorkloadSearchVersionsCommand).GetField("_installer", InstanceFields).GetValue(command);
            var installerTempDirectory = ((DirectoryPath)typeof(FileBasedInstaller).GetField("_tempPackagesDir", InstanceFields).GetValue(installer)).Value;
            _reporter.Clear();

            command.Execute(CancellationToken.None).Should().Be(0);

            _reporter.Lines.Should().Contain(line => line.Contains("Microsoft.NET.Sdk.Android", StringComparison.OrdinalIgnoreCase) && line.Contains("35.0.7"));
            Directory.Exists(installerTempDirectory).Should().BeFalse();
        }

        private static void CreateWorkloadSetPackage(string feedDirectory, string featureBand, string packageVersion, string workloadSetJson)
        {
            var packageId = $"Microsoft.NET.Workloads.{featureBand}";
            using var archive = ZipFile.Open(Path.Combine(feedDirectory, $"{packageId}.{packageVersion}.nupkg"), ZipArchiveMode.Create);
            using (var writer = new StreamWriter(archive.CreateEntry($"{packageId}.nuspec").Open()))
            {
                writer.Write($"""
                    <?xml version="1.0" encoding="utf-8"?>
                    <package>
                      <metadata>
                        <id>{packageId}</id>
                        <version>{packageVersion}</version>
                        <authors>Test</authors>
                        <description>Test workload set</description>
                      </metadata>
                    </package>
                    """);
            }

            using (var writer = new StreamWriter(archive.CreateEntry("data/microsoft.net.workloads.workloadset.json").Open()))
            {
                writer.Write(workloadSetJson);
            }
        }

        [TestMethod]
        public void GivenWorkloadSearchVersionWithoutNuGetOptionsNoPackageSourceLocationIsUsed()
        {
            MockPackWorkloadInstaller installer = new(workloadSetContents: new Dictionary<string, string>());
            MockNuGetPackageDownloader nugetPackageDownloader = new(packageVersions: [new NuGetVersion("9.101.0")]);
            var parseResult = Parser.Parse("dotnet workload search version");
            MockWorkloadResolver resolver = new(Enumerable.Empty<WorkloadResolver.WorkloadInfo>());
            var command = new WorkloadSearchVersionsCommand(parseResult, _reporter, installer: installer, nugetPackageDownloader: nugetPackageDownloader, resolver: resolver, sdkVersion: new ReleaseVersion(9, 0, 100));
            _reporter.Clear();
            command.Execute(CancellationToken.None);

            nugetPackageDownloader.GetLatestPackageVersionsCallParams.Should().ContainSingle().Subject.packageSourceLocation.Should().BeNull();
        }

        [TestMethod]
        public void GivenNoStubIsProvidedSearchShowsAllWorkloads()
        {
            _reporter.Clear();
            var parseResult = Parser.Parse("dotnet workload search");
            var workloadResolver = new MockWorkloadResolver(_availableWorkloads);
            var workloadResolverFactory = new MockWorkloadResolverFactory(dotnetPath: null, "6.0.100", workloadResolver);
            var command = new WorkloadSearchCommand(parseResult, _reporter, workloadResolverFactory);
            command.Execute(CancellationToken.None);

            var output = string.Join(" ", _reporter.Lines);
            foreach (var workload in _availableWorkloads)
            {
                output.Contains(workload.Id.ToString()).Should().BeTrue();
                if (workload.Description != null)
                {
                    output.Contains(workload.Description).Should().BeTrue();
                }
            }
        }

        [TestMethod]
        public void GivenDetailedVerbositySearchShowsAllColumns()
        {
            _reporter.Clear();
            var parseResult = Parser.Parse("dotnet workload search -v d");
            var workloadResolver = new MockWorkloadResolver(_availableWorkloads);
            var workloadResolverFactory = new MockWorkloadResolverFactory(dotnetPath: null, "6.0.100", workloadResolver);
            var command = new WorkloadSearchCommand(parseResult, _reporter, workloadResolverFactory);
            command.Execute(CancellationToken.None);

            var output = string.Join(" ", _reporter.Lines);
            foreach (var workload in _availableWorkloads)
            {
                output.Contains(workload.Id.ToString()).Should().BeTrue();
                if (workload.Description != null)
                {
                    output.Contains(workload.Description).Should().BeTrue();
                }
            }
        }

        [TestMethod]
        public void GivenStubIsProvidedSearchShowsAllMatchingWorkloads()
        {
            _reporter.Clear();
            var parseResult = Parser.Parse("dotnet workload search mock");
            var workloadResolver = new MockWorkloadResolver(_availableWorkloads);
            var workloadResolverFactory = new MockWorkloadResolverFactory(dotnetPath: null, "6.0.100", workloadResolver);
            var command = new WorkloadSearchCommand(parseResult, _reporter, workloadResolverFactory);
            command.Execute(CancellationToken.None);

            var output = string.Join(" ", _reporter.Lines);
            var expectedWorkloads = _availableWorkloads.Take(3);
            foreach (var workload in expectedWorkloads)
            {
                output.Contains(workload.Id.ToString()).Should().BeTrue();
                if (workload.Description != null)
                {
                    output.Contains(workload.Description).Should().BeTrue();
                }
            }
        }

        [TestMethod]
        public void GivenSearchResultsAreOrdered()
        {
            _reporter.Clear();
            var parseResult = Parser.Parse("dotnet workload search");
            var workloadResolver = new MockWorkloadResolver(_availableWorkloads);
            var workloadResolverFactory = new MockWorkloadResolverFactory(dotnetPath: null, "6.0.100", workloadResolver);
            var command = new WorkloadSearchCommand(parseResult, _reporter, workloadResolverFactory);
            command.Execute(CancellationToken.None);

            _reporter.Lines[3].Should().Contain("fake-workload-1");
            _reporter.Lines[4].Should().Contain("fake-workload-2");
            _reporter.Lines[5].Should().Contain("mock-workload-1");
            _reporter.Lines[6].Should().Contain("mock-workload-2");
            _reporter.Lines[7].Should().Contain("mock-workload-3");
        }

        [TestMethod]
        public void GivenWorkloadSearchItSearchesDescription()
        {
            _reporter.Clear();
            var parseResult = Parser.Parse("dotnet workload search description");
            var workloadResolver = new MockWorkloadResolver(_availableWorkloads);
            var workloadResolverFactory = new MockWorkloadResolverFactory(dotnetPath: null, "6.0.100", workloadResolver);
            var command = new WorkloadSearchCommand(parseResult, _reporter, workloadResolverFactory);
            command.Execute(CancellationToken.None);

            _reporter.Lines.Count.Should().Be(5);
            _reporter.Lines[3].Should().Contain("fake-workload-2");
        }
    }
}
