// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text.Json;
using System.Xml.Linq;
using Microsoft.DotNet.Cli.Commands.Workload.Install;
using Microsoft.DotNet.Cli.Utils;
using Microsoft.Extensions.EnvironmentAbstractions;
using Microsoft.NET.Sdk.WorkloadManifestReader;
using NuGet.Configuration;
using NuGet.Versioning;

namespace Microsoft.DotNet.Cli.NuGetPackageDownloader.Tests
{
    [TestClass]
    public class NuGetPackageDownloaderTests : SdkTest
    {
        [TestMethod]
        public async Task BackgroundWorkloadUpdaterUsesTheCapturedInvocationDirectory()
        {
            TestDirectory testDirectory = TestAssetsManager.CreateTestDirectory();
            string invocationDirectory = Path.Combine(testDirectory.Path, "repository");
            string feedDirectory = Path.Combine(testDirectory.Path, "feed");
            Directory.CreateDirectory(invocationDirectory);
            Directory.CreateDirectory(feedDirectory);
            CreatePackage(feedDirectory, "Test.Package", "1.0.0");

            string workloadVersion = new SdkFeatureBand(Product.Version) + ".1";
            string globalJsonPath = Path.Combine(invocationDirectory, "global.json");
            File.WriteAllText(globalJsonPath, JsonSerializer.Serialize(new { sdk = new { workloadVersion } }));
            new XDocument(
                new XElement("configuration",
                    new XElement("packageSources",
                        new XElement("clear"),
                        new XElement("add", new XAttribute("key", "repo-only"), new XAttribute("value", feedDirectory))),
                    new XElement("packageSourceMapping",
                        new XElement("clear"),
                        new XElement("packageSource", new XAttribute("key", "repo-only"),
                            new XElement("package", new XAttribute("pattern", "Test.Package"))))))
                .Save(Path.Combine(invocationDirectory, "NuGet.Config"));

            const BindingFlags InstanceFields = BindingFlags.Instance | BindingFlags.NonPublic;
            var updater = (WorkloadAdvertisingManifestUpdater)typeof(WorkloadManifestUpdater)
                .GetMethod("GetAdvertisingUpdaterInstance", BindingFlags.Static | BindingFlags.NonPublic)!
                .Invoke(null, [Path.Combine(testDirectory.Path, "home"), invocationDirectory, new DirectoryPath(Path.Combine(testDirectory.Path, "packages"))])!;
            var resolver = (IWorkloadResolver)typeof(WorkloadAdvertisingManifestUpdater)
                .GetField("_workloadResolver", InstanceFields)!.GetValue(updater)!;
            resolver.GetWorkloadManifestProvider().GetWorkloadVersion().GlobalJsonPath.Should().Be(globalJsonPath);

            var downloader = (NuGetPackageDownloader)typeof(WorkloadAdvertisingManifestUpdater)
                .GetField("_nugetPackageDownloader", InstanceFields)!.GetValue(updater)!;
            var sources = (IEnumerable<PackageSource>)typeof(NuGetPackageDownloader)
                .GetMethod("LoadDefaultSources", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(downloader, [new ToolPackage.PackageId("Test.Package"), null, null])!;
            sources.Should().ContainSingle().Which.Source.Should().Be(feedDirectory);

            var version = await downloader.GetLatestPackageVersion(
                new ToolPackage.PackageId("Test.Package"),
                TestContext.CancellationToken);
            version.ToNormalizedString().Should().Be("1.0.0");
        }

        [TestMethod]
        public async Task GetLatestPackageVersionsReturnsAllPreviewVersionsWhenCountIsZero()
        {
            TestDirectory testDirectory = TestAssetsManager.CreateTestDirectory();
            string feedDirectory = Path.Combine(testDirectory.Path, "feed");
            Directory.CreateDirectory(feedDirectory);
            CreatePackage(feedDirectory, "Test.Package", "1.0.0-preview.1");
            CreatePackage(feedDirectory, "Test.Package", "1.0.0-preview.2");

            NuGetPackageDownloader downloader = new(
                new DirectoryPath(Path.Combine(testDirectory.Path, "packages")),
                currentWorkingDirectory: testDirectory.Path);
            PackageSourceLocation sourceLocation = new(sourceFeedOverrides: [feedDirectory]);

            var versions = await downloader.GetLatestPackageVersions(
                new ToolPackage.PackageId("Test.Package"),
                numberOfResults: 0,
                TestContext.CancellationToken,
                sourceLocation,
                includePreview: true);

            versions.Select(version => version.ToNormalizedString())
                .Should().Equal("1.0.0-preview.2", "1.0.0-preview.1");
        }

        [TestMethod]
        public async Task GetLatestPackageVersionsHonorsCancellation()
        {
            TestDirectory testDirectory = TestAssetsManager.CreateTestDirectory();
            string feedDirectory = Path.Combine(testDirectory.Path, "feed");
            Directory.CreateDirectory(feedDirectory);
            CreatePackage(feedDirectory, "Test.Package", "1.0.0");

            NuGetPackageDownloader downloader = new(
                new DirectoryPath(Path.Combine(testDirectory.Path, "packages")),
                currentWorkingDirectory: testDirectory.Path);
            PackageSourceLocation sourceLocation = new(sourceFeedOverrides: [feedDirectory]);
            using var cancellationSource = CancellationTokenSource.CreateLinkedTokenSource(TestContext.CancellationToken);
            await cancellationSource.CancelAsync();

            await Assert.ThrowsExactlyAsync<TaskCanceledException>(
                () => downloader.GetLatestPackageVersions(
                    new ToolPackage.PackageId("Test.Package"),
                    numberOfResults: 1,
                    cancellationSource.Token,
                    sourceLocation));
        }

        [TestMethod]
        [DataRow("matching")]
        [DataRow("latest")]
        [DataRow("exact")]
        public async Task SequentialVersionLookupReturnsBeforeTheFeedResponds(string lookup)
        {
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var endpoint = (IPEndPoint)listener.LocalEndpoint;
            using var cancellationSource = CancellationTokenSource.CreateLinkedTokenSource(TestContext.CancellationToken);
            // Bound the old synchronous wait so that a regression fails rather than hanging the test.
            cancellationSource.CancelAfter(TimeSpan.FromSeconds(30));

            var source = new PackageSource($"http://127.0.0.1:{endpoint.Port}/v3/index.json")
            {
                AllowInsecureConnections = true
            };
            NuGetPackageDownloader downloader = new(
                new DirectoryPath(),
                restoreActionConfig: new RestoreActionConfig(DisableParallel: true));
            PackageSourceLocation sourceLocation = new(packageSourceOverrides: [source]);
            Task<TcpClient> acceptTask = listener.AcceptTcpClientAsync(cancellationSource.Token).AsTask();

            var packageId = new ToolPackage.PackageId("Test.Package");
            Task query = lookup switch
            {
                "matching" => downloader.GetBestPackageVersionAndSourceAsync(
                    packageId, VersionRange.Parse("*"), cancellationSource.Token, sourceLocation),
                "latest" => downloader.GetLatestPackageVersions(
                    packageId, 1, cancellationSource.Token, sourceLocation),
                "exact" => downloader.GetPackageUrl(
                    packageId, cancellationSource.Token, NuGetVersion.Parse("1.0.0"), sourceLocation),
                _ => throw new ArgumentOutOfRangeException(nameof(lookup))
            };

            try
            {
                using TcpClient client = await acceptTask;
                cancellationSource.IsCancellationRequested.Should().BeFalse();
                query.IsCompleted.Should().BeFalse();
            }
            finally
            {
                await cancellationSource.CancelAsync();
                Func<Task> completeQuery = () => query;
                await completeQuery.Should().ThrowAsync<OperationCanceledException>();
            }
        }

        private static void CreatePackage(string feedDirectory, string packageId, string version)
        {
            string packagePath = Path.Combine(feedDirectory, $"{packageId}.{version}.nupkg");
            using ZipArchive archive = ZipFile.Open(packagePath, ZipArchiveMode.Create);
            ZipArchiveEntry nuspec = archive.CreateEntry($"{packageId}.nuspec");
            using StreamWriter writer = new(nuspec.Open());
            writer.Write($"""
                <?xml version="1.0" encoding="utf-8"?>
                <package>
                  <metadata>
                    <id>{packageId}</id>
                    <version>{version}</version>
                    <authors>Test</authors>
                    <description>Test package</description>
                  </metadata>
                </package>
                """);
        }
    }
}
