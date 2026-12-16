// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#nullable disable

using System.CommandLine;
using ManifestReaderTests;
using Microsoft.DotNet.Cli.Commands;
using Microsoft.DotNet.Cli.Commands.Workload;
using Microsoft.DotNet.Cli.Commands.Workload.List;
using Microsoft.DotNet.Cli.Workload.Install.Tests;
using Microsoft.NET.Sdk.WorkloadManifestReader;

namespace Microsoft.DotNet.Cli.Workload.List.Tests
{
    [TestClass]
    public class GivenDotnetWorkloadList : SdkTest
    {
        private readonly ParseResult _machineReadableParseResult;
        private readonly ParseResult _parseResult;
        private readonly BufferedReporter _reporter;
        private readonly string _manifestPath;

        public GivenDotnetWorkloadList()
        {
            _reporter = new BufferedReporter();
            _machineReadableParseResult = Parser.Parse("dotnet workload list --machine-readable");
            _parseResult = Parser.Parse("dotnet workload list");
            _manifestPath = Path.Combine(TestAssetsManager.GetAndValidateTestProjectDirectory("SampleManifest"), "MockListSample.json");
        }

        // The temp override must also be isolated from tests that use the default temp path without an environment lock.
        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        [DoNotParallelize]
        public void ItCleansUpOwnedScratchDirectory(bool missingWorkloadSet)
        {
            const string sdkVersion = "6.0.100";
            const string absentWorkloadSetVersion = "6.0.199";
            string testDirectory = TestAssetsManager.CreateTestDirectory(identifier: missingWorkloadSet ? "failure" : "success").Path;
            string tempRoot = Directory.CreateDirectory(Path.Combine(testDirectory, "temp")).FullName;
            string dotnetRoot = Path.Combine(testDirectory, "dotnet");

            if (missingWorkloadSet)
            {
                string installStateDirectory = WorkloadInstallType.GetInstallStateFolder(new SdkFeatureBand(sdkVersion), dotnetRoot);
                Directory.CreateDirectory(installStateDirectory);
                File.WriteAllText(Path.Combine(installStateDirectory, "default.json"),
                    new InstallStateContents { UseWorkloadSets = true, WorkloadVersion = absentWorkloadSetVersion }.ToString());
            }

            string tempVariable = OperatingSystem.IsWindows() ? "TMP" : "TMPDIR";
            string previousTemp = Environment.GetEnvironmentVariable(tempVariable);
            Environment.SetEnvironmentVariable(tempVariable, tempRoot);
            try
            {
                WorkloadListCommand CreateCommand() => new(_machineReadableParseResult, _reporter,
                    new MockWorkloadRecordRepo([]), sdkVersion, dotnetDir: dotnetRoot, userProfileDir: testDirectory,
                    workloadManifestUpdater: new MockWorkloadManifestUpdater());

                if (missingWorkloadSet)
                {
                    Assert.ThrowsExactly<FileNotFoundException>(() => CreateCommand()).Message.Should().Contain(absentWorkloadSetVersion);
                }
                else
                {
                    var command = CreateCommand();
                    Directory.GetDirectories(tempRoot).Should().ContainSingle();
                    command.Execute(TestContext.CancellationToken).Should().Be(0);
                }

                Directory.EnumerateFileSystemEntries(tempRoot).Should().BeEmpty();
            }
            finally
            {
                Environment.SetEnvironmentVariable(tempVariable, previousTemp);
            }
        }

        [TestMethod]
        public void ItPreservesCallerOwnedScratchDirectory()
        {
            string testDirectory = TestAssetsManager.CreateTestDirectory().Path;
            string tempDir = Directory.CreateDirectory(Path.Combine(testDirectory, "temp")).FullName;
            string sentinel = Path.Combine(tempDir, "sentinel.txt");
            File.WriteAllText(sentinel, "caller data");
            var parseResult = Parser.Parse(["dotnet", "workload", "list", "--machine-readable", "--temp-dir", tempDir]);

            var command = new WorkloadListCommand(parseResult, _reporter, new MockWorkloadRecordRepo([]), "6.0.100",
                dotnetDir: Path.Combine(testDirectory, "dotnet"), userProfileDir: testDirectory,
                workloadManifestUpdater: new MockWorkloadManifestUpdater());
            command.Execute(TestContext.CancellationToken).Should().Be(0);

            File.ReadAllText(sentinel).Should().Be("caller data");
        }

        [TestMethod]
        public void GivenNoWorkloadsAreInstalledListIsEmpty()
        {
            _reporter.Clear();
            var expectedWorkloads = new List<WorkloadId>();
            var workloadInstaller = new MockWorkloadRecordRepo(expectedWorkloads);
            var command = new WorkloadListCommand(_parseResult, _reporter, workloadInstaller, "6.0.100");
            command.Execute(TestContext.CancellationToken);

            // Expected number of lines for table headers
            // Expecting a workload set adds two lines
            _reporter.Lines.Count.Should().Be(8);
        }

        [TestMethod]
        [OSCondition(OperatingSystems.Windows)]
        public void GivenAvailableWorkloadsItCanComputeVisualStudioIds()
        {
            var workloadResolver = WorkloadResolver.CreateForTests(new MockManifestProvider(("SampleManifest", _manifestPath, "5.0.0", "6.0.100")), Directory.GetCurrentDirectory());

#pragma warning disable CA1416 // Validate platform compatibility
            var availableWorkloads = VisualStudioWorkloads.GetAvailableVisualStudioWorkloads(workloadResolver);
            availableWorkloads.Should().Contain("mock.workload.1", "mock-workload-1");
            availableWorkloads.Should().Contain("Microsoft.NET.Component.mock.workload.1", "mock-workload-1");
#pragma warning restore CA1416 // Validate platform compatibility
        }

        [TestMethod]
        public void GivenNoWorkloadsAreInstalledMachineReadableListIsEmpty()
        {
            _reporter.Clear();
            var expectedWorkloads = new List<WorkloadId>();
            var workloadInstaller = new MockWorkloadRecordRepo(expectedWorkloads);
            var command = new WorkloadListCommand(_machineReadableParseResult, _reporter, workloadInstaller, "6.0.100");
            command.Execute(TestContext.CancellationToken);

            _reporter.Lines.Should().Contain(l => l.Contains(@"""installed"":[]"));
        }

        [TestMethod]
        public void GivenWorkloadsAreInstalledListIsNotEmpty()
        {
            _reporter.Clear();
            var expectedWorkloads = new List<WorkloadId>() { new WorkloadId("mock-workload-1"), new WorkloadId("mock-workload-2"), new WorkloadId("mock-workload-3") };
            var workloadInstaller = new MockWorkloadRecordRepo(expectedWorkloads);
            var workloadResolver = WorkloadResolver.CreateForTests(new MockManifestProvider(("SampleManifest", _manifestPath, "5.0.0", "6.0.100")), Directory.GetCurrentDirectory());
            var command = new WorkloadListCommand(_parseResult, _reporter, workloadInstaller, "6.0.100", workloadResolver: workloadResolver);
            command.Execute(TestContext.CancellationToken);

            foreach (var workload in expectedWorkloads)
            {
                _reporter.Lines.Select(line => line.Trim()).Should().Contain($"{workload}            5.0.0/6.0.100         SDK 6.0.100");
            }
        }

        [TestMethod]
        public void GivenWorkloadsAreInstalledMachineReadableListIsNotEmpty()
        {
            _reporter.Clear();
            var expectedWorkloads = new List<WorkloadId>() { new WorkloadId("mock-workload-1"), new WorkloadId("mock-workload-2"), new WorkloadId("mock-workload-3") };
            var workloadInstaller = new MockWorkloadRecordRepo(expectedWorkloads);
            var command = new WorkloadListCommand(_machineReadableParseResult, _reporter, workloadInstaller, "6.0.100");
            command.Execute(TestContext.CancellationToken);

            _reporter.Lines.Should().Contain(l => l.Contains("{\"installed\":[\"mock-workload-1\",\"mock-workload-2\",\"mock-workload-3\"]"));
        }

        [TestMethod]
        public void GivenWorkloadsAreOutOfDateUpdatesAreAdvertised()
        {
            _reporter.Clear();
            var testDirectory = TestAssetsManager.CreateTestDirectory().Path;
            var expectedWorkloads = new List<WorkloadId>() { new WorkloadId("mock-workload-1"), new WorkloadId("mock-workload-2"), new WorkloadId("mock-workload-3") };
            var workloadInstaller = new MockWorkloadRecordRepo(expectedWorkloads);
            var workloadResolver = WorkloadResolver.CreateForTests(new MockManifestProvider(new[] { _manifestPath }), testDirectory);

            // Lay out fake advertising manifests with pack version update for pack A (in workloads 1 and 3)
            var userProfileDir = Path.Combine(testDirectory, "user-profile");
            var manifestPath = Path.Combine(userProfileDir, "sdk-advertising", "6.0.100", "SampleManifest", "WorkloadManifest.json");
            Directory.CreateDirectory(Path.GetDirectoryName(manifestPath));
            File.Copy(Path.Combine(TestAssetsManager.GetAndValidateTestProjectDirectory("SampleManifest"), "MockListSampleUpdated.json"), manifestPath);

            var command = new WorkloadListCommand(_parseResult, _reporter, workloadInstaller, "6.0.100", workloadResolver: workloadResolver, userProfileDir: userProfileDir);
            command.Execute(TestContext.CancellationToken);

            // Workloads 1 and 3 should have updates
            _reporter.Lines.Should().Contain(string.Format(CliCommandStrings.WorkloadListWorkloadUpdatesAvailable, "mock-workload-1 mock-workload-3"));
        }
    }
}
