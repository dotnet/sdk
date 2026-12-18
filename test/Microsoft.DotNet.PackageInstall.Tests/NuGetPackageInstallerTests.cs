// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#nullable disable

using System.Collections.ObjectModel;
using System.Reflection;
using System.Security.Cryptography;
using Microsoft.DotNet.Cli;
using Microsoft.DotNet.Cli.NuGetPackageDownloader;
using Microsoft.DotNet.Cli.ToolPackage;
using Microsoft.DotNet.Cli.Utils;
using Microsoft.Extensions.EnvironmentAbstractions;
using NuGet.Configuration;
using NuGet.Packaging;
using NuGet.Packaging.Signing;
using NuGet.Protocol.Core.Types;
using NuGet.Versioning;

namespace Microsoft.DotNet.PackageInstall.Tests
{
    [TestClass]
    public class NuGetPackageInstallerTests : SdkTest
    {
        private const string TestPackageVersion = "1.0.4";
        private const string TestPreviewPackageVersion = "2.0.1-preview1";
        private static readonly PackageId TestPackageId = new("global.tool.console.demo");
        private readonly NuGetPackageDownloader _installer;
        private readonly NuGetPackageDownloader _toolInstaller;

        private readonly DirectoryPath _tempDirectory;

        private readonly string _testTargetframework = BundledTargetFramework.GetTargetFrameworkMoniker();
        private readonly NuGetTestLogger _logger;

        public NuGetPackageInstallerTests()
        {
            _tempDirectory = GetUniqueTempProjectPathEachTest();
            _logger = new NuGetTestLogger();
            _installer =
                new NuGetPackageDownloader(_tempDirectory, null, new MockFirstPartyNuGetPackageSigningVerifier(), _logger,
                    restoreActionConfig: new RestoreActionConfig(NoCache: true), timer: () => ExponentialRetry.Timer(ExponentialRetry.TestingIntervals, TestContext.CancellationToken));
            _toolInstaller =
                new NuGetPackageDownloader(_tempDirectory, null, new MockFirstPartyNuGetPackageSigningVerifier(), _logger,
                    restoreActionConfig: new RestoreActionConfig(NoCache: true), timer: () => ExponentialRetry.Timer(ExponentialRetry.TestingIntervals, TestContext.CancellationToken), shouldUsePackageSourceMapping: true);
        }

        [TestMethod]
        public async Task GivenNoFeedInstallFailsWithException() =>
            await Assert.ThrowsExactlyAsync<NuGetPackageNotFoundException>(() =>
                _installer.DownloadPackageAsync(TestPackageId, TestContext.CancellationToken, new NuGetVersion(TestPackageVersion)));

        [TestMethod]
        public async Task GivenASourceInstallSucceeds()
        {
            string packagePath = await _installer.DownloadPackageAsync(
                TestPackageId,
                TestContext.CancellationToken,
                new NuGetVersion(TestPackageVersion),
                new PackageSourceLocation(sourceFeedOverrides: new[] { GetTestLocalFeedPath() }));
            File.Exists(packagePath).Should().BeTrue();
            packagePath.Should().Contain(_tempDirectory.Value, "Package should be downloaded to the input folder");
        }

        [TestMethod]
        public async Task GivenAFailedSourceItShouldError()
        {
            DirectoryPath nonExistFeed =
                new DirectoryPath(Path.GetTempPath()).WithSubDirectories(Path.GetRandomFileName());

            await Assert.ThrowsExactlyAsync<NuGetPackageNotFoundException>(() =>
                _installer.DownloadPackageAsync(
                    TestPackageId,
                    TestContext.CancellationToken,
                    new NuGetVersion(TestPackageVersion),
                    new PackageSourceLocation(sourceFeedOverrides: new[] { nonExistFeed.Value })));
        }

        [TestMethod]
        public async Task GivenAFailedSourceAndIgnoreFailedSourcesItShouldNotThrowFatalProtocolException()
        {
            var installer =
                new NuGetPackageDownloader(_tempDirectory, null, new MockFirstPartyNuGetPackageSigningVerifier(),
                    _logger, restoreActionConfig: new RestoreActionConfig(IgnoreFailedSources: true, NoCache: true));

            // should not throw FatalProtocolException
            // when there is at least one valid source, it should pass.
            // but it is hard to set up that in unit test
            await Assert.ThrowsExactlyAsync<NuGetPackageNotFoundException>(() =>
                installer.DownloadPackageAsync(
                    TestPackageId,
                    TestContext.CancellationToken,
                    new NuGetVersion(TestPackageVersion),
                    new PackageSourceLocation(sourceFeedOverrides: new[]
                    {
                        "https://nonexist.nuget.source/F/nonexist/api/v3/index.json"
                    })));
        }

        [TestMethod]
        public async Task GivenAFailedSourceItShouldIncludeSourceInError()
        {
            const string source = "https://example.invalid/F/nonexist/api/v3/index.json";
            Func<Task> downloadAction = () =>
                _installer.DownloadPackageAsync(
                    TestPackageId,
                    TestContext.CancellationToken,
                    new NuGetVersion(TestPackageVersion),
                    new PackageSourceLocation(sourceFeedOverrides: new[] { source }));

            var exception = await Assert.ThrowsExactlyAsync<NuGetPackageInstallerException>(downloadAction);
            exception.Message.Should().Contain(string.Format(CliStrings.FailedToLoadNuGetSource, source));
            exception.InnerException.Should().BeOfType<FatalProtocolException>();
            exception.Message.Should().Contain(exception.InnerException.Message);
        }

        [TestMethod]
        public async Task GivenNugetConfigInstallSucceeds()
        {
            FilePath nugetConfigPath = GenerateRandomNugetConfigFilePath();
            FileSystemWrapper fileSystem = new();
            WriteNugetConfigFileToPointToTheFeed(fileSystem, nugetConfigPath);

            string packagePath = await _installer.DownloadPackageAsync(
                TestPackageId,
                TestContext.CancellationToken,
                new NuGetVersion(TestPackageVersion),
                new PackageSourceLocation(nugetConfigPath));
            File.Exists(packagePath).Should().BeTrue();
        }

        [TestMethod]
        public async Task GivenAValidNugetConfigAndFailedSourceItShouldError()
        {
            DirectoryPath nonExistFeed =
                new DirectoryPath(Path.GetTempPath()).WithSubDirectories(Path.GetRandomFileName());

            FilePath validNugetConfigPath = GenerateRandomNugetConfigFilePath();
            FileSystemWrapper fileSystem = new();
            WriteNugetConfigFileToPointToTheFeed(fileSystem, validNugetConfigPath);

            // "source" option will override everything like nuget.config just like "dotner restore --source ..."
            await Assert.ThrowsExactlyAsync<NuGetPackageNotFoundException>(() =>
                _installer.DownloadPackageAsync(
                    TestPackageId,
                    TestContext.CancellationToken,
                    new NuGetVersion(TestPackageVersion),
                    new PackageSourceLocation(validNugetConfigPath,
                        sourceFeedOverrides: new[] { nonExistFeed.Value })));
        }

        [TestMethod]
        public async Task GivenAConfigFileRootDirectoryPackageInstallSucceedsViaFindingNugetConfigInParentDir()
        {
            FilePath nugetConfigPath = GenerateRandomNugetConfigFilePath();
            DirectoryPath directoryBelowNugetConfig = nugetConfigPath.GetDirectoryPath().WithSubDirectories("subDir");
            Directory.CreateDirectory(directoryBelowNugetConfig.Value);

            FileSystemWrapper fileSystem = new();
            WriteNugetConfigFileToPointToTheFeed(fileSystem, nugetConfigPath);

            string packagePath = await _installer.DownloadPackageAsync(
                TestPackageId,
                TestContext.CancellationToken,
                new NuGetVersion(TestPackageVersion),
                new PackageSourceLocation(rootConfigDirectory: directoryBelowNugetConfig));
            File.Exists(packagePath).Should().BeTrue();
        }

        [TestMethod]
        public async Task GivenNoPackageVersionItCanInstallLatestVersionOfPackage()
        {
            NuGetVersion packageVersion = null;
            string packagePath = await _installer.DownloadPackageAsync(
                TestPackageId,
                TestContext.CancellationToken,
                packageVersion,
                packageSourceLocation: new PackageSourceLocation(sourceFeedOverrides: new[] {GetTestLocalFeedPath()}));
            packagePath.Should().Contain("global.tool.console.demo.1.0.4.nupkg", "It can get the latest non preview version");
            File.Exists(packagePath).Should().BeTrue();
        }

        [TestMethod]
        public async Task GivenARelativeSourcePathInstallSucceeds()
        {
            new RunExeCommand(Log, "dotnet", "nuget", "locals", "all", "--list")
                .Execute().Should().Pass();

            string getTestLocalFeedPath = GetTestLocalFeedPath();
            string relativePath = Path.GetRelativePath(Environment.CurrentDirectory, getTestLocalFeedPath);
            Log.WriteLine("Relative path: " + relativePath);
            string packagePath = await _installer.DownloadPackageAsync(
                TestPackageId,
                TestContext.CancellationToken,
                new NuGetVersion(TestPackageVersion),
                new PackageSourceLocation(sourceFeedOverrides: new[] { relativePath }));
            File.Exists(packagePath).Should().BeTrue();
            packagePath.Should().Contain(_tempDirectory.Value, "Package should be downloaded to the input folder");
        }

        [TestMethod]
        public async Task GivenNoPackageSourceMappingItShouldError()
        {
            string testFeed = GetTestLocalFeedPath();
            FilePath configPath = GenerateRandomNugetConfigFilePath();
            FileSystemWrapper fs = new();
            
            fs.Directory.CreateDirectory(configPath.GetDirectoryPath().Value);
            string configContent = $@"<?xml version=""1.0"" encoding=""utf-8""?>
<configuration>
  <packageSources>
    <clear />
    <add key=""testfeed"" value=""{testFeed}"" />
  </packageSources>
  <packageSourceMapping>
    <packageSource key=""testfeed"">
      <package pattern=""someotherpackage*"" />
    </packageSource>
  </packageSourceMapping>
</configuration>";
            fs.File.WriteAllText(configPath.Value, configContent);

            Func<Task> downloadAction = () => _installer.DownloadPackageAsync(
                TestPackageId,
                TestContext.CancellationToken,
                new NuGetVersion(TestPackageVersion),
                new PackageSourceLocation(nugetConfig: configPath));
            (await downloadAction.Should().ThrowAsync<NuGetPackageInstallerException>()).And.Message.Should().Contain(string.Format(CliStrings.FailedToFindSourceUnderPackageSourceMapping, TestPackageId));
        }

        [TestMethod]
        public async Task GivenPackageSourceMappingSourceNameWithDifferentCasingInstallSucceeds()
        {
            string testFeed = GetTestLocalFeedPath();
            FilePath configPath = GenerateRandomNugetConfigFilePath();
            FileSystemWrapper fs = new();

            fs.Directory.CreateDirectory(configPath.GetDirectoryPath().Value);
            string configContent = $@"<?xml version=""1.0"" encoding=""utf-8""?>
<configuration>
  <packageSources>
    <clear />
    <add key=""testfeed"" value=""{testFeed}"" />
  </packageSources>
  <packageSourceMapping>
    <packageSource key=""TESTFEED"">
      <package pattern=""{TestPackageId}*"" />
    </packageSource>
  </packageSourceMapping>
</configuration>";
            fs.File.WriteAllText(configPath.Value, configContent);

            string packagePath = await _installer.DownloadPackageAsync(
                TestPackageId,
                TestContext.CancellationToken,
                new NuGetVersion(TestPackageVersion),
                new PackageSourceLocation(nugetConfig: configPath));

            File.Exists(packagePath).Should().BeTrue();
        }

        [TestMethod]
        public async Task GivenPackageSourceMappingFeedNotFoundItShouldError()
        {
            string testFeed = GetTestLocalFeedPath();
            FilePath configPath = GenerateRandomNugetConfigFilePath();
            FileSystemWrapper fs = new();
            
            fs.Directory.CreateDirectory(configPath.GetDirectoryPath().Value);
            string configContent = $@"<?xml version=""1.0"" encoding=""utf-8""?>
<configuration>
  <packageSources>
    <clear />
    <add key=""actualfeed"" value=""{testFeed}"" />
  </packageSources>
  <packageSourceMapping>
    <packageSource key=""missingfeed"">
      <package pattern=""{TestPackageId}*"" />
    </packageSource>
  </packageSourceMapping>
</configuration>";
            fs.File.WriteAllText(configPath.Value, configContent);

            Func<Task> downloadAction = () => _toolInstaller.DownloadPackageAsync(
                TestPackageId,
                TestContext.CancellationToken,
                new NuGetVersion(TestPackageVersion),
                new PackageSourceLocation(nugetConfig: configPath));
            (await downloadAction.Should().ThrowAsync<NuGetPackageInstallerException>()).And.Message.Should().Contain(string.Format(CliStrings.FailedToMapSourceUnderPackageSourceMapping, TestPackageId));
        }

        [TestMethod]
        public async Task WhenPassedIncludePreviewItInstallSucceeds()
        {
            string getTestLocalFeedPath = GetTestLocalFeedPath();
            string relativePath = Path.GetRelativePath(Environment.CurrentDirectory, getTestLocalFeedPath);
            Log.WriteLine(relativePath);
            string packagePath = await _installer.DownloadPackageAsync(
                TestPackageId,
                TestContext.CancellationToken,
                packageSourceLocation: new PackageSourceLocation(sourceFeedOverrides: new[] { relativePath }),
                includePreview: true);
            File.Exists(packagePath).Should().BeTrue();
            packagePath.Should().Contain(TestPackageId + "." + TestPreviewPackageVersion,
                "Package should download higher package version");
        }

        [TestMethod]
        public void GivenPackageOverrideSourceWithCredentialsNugetFeedReturnsSelectedSource()
        {
            PackageSource source = new PackageSource("NuGet")
            {
                Credentials = new PackageSourceCredential("NuGet", "user", "pass", true, "basic")
            };

            IEnumerable<PackageSource> selectedSources = _toolInstaller.LoadNuGetSources(
                TestPackageId,
                packageSourceLocation: new PackageSourceLocation(packageSourceOverrides: new[] { source }));

            selectedSources.Should().HaveCount(1).And.Contain(x => x.Credentials != null);
        }

        [TestMethod]
        [OSCondition(OperatingSystems.Windows)]
        public async Task GivenANonSignedSdkItShouldPrintMessageOnce()
        {
            BufferedReporter bufferedReporter = new();
            NuGetPackageDownloader nuGetPackageDownloader = new(_tempDirectory, null,
                new MockFirstPartyNuGetPackageSigningVerifier(),
                _logger, bufferedReporter, restoreActionConfig: new RestoreActionConfig(NoCache: true));
            await nuGetPackageDownloader.DownloadPackageAsync(
                TestPackageId,
                TestContext.CancellationToken,
                new NuGetVersion(TestPackageVersion),
                new PackageSourceLocation(sourceFeedOverrides: new[] { GetTestLocalFeedPath() }));

            // download 2 packages should only print the message once
            string packagePath = await nuGetPackageDownloader.DownloadPackageAsync(
                TestPackageId,
                TestContext.CancellationToken,
                new NuGetVersion(TestPackageVersion),
                new PackageSourceLocation(sourceFeedOverrides: new[] { GetTestLocalFeedPath() }));

            bufferedReporter.Lines.Should()
                .ContainSingle(
                    CliStrings.NuGetPackageSignatureVerificationSkipped);
            File.Exists(packagePath).Should().BeTrue();
        }

        [TestMethod]
        [OSCondition(OperatingSystems.Windows)]
        public async Task GivenANonSignedSdkItShouldNotPrintMessageInQuiet()
        {
            BufferedReporter bufferedReporter = new BufferedReporter();
            NuGetPackageDownloader nuGetPackageDownloader = new NuGetPackageDownloader(_tempDirectory, null,
                new MockFirstPartyNuGetPackageSigningVerifier(),
                _logger, bufferedReporter, restoreActionConfig: new RestoreActionConfig(NoCache: true), verbosityOptions: VerbosityOptions.quiet);
            await nuGetPackageDownloader.DownloadPackageAsync(
                TestPackageId,
                TestContext.CancellationToken,
                new NuGetVersion(TestPackageVersion),
                new PackageSourceLocation(sourceFeedOverrides: new[] { GetTestLocalFeedPath() }));

            // download 2 packages should only print the message once
            string packagePath = await nuGetPackageDownloader.DownloadPackageAsync(
                TestPackageId,
                TestContext.CancellationToken,
                new NuGetVersion(TestPackageVersion),
                new PackageSourceLocation(sourceFeedOverrides: new[] { GetTestLocalFeedPath() }));

            bufferedReporter.Lines.Should().BeEmpty();
            File.Exists(packagePath).Should().BeTrue();
        }

        [TestMethod]
        [OSCondition(OperatingSystems.Windows)]
        // https://aka.ms/netsdkinternal-certificate-rotate
        public void ItShouldHaveUpdateToDateCertificateSha()
        {
            var samplePackage = DownloadSamplePackage(new PackageId("Microsoft.iOS.Ref"));

            var firstPartyNuGetPackageSigningVerifier = new FirstPartyNuGetPackageSigningVerifier();
            string shaFromPackage = GetShaFromSamplePackage(samplePackage);

            firstPartyNuGetPackageSigningVerifier._firstPartyCertificateThumbprints.Contains(shaFromPackage).Should()
                .BeTrue(
                    $"Add {shaFromPackage} to the _firstPartyCertificateThumbprints of FirstPartyNuGetPackageSigningVerifier class. More info https://aka.ms/netsdkinternal-certificate-rotate");
        }

        [TestMethod]
        [OSCondition(OperatingSystems.Windows | OperatingSystems.Linux)]
        public async Task GivenFirstPartySignatureRequiredItShouldUseFirstPartyVerifierEvenWithSourceMapping()
        {
            NuGetPackageDownloader nuGetPackageDownloader = new(_tempDirectory, null,
                new MockFirstPartyNuGetPackageSigningVerifier(verifyResult: false, commandOutput: "not first party"),
                _logger, restoreActionConfig: new RestoreActionConfig(NoCache: true),
                verifySignatures: true,
                shouldUsePackageSourceMapping: true,
                requireFirstPartySignature: true);

            Func<Task> action = () => nuGetPackageDownloader.DownloadPackageAsync(
                new PackageId("Microsoft.iOS.Ref"), TestContext.CancellationToken, null, includePreview: true,
                packageSourceLocation: new PackageSourceLocation(
                    sourceFeedOverrides: new[] { "https://api.nuget.org/v3/index.json" }));

            (await action.Should().ThrowAsync<NuGetPackageInstallerException>())
                .And.Message.Should().Contain("not first party");
        }

        [TestMethod]
        [OSCondition(OperatingSystems.Windows | OperatingSystems.Linux)]
        public async Task GivenFirstPartySignatureRequiredItShouldVerifyPackagesFromUnsignedRepositories()
        {
            NuGetPackageDownloader nuGetPackageDownloader = new(_tempDirectory, null,
                new MockFirstPartyNuGetPackageSigningVerifier(verifyResult: false, commandOutput: "not first party"),
                _logger, restoreActionConfig: new RestoreActionConfig(NoCache: true),
                verifySignatures: true,
                requireFirstPartySignature: true);

            Func<Task> action = () => nuGetPackageDownloader.DownloadPackageAsync(
                TestPackageId,
                TestContext.CancellationToken,
                new NuGetVersion(TestPackageVersion),
                new PackageSourceLocation(sourceFeedOverrides: new[] { GetTestLocalFeedPath() }));

            (await action.Should().ThrowAsync<NuGetPackageInstallerException>())
                .And.Message.Should().Contain("not first party");
        }

        [TestMethod]
        [OSCondition(OperatingSystems.Windows | OperatingSystems.Linux)]
        [ResourceLock(WellKnownResources.EnvironmentVariables)]
        public async Task WorkloadDownloaderRejectsUnsignedPackageFromLocalFeed()
        {
            string variable = NuGetSignatureVerificationEnabler.DotNetNuGetSignatureVerification;
            string originalValue = Environment.GetEnvironmentVariable(variable);
            try
            {
                Environment.SetEnvironmentVariable(variable, "true");
                var testDirectory = TestAssetsManager.CreateTestDirectory();
                DirectoryPath downloadDirectory = new(testDirectory.Path);
                var downloader = NuGetPackageDownloader.CreateForWorkloads(
                    downloadDirectory,
                    verifyNuGetSignatures: true,
                    currentWorkingDirectory: testDirectory.Path);
                var version = new NuGetVersion(TestPackageVersion);

                Func<Task> action = () => downloader.DownloadPackageAsync(
                    TestPackageId,
                    TestContext.CancellationToken,
                    version,
                    new PackageSourceLocation(sourceFeedOverrides: new[] { GetTestLocalFeedPath() }));

                (await action.Should().ThrowAsync<NuGetPackageInstallerException>())
                    .And.Message.Should().Contain("NU3004")
                    .And.NotContain(CliStrings.PackageNotSignedByMicrosoft);
                File.Exists(new VersionFolderPathResolver(downloadDirectory.Value)
                    .GetPackageFilePath(TestPackageId.ToString(), version)).Should().BeFalse();
            }
            finally
            {
                Environment.SetEnvironmentVariable(variable, originalValue);
            }
        }

        [TestMethod]
        [OSCondition(OperatingSystems.Windows | OperatingSystems.Linux)]
        [ResourceLock(WellKnownResources.EnvironmentVariables)]
        [DataRow("Microsoft.NET.Sdk.Android.Manifest-10.0.100", "36.1.118", true)]
        [DataRow("Newtonsoft.Json", "13.0.3", false)]
        public async Task WorkloadDownloaderRequiresMicrosoftAuthorSignature(string id, string packageVersion, bool isFirstParty)
        {
            string variable = NuGetSignatureVerificationEnabler.DotNetNuGetSignatureVerification;
            string originalValue = Environment.GetEnvironmentVariable(variable);
            try
            {
                Environment.SetEnvironmentVariable(variable, "true");
                var testDirectory = TestAssetsManager.CreateTestDirectory(identifier: id);
                var packageId = new PackageId(id);
                var version = new NuGetVersion(packageVersion);
                var source = new PackageSourceLocation(sourceFeedOverrides: new[] { "https://api.nuget.org/v3/index.json" });
                var unverifiedDownloader = new NuGetPackageDownloader(
                    new DirectoryPath(Path.Combine(testDirectory.Path, "unverified")),
                    currentWorkingDirectory: testDirectory.Path);
                string packagePath = await unverifiedDownloader.DownloadPackageAsync(
                    packageId, TestContext.CancellationToken, version, source);

                bool hasValidSignature = FirstPartyNuGetPackageSigningVerifier.NuGetVerify(
                    new FilePath(packagePath), TestContext.CancellationToken, out string output, testDirectory.Path);
                hasValidSignature.Should().BeTrue(output);

                DirectoryPath downloadDirectory = new(Path.Combine(testDirectory.Path, "workload"));
                var downloader = NuGetPackageDownloader.CreateForWorkloads(
                    downloadDirectory,
                    verifyNuGetSignatures: true,
                    currentWorkingDirectory: testDirectory.Path);
                Func<Task<string>> download = () => downloader.DownloadPackageAsync(
                    packageId, TestContext.CancellationToken, version, source);

                if (isFirstParty)
                {
                    File.Exists(await download()).Should().BeTrue();
                }
                else
                {
                    (await download.Should().ThrowAsync<NuGetPackageInstallerException>())
                        .And.Message.Should().Contain(CliStrings.PackageNotSignedByMicrosoft);
                    File.Exists(new VersionFolderPathResolver(downloadDirectory.Value)
                        .GetPackageFilePath(id, version)).Should().BeFalse();
                }
            }
            finally
            {
                Environment.SetEnvironmentVariable(variable, originalValue);
            }
        }

        private string DownloadSamplePackage(PackageId packageId)
        {
            NuGetPackageDownloader nuGetPackageDownloader = new(_tempDirectory, null,
                new MockFirstPartyNuGetPackageSigningVerifier(),
                _logger, restoreActionConfig: new RestoreActionConfig(NoCache: true));

            return ExponentialRetry.ExecuteWithRetry<string>(
                    action: DownloadMostRecentSamplePackageFromPublicFeed,
                    shouldStopRetry: result => result != null,
                    maxRetryCount: 3,
                    timer: () => ExponentialRetry.Timer(ExponentialRetry.Intervals, TestContext.CancellationToken),
                    taskDescription: "Run command while retry transient restore error")
                .ConfigureAwait(false).GetAwaiter().GetResult();

            string DownloadMostRecentSamplePackageFromPublicFeed()
            {
                try
                {
                    return nuGetPackageDownloader.DownloadPackageAsync(
                            new PackageId("Microsoft.iOS.Ref"), TestContext.CancellationToken, null, includePreview: true,
                            packageSourceLocation: new PackageSourceLocation(
                                sourceFeedOverrides: new[] { "https://api.nuget.org/v3/index.json" })).GetAwaiter()
                        .GetResult();
                }
                catch (Exception)
                {
                    return null;
                }
            }
        }

        [TestMethod]
        [OSCondition(OperatingSystems.Windows)]
        public void GivenFirstPartyPackageItShouldReturnTrue()
        {
            var iosSamplePackage = DownloadSamplePackage(new PackageId("Microsoft.iOS.Ref"));
            var androidSamplePackage = DownloadSamplePackage(new PackageId("Microsoft.Android.Ref"));
            var mauiSamplePackage = DownloadSamplePackage(new PackageId("Microsoft.NET.Sdk.Maui.Manifest-8.0.100-rc.1.Msi.x64"));

            var package = new FirstPartyNuGetPackageSigningVerifier();
            package.IsFirstParty(new FilePath(iosSamplePackage), TestContext.CancellationToken).Should().BeTrue();
            package.IsFirstParty(new FilePath(androidSamplePackage), TestContext.CancellationToken).Should().BeTrue();
            package.IsFirstParty(new FilePath(mauiSamplePackage), TestContext.CancellationToken).Should().BeTrue();
        }

        private string GetShaFromSamplePackage(string samplePackage)
        {
            using (var packageReader = new PackageArchiveReader(samplePackage))
            {
                PrimarySignature primarySignature = packageReader.GetPrimarySignatureAsync(CancellationToken.None).GetAwaiter().GetResult();
                using (IX509CertificateChain certificateChain = SignatureUtility.GetCertificateChain(primarySignature))
                {
                    return certificateChain.First().GetCertHashString(HashAlgorithmName.SHA256);
                }
            }
        }

        private static DirectoryPath GetUniqueTempProjectPathEachTest()
        {
            DirectoryPath tempProjectDirectory =
                new DirectoryPath(Path.GetTempPath()).WithSubDirectories(Path.GetRandomFileName());

            return tempProjectDirectory;
        }

        private static void WriteNugetConfigFileToPointToTheFeed(IFileSystem fileSystem, FilePath? filePath)
        {
            if (!filePath.HasValue) return;

            fileSystem.Directory.CreateDirectory(filePath.Value.GetDirectoryPath().Value);

            fileSystem.File.WriteAllText(filePath.Value.Value, FormatNuGetConfig(
                GetTestLocalFeedPath()));
        }

        public static string FormatNuGetConfig(string localFeedPath)
        {
            const string template = @"<?xml version=""1.0"" encoding=""utf-8""?>
<configuration>
<packageSources>
<!--To inherit the global NuGet package sources remove the <clear/> line below -->
<clear />
<add key=""Test Source"" value=""{0}"" />
<add key=""dotnet-public"" value=""https://pkgs.dev.azure.com/dnceng/public/_packaging/dotnet-public/nuget/v3/index.json"" />
<add key=""myget-legacy"" value=""https://pkgs.dev.azure.com/dnceng/public/_packaging/myget-legacy/nuget/v3/index.json"" />
</packageSources>
</configuration>";
            return string.Format(template, localFeedPath);
        }

        private static FilePath GenerateRandomNugetConfigFilePath()
        {
            const string nugetConfigName = "nuget.config";
            string tempPathForNugetConfigWithWhiteSpace =
                Path.Combine(Path.GetTempPath(),
                    Path.GetRandomFileName() + " " + Path.GetRandomFileName());

            FilePath nugetConfigFullPath =
                new(Path.GetFullPath(Path.Combine(tempPathForNugetConfigWithWhiteSpace, nugetConfigName)));
            return nugetConfigFullPath;
        }

        private static string GetTestLocalFeedPath() =>
            Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location), "TestAssetLocalNugetFeed");

        [TestMethod]
        public async Task RejectsAdditionalSourceFeedsWhenMappingActive()
        {
            var mappingRules = new Dictionary<string, IReadOnlyList<string>>
            {
                { "feed1", new List<string> { "PackageX.*" } }
            };
            var mapping = new PackageSourceMapping(new ReadOnlyDictionary<string, IReadOnlyList<string>>(mappingRules));
            string someFeed = GetTestLocalFeedPath();

            var download = () => _toolInstaller.DownloadPackageAsync(
                TestPackageId,
                TestContext.CancellationToken,
                new NuGetVersion(TestPackageVersion),
                new PackageSourceLocation(additionalSourceFeeds: new[] { someFeed }),
                packageSourceMapping: mapping);
            
            (await download.Should().ThrowAsync<NuGetPackageInstallerException>())
                .Which.Message.Should().Contain(CliStrings.CannotUseAddSourceWithSourceMapping);
        }
    }
}
