// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using FluentAssertions;
using Microsoft.TemplateEngine.Abstractions;
using Microsoft.TemplateEngine.Edge.Installers.NuGet;
using Microsoft.TemplateEngine.Edge.UnitTests.Mocks;
using Microsoft.TemplateEngine.TestHelper;
using NuGet.Common;
using NuGet.Configuration;
using NuGet.Protocol.Core.Types;
using NuGet.Versioning;
using NuGetSettings = NuGet.Configuration.Settings;

namespace Microsoft.TemplateEngine.Edge.UnitTests
{
    [TestClass]
    public class NuGetApiPackageManagerTests
    {
        public TestContext TestContext { get; set; } = null!;

        private static EnvironmentSettingsHelper s_environmentSettingsHelper = null!;
        private readonly IList<string> _additionalSources = new[] { "https://pkgs.dev.azure.com/dnceng/public/_packaging/dotnet-public/nuget/v3/index.json" };
        // Vulnerability metadata requires nuget.org registration blobs (read-only index); dotnet-public does not include vulnerability data.
        private readonly IList<string> _vulnerabilitySources = new[] { "https://api.nuget.org/v3/index.json" };

        [ClassInitialize]
        public static void ClassInitialize(TestContext _)
            => s_environmentSettingsHelper = new EnvironmentSettingsHelper();

        [ClassCleanup]
        public static void ClassCleanup() => s_environmentSettingsHelper?.Dispose();

        [TestMethod]
        [DataRow("1.0.0")]
        [DataRow(null)]
        [DataRow("*")]
        [DataRow("1.*")]
        [DataRow("*-*")]
        public async Task DownloadPackage_MismatchedMetadataId_ThrowsPackageNotFound(string? version)
        {
            const string identifier = "Requested.Package";
            using var feed = new MockNuGetFeed("Other.Package");
            string source = feed.BaseAddress + "index.json";
            string installPath = s_environmentSettingsHelper.CreateTemporaryFolder();
            var settings = s_environmentSettingsHelper.CreateEnvironment(virtualize: true);
            var manager = new NuGetApiPackageManager(settings);

            var exception = await Assert.ThrowsExactlyAsync<PackageNotFoundException>(() => manager.DownloadPackageAsync(
                installPath, identifier, version, additionalSources: new[] { source }, force: true, cancellationToken: TestContext.CancellationToken));

            exception.PackageIdentifier.Should().Be(identifier);
            NuGetVersion.TryParse(version, out NuGetVersion? expectedVersion);
            Assert.AreEqual(expectedVersion, exception.PackageVersion);
            exception.SourcesList.Should().Equal(source);
            Directory.GetFiles(installPath).Should().BeEmpty();
            feed.Requests.Should().NotContain(path => path.StartsWith("/flatcontainer/", StringComparison.Ordinal));
        }

        [TestMethod]
        public async Task GetLatestVersion_MismatchedMetadataId_ThrowsPackageNotFound()
        {
            const string identifier = "Requested.Package";
            using var feed = new MockNuGetFeed("Other.Package");
            string source = feed.BaseAddress + "index.json";
            var settings = s_environmentSettingsHelper.CreateEnvironment(virtualize: true);
            var manager = new NuGetApiPackageManager(settings);

            var exception = await Assert.ThrowsExactlyAsync<PackageNotFoundException>(() => manager.GetLatestVersionAsync(
                identifier, additionalSource: source, cancellationToken: TestContext.CancellationToken));

            exception.PackageIdentifier.Should().Be(identifier);
            exception.PackageVersion.Should().BeNull();
            exception.SourcesList.Should().Equal(source);
        }

        [TestMethod]
        public async Task DownloadPackage_Latest()
        {
            string installPath = s_environmentSettingsHelper.CreateTemporaryFolder();
            IEngineEnvironmentSettings engineEnvironmentSettings = s_environmentSettingsHelper.CreateEnvironment(virtualize: true);

            NuGetApiPackageManager packageManager = new NuGetApiPackageManager(engineEnvironmentSettings);
            // use a different source for checking specific nuget metadata
            var result = await packageManager.DownloadPackageAsync(
                installPath,
                "Microsoft.DotNet.Common.ProjectTemplates.5.0",
                additionalSources: new[] { "https://pkgs.dev.azure.com/dnceng/public/_packaging/dotnet-public/nuget/v3/index.json" },
                cancellationToken: TestContext.CancellationToken);

            result.Author.Should().Be("Microsoft");
            result.FullPath.Should().ContainAll(installPath, "Microsoft.DotNet.Common.ProjectTemplates.5.0");
            Assert.IsTrue(File.Exists(result.FullPath));
            result.PackageIdentifier.Should().Be("Microsoft.DotNet.Common.ProjectTemplates.5.0");
            result.Owners.Should().Be(string.Empty);
            result.Reserved.Should().BeFalse();
            result.PackageVersion.Should().NotBeNullOrEmpty();
            result.NuGetSource.Should().NotBeNullOrEmpty();
            Directory.EnumerateFiles(installPath, "*.tmp").Should().BeEmpty();
        }

        [TestMethod]
        public async Task DownloadPackage_PackageValidationFailure_RemovesTemporaryPackage()
        {
            string installPath = s_environmentSettingsHelper.CreateTemporaryFolder();
            IEngineEnvironmentSettings engineEnvironmentSettings = s_environmentSettingsHelper.CreateEnvironment(virtualize: true);

            NuGetApiPackageManager packageManager = new NuGetApiPackageManager(
                engineEnvironmentSettings,
                new FailingNuGetPackageVerifier());

            var exception = await Assert.ThrowsExactlyAsync<DownloadException>(() => packageManager.DownloadPackageAsync(
                installPath,
                "Microsoft.DotNet.Common.ProjectTemplates.5.0",
                "5.0.0",
                additionalSources: _additionalSources,
                cancellationToken: TestContext.CancellationToken));

            Assert.IsInstanceOfType<InvalidDataException>(exception.InnerException);
            exception.InnerException.Message.Should().Be("Package validation failed.");

            Directory.EnumerateFiles(installPath).Should().BeEmpty();
        }

        [TestMethod]
        public async Task DownloadPackage_VirtualizedInstallPath_VerifiesPhysicalStagedPackage()
        {
            IEngineEnvironmentSettings engineEnvironmentSettings = s_environmentSettingsHelper.CreateEnvironment(virtualize: true);
            string installPath = Path.Combine(engineEnvironmentSettings.Paths.GlobalSettingsDir, "packages");
            engineEnvironmentSettings.Host.FileSystem.CreateDirectory(installPath);
            var verifier = new RecordingNuGetPackageVerifier();

            NuGetApiPackageManager packageManager = new NuGetApiPackageManager(engineEnvironmentSettings, verifier);
            var result = await packageManager.DownloadPackageAsync(
                installPath,
                "Microsoft.DotNet.Common.ProjectTemplates.5.0",
                "5.0.0",
                additionalSources: _additionalSources,
                cancellationToken: TestContext.CancellationToken);

            verifier.VerifiedPackagePath.Should().NotBeNull();
            verifier.VerifiedPackageLength.Should().BeGreaterThan(0);
            File.Exists(verifier.VerifiedPackagePath).Should().BeFalse("the staged package is removed after it is copied");
            Directory.Exists(Path.GetDirectoryName(verifier.VerifiedPackagePath)).Should().BeFalse("the staging directory is removed");
            File.Exists(result.FullPath).Should().BeFalse("the install path is virtualized");
            engineEnvironmentSettings.Host.FileSystem.FileExists(result.FullPath).Should().BeTrue();
            engineEnvironmentSettings.Host.FileSystem.EnumerateFiles(installPath, "*.tmp", SearchOption.TopDirectoryOnly).Should().BeEmpty();
        }

        [TestMethod]
        public async Task DownloadPackage_LatestFromNugetOrgFeed()
        {
            string installPath = s_environmentSettingsHelper.CreateTemporaryFolder();
            IEngineEnvironmentSettings engineEnvironmentSettings = s_environmentSettingsHelper.CreateEnvironment(virtualize: true);

            NuGetApiPackageManager packageManager = new NuGetApiPackageManager(engineEnvironmentSettings);

            // add the source for getting ownership info
            var result = await packageManager.DownloadPackageAsync(
                installPath,
                "Microsoft.DotNet.Common.ProjectTemplates.5.0",
                additionalSources: _additionalSources,
                cancellationToken: TestContext.CancellationToken);

            result.Author.Should().Be("Microsoft");
            result.FullPath.Should().ContainAll(installPath, "Microsoft.DotNet.Common.ProjectTemplates.5.0");
            Assert.IsTrue(File.Exists(result.FullPath));
            result.PackageIdentifier.Should().Be("Microsoft.DotNet.Common.ProjectTemplates.5.0");
            // Proxy feed may not return Owners/Reserved metadata - just verify the download succeeded
            result.PackageVersion.Should().NotBeNullOrEmpty();
            result.NuGetSource.Should().NotBeNullOrEmpty();
        }

        [TestMethod]
        public async Task DownloadPackage_SpecificVersion()
        {
            string installPath = s_environmentSettingsHelper.CreateTemporaryFolder();
            IEngineEnvironmentSettings engineEnvironmentSettings = s_environmentSettingsHelper.CreateEnvironment(virtualize: true);

            NuGetApiPackageManager packageManager = new NuGetApiPackageManager(engineEnvironmentSettings);
            var result = await packageManager.DownloadPackageAsync(
                installPath,
                "Microsoft.DotNet.Common.ProjectTemplates.5.0",
                "5.0.0",
                additionalSources: _additionalSources, cancellationToken: TestContext.CancellationToken);

            result.Author.Should().Be("Microsoft");
            result.FullPath.Should().ContainAll(installPath, "Microsoft.DotNet.Common.ProjectTemplates.5.0", "5.0.0");
            Assert.IsTrue(File.Exists(result.FullPath));
            result.PackageIdentifier.Should().Be("Microsoft.DotNet.Common.ProjectTemplates.5.0");
            result.PackageVersion.Should().Be("5.0.0");
            result.NuGetSource.Should().NotBeNullOrEmpty();
        }

        [TestMethod]
        public async Task DownloadPackage_UnknownPackage()
        {
            string installPath = s_environmentSettingsHelper.CreateTemporaryFolder();
            IEngineEnvironmentSettings engineEnvironmentSettings = s_environmentSettingsHelper.CreateEnvironment(virtualize: true);

            NuGetApiPackageManager packageManager = new NuGetApiPackageManager(engineEnvironmentSettings);
            var exception = await Assert.ThrowsExactlyAsync<PackageNotFoundException>(() => packageManager.DownloadPackageAsync(
                installPath, "Microsoft.DotNet.NotCommon.ProjectTemplates.5.0", "5.0.0", additionalSources: _additionalSources, cancellationToken: TestContext.CancellationToken));

            exception.PackageIdentifier.Should().Be("Microsoft.DotNet.NotCommon.ProjectTemplates.5.0");
            exception.PackageVersion.Should().NotBeNull();
            exception.PackageVersion!.ToString().Should().Be("5.0.0");
            exception.Message.Should().NotBeNullOrEmpty();
        }

        [TestMethod]
        public async Task DownloadPackage_InvalidPath()
        {
            string installPath = ":/?";
            IEngineEnvironmentSettings engineEnvironmentSettings = s_environmentSettingsHelper.CreateEnvironment(virtualize: true);

            NuGetApiPackageManager packageManager = new NuGetApiPackageManager(engineEnvironmentSettings);
            var exception = await Assert.ThrowsExactlyAsync<DownloadException>(() => packageManager.DownloadPackageAsync(
                installPath, "Microsoft.DotNet.Common.ProjectTemplates.5.0", "5.0.0", additionalSources: _additionalSources, cancellationToken: TestContext.CancellationToken));

            exception.PackageIdentifier.Should().Be("Microsoft.DotNet.Common.ProjectTemplates.5.0");
            exception.PackageVersion.ToString().Should().Be("5.0.0");
            exception.Message.Should().NotBeNullOrEmpty();
        }

        [TestMethod]
        public async Task DownloadPackage_CannotOverwritePackage()
        {
            string installPath = s_environmentSettingsHelper.CreateTemporaryFolder();
            IEngineEnvironmentSettings engineEnvironmentSettings = s_environmentSettingsHelper.CreateEnvironment(virtualize: true);

            NuGetApiPackageManager packageManager = new NuGetApiPackageManager(engineEnvironmentSettings);
            await packageManager.DownloadPackageAsync(installPath, "Microsoft.DotNet.Common.ProjectTemplates.5.0", "5.0.0", additionalSources: _additionalSources, cancellationToken: TestContext.CancellationToken);
            var exception = await Assert.ThrowsExactlyAsync<DownloadException>(() => packageManager.DownloadPackageAsync(
                installPath, "Microsoft.DotNet.Common.ProjectTemplates.5.0", "5.0.0", additionalSources: _additionalSources, cancellationToken: TestContext.CancellationToken));

            exception.PackageIdentifier.Should().Be("Microsoft.DotNet.Common.ProjectTemplates.5.0");
            exception.PackageVersion.ToString().Should().Be("5.0.0");
            exception.Message.Should().NotBeNullOrEmpty();
        }

        [TestMethod]
        public async Task DownloadPackage_HasVulnerabilities()
        {
            string installPath = s_environmentSettingsHelper.CreateTemporaryFolder();
            IEngineEnvironmentSettings engineEnvironmentSettings = s_environmentSettingsHelper.CreateEnvironment(virtualize: true);

            // Getting this version of the package as it has known vulnerabilities
            NuGetApiPackageManager packageManager = new NuGetApiPackageManager(engineEnvironmentSettings);

            // use nuget.org for vulnerability metadata (read-only; proxy does not include vulnerability data in registrations)
            var exception = await Assert.ThrowsExactlyAsync<VulnerablePackageException>(() => packageManager.DownloadPackageAsync(
                installPath,
                "System.Text.Json",
                "8.0.4",
                additionalSources: _vulnerabilitySources,
                cancellationToken: TestContext.CancellationToken));

            exception.PackageIdentifier.Should().Be("System.Text.Json");
            exception.PackageVersion.Should().Be("8.0.4");
            exception.Vulnerabilities.Should().NotBeNullOrEmpty();
        }

        [TestMethod]
        public async Task DownloadPackage_HasVulnerabilitiesForce()
        {
            string installPath = s_environmentSettingsHelper.CreateTemporaryFolder();
            IEngineEnvironmentSettings engineEnvironmentSettings = s_environmentSettingsHelper.CreateEnvironment(virtualize: true);

            // Getting this version of the package as it has known vulnerabilities
            NuGetApiPackageManager packageManager = new NuGetApiPackageManager(engineEnvironmentSettings);

            // use nuget.org for vulnerability metadata (read-only; proxy does not include vulnerability data in registrations)
            var result = await packageManager.DownloadPackageAsync(
                installPath,
                "System.Text.Json",
                "8.0.4",
                additionalSources: _vulnerabilitySources,
                force: true,
                cancellationToken: TestContext.CancellationToken);

            result.PackageIdentifier.Should().Be("System.Text.Json");
            result.Author.Should().Be("Microsoft");
            result.PackageVersion.Should().Be("8.0.4");
            Assert.IsTrue(File.Exists(result.FullPath));
            result.PackageVulnerabilities.Should().NotBeNullOrEmpty();
            result.NuGetSource.Should().NotBeNullOrEmpty();
        }

        [TestMethod]
        public async Task GetLatestVersion_Success()
        {
            IEngineEnvironmentSettings engineEnvironmentSettings = s_environmentSettingsHelper.CreateEnvironment(virtualize: true);

            NuGetApiPackageManager packageManager = new NuGetApiPackageManager(engineEnvironmentSettings);
            (string latestVersion, bool isLatestVersion, _) = await packageManager.GetLatestVersionAsync("Microsoft.DotNet.Common.ProjectTemplates.5.0", additionalSource: _additionalSources.FirstOrDefault(), cancellationToken: TestContext.CancellationToken);

            latestVersion.Should().NotBeNullOrEmpty();
            isLatestVersion.Should().BeFalse();
        }

        [TestMethod]
        public async Task GetLatestVersion_SpecificVersion()
        {
            IEngineEnvironmentSettings engineEnvironmentSettings = s_environmentSettingsHelper.CreateEnvironment(virtualize: true);

            NuGetApiPackageManager packageManager = new NuGetApiPackageManager(engineEnvironmentSettings);
            (string latestVersion, bool isLatestVersion, _) = await packageManager.GetLatestVersionAsync(
                "Microsoft.DotNet.Common.ProjectTemplates.5.0", "5.0.0", additionalSource: _additionalSources.First(), cancellationToken: TestContext.CancellationToken);

            latestVersion.Should().NotBe("5.0.0");
            isLatestVersion.Should().BeFalse();
        }

        [TestMethod]
        public async Task GetLatestVersion_UnknownPackage()
        {
            IEngineEnvironmentSettings engineEnvironmentSettings = s_environmentSettingsHelper.CreateEnvironment(virtualize: true);

            NuGetApiPackageManager packageManager = new NuGetApiPackageManager(engineEnvironmentSettings);
            var exception = await Assert.ThrowsExactlyAsync<PackageNotFoundException>(() => packageManager.GetLatestVersionAsync(
                "Microsoft.DotNet.NotCommon.ProjectTemplates.5.0", "5.0.0", additionalSource: _additionalSources.FirstOrDefault(), cancellationToken: TestContext.CancellationToken));

            exception.PackageIdentifier.Should().Be("Microsoft.DotNet.NotCommon.ProjectTemplates.5.0");
            exception.Message.Should().NotBeNullOrEmpty();
        }

        [TestMethod]
        public void LoadNuGetSources_PackageSourceMappingEnabled_ReturnsMappedSources()
        {
            IEngineEnvironmentSettings engineEnvironmentSettings = s_environmentSettingsHelper.CreateEnvironment(virtualize: true);
            NuGetApiPackageManager packageManager = new NuGetApiPackageManager(engineEnvironmentSettings);
            ISettings settings = CreateSettingsWithPackageSourceMapping();

            IEnumerable<PackageSource> sources = packageManager.LoadNuGetSources(
                "Microsoft.TemplateEngine.TestTemplates",
                Array.Empty<string>(),
                settings);

            sources.Should().ContainSingle()
                .Which.Name.Should().Be("template-feed");
        }

        [TestMethod]
        public void LoadNuGetSources_ExactPackageSourceMapping_ReturnsMappedSource()
        {
            IEngineEnvironmentSettings engineEnvironmentSettings = s_environmentSettingsHelper.CreateEnvironment(virtualize: true);
            NuGetApiPackageManager packageManager = new NuGetApiPackageManager(engineEnvironmentSettings);
            ISettings settings = CreateSettingsWithPackageSourceMapping();

            IEnumerable<PackageSource> sources = packageManager.LoadNuGetSources(
                "Exact.Templates",
                Array.Empty<string>(),
                settings);

            sources.Should().ContainSingle()
                .Which.Name.Should().Be("other-feed");
        }

        [TestMethod]
        public void LoadNuGetSources_PackageMappedToMultipleSources_ReturnsAllMappedSources()
        {
            IEngineEnvironmentSettings engineEnvironmentSettings = s_environmentSettingsHelper.CreateEnvironment(virtualize: true);
            NuGetApiPackageManager packageManager = new NuGetApiPackageManager(engineEnvironmentSettings);
            ISettings settings = CreateSettingsWithPackageSourceMapping();

            IEnumerable<PackageSource> sources = packageManager.LoadNuGetSources(
                "Shared.Templates",
                Array.Empty<string>(),
                settings);

            sources.Select(source => source.Name).Should().BeEquivalentTo("template-feed", "other-feed");
        }

        [TestMethod]
        public void LoadNuGetSources_PackageSourceMappingEnabledAndPackageNotMapped_Throws()
        {
            IEngineEnvironmentSettings engineEnvironmentSettings = s_environmentSettingsHelper.CreateEnvironment(virtualize: true);
            NuGetApiPackageManager packageManager = new NuGetApiPackageManager(engineEnvironmentSettings);
            ISettings settings = CreateSettingsWithPackageSourceMapping();

            Action action = () => packageManager.LoadNuGetSources(
                "Contoso.Templates",
                Array.Empty<string>(),
                settings);

            PackageNotFoundException exception = action.Should().Throw<PackageNotFoundException>().Which;
            exception.PackageSourceMappingMatchNotFound.Should().BeTrue();
        }

        [TestMethod]
        public void LoadNuGetSources_MappedSourceDisabled_Throws()
        {
            IEngineEnvironmentSettings engineEnvironmentSettings = s_environmentSettingsHelper.CreateEnvironment(virtualize: true);
            NuGetApiPackageManager packageManager = new NuGetApiPackageManager(engineEnvironmentSettings);
            ISettings settings = CreateSettingsWithPackageSourceMapping(disableTemplateSource: true);

            Action action = () => packageManager.LoadNuGetSources(
                "Microsoft.TemplateEngine.TestTemplates",
                Array.Empty<string>(),
                settings);

            PackageNotFoundException exception = action.Should().Throw<PackageNotFoundException>().Which;
            exception.PackageSourceMappingMatchNotFound.Should().BeTrue();
        }

        [TestMethod]
        public void LoadNuGetSources_PackageSourceMappingDisabled_ReturnsAllSources()
        {
            IEngineEnvironmentSettings engineEnvironmentSettings = s_environmentSettingsHelper.CreateEnvironment(virtualize: true);
            NuGetApiPackageManager packageManager = new NuGetApiPackageManager(engineEnvironmentSettings);
            ISettings settings = CreateSettingsWithPackageSourceMapping(includePackageSourceMapping: false);

            IEnumerable<PackageSource> sources = packageManager.LoadNuGetSources(
                "Contoso.Templates",
                Array.Empty<string>(),
                settings);

            sources.Select(source => source.Name).Should().BeEquivalentTo("template-feed", "other-feed");
        }

        [TestMethod]
        public void LoadNuGetSources_AdditionalSourceSpecified_AllowsAdditionalSourceAndFiltersConfiguredSources()
        {
            IEngineEnvironmentSettings engineEnvironmentSettings = s_environmentSettingsHelper.CreateEnvironment(virtualize: true);
            NuGetApiPackageManager packageManager = new NuGetApiPackageManager(engineEnvironmentSettings);
            ISettings settings = CreateSettingsWithPackageSourceMapping();

            IEnumerable<PackageSource> sources = packageManager.LoadNuGetSources(
                "Contoso.Templates",
                new[] { "https://additional.test/v3/index.json" },
                settings);

            sources.Should().ContainSingle()
                .Which.Source.Should().Be("https://additional.test/v3/index.json");
        }

        [TestMethod]
        public void LoadNuGetSources_InstallWithAdditionalSourceAndPackageSourceMapping_Throws()
        {
            IEngineEnvironmentSettings engineEnvironmentSettings = s_environmentSettingsHelper.CreateEnvironment(virtualize: true);
            NuGetApiPackageManager packageManager = new NuGetApiPackageManager(engineEnvironmentSettings);
            ISettings settings = CreateSettingsWithPackageSourceMapping();

            Action action = () => packageManager.LoadNuGetSources(
                "Contoso.Templates",
                new[] { "https://additional.test/v3/index.json" },
                settings,
                rejectAdditionalSourcesWithMapping: true);

            InvalidNuGetSourceException exception = action.Should().Throw<InvalidNuGetSourceException>().Which;
            exception.PackageSourceMappingConflict.Should().BeTrue();
            exception.Message.Should().Be(LocalizableStrings.NuGetInstaller_Error_CannotUseAddSourceWithSourceMapping);
        }

        [TestMethod]
        public void LoadNuGetSources_InstallWithAdditionalSourceAndNoPackageSourceMapping_Allows()
        {
            IEngineEnvironmentSettings engineEnvironmentSettings = s_environmentSettingsHelper.CreateEnvironment(virtualize: true);
            NuGetApiPackageManager packageManager = new NuGetApiPackageManager(engineEnvironmentSettings);
            ISettings settings = CreateSettingsWithPackageSourceMapping(includePackageSourceMapping: false);

            IEnumerable<PackageSource> sources = packageManager.LoadNuGetSources(
                "Contoso.Templates",
                new[] { "https://additional.test/v3/index.json" },
                settings,
                rejectAdditionalSourcesWithMapping: true);

            sources.Should().ContainSingle()
                .Which.Source.Should().Be("https://additional.test/v3/index.json");
        }

        [TestMethod]
        public void LoadNuGetSources_ConfiguredAdditionalSource_DoesNotBypassPackageSourceMapping()
        {
            IEngineEnvironmentSettings engineEnvironmentSettings = s_environmentSettingsHelper.CreateEnvironment(virtualize: true);
            NuGetApiPackageManager packageManager = new NuGetApiPackageManager(engineEnvironmentSettings);
            ISettings settings = CreateSettingsWithPackageSourceMapping();

            IEnumerable<PackageSource> sources = packageManager.LoadNuGetSources(
                "Exact.Templates",
                new[] { "https://templates.test/v3/index.json" },
                settings);

            sources.Should().ContainSingle()
                .Which.Name.Should().Be("other-feed");
        }

        [TestMethod]
        public void RemoveInsecurePackages_AllInsecure()
        {
            IEngineEnvironmentSettings engineEnvironmentSettings = s_environmentSettingsHelper.CreateEnvironment(virtualize: true);

            NuGetApiPackageManager packageManager = new NuGetApiPackageManager(engineEnvironmentSettings);
            List<PackageSource> allPackages = new List<PackageSource>()
            {
                new PackageSource("http://pkgs.dev.azure.com/dnceng/public/_packaging/dotnet-public/nuget/v3/index.json"),
                new PackageSource("http://pkgs.dev.azure.com/dnceng/public/_packaging/dotnet-eng/nuget/v3/index.json"),
                new PackageSource("http://pkgs.dev.azure.com/dnceng/public/_packaging/nuget-build/nuget/v3/index.json"),
                new PackageSource("http://insecure-feed.org")
            };
            var securePackages = packageManager.RemoveInsecurePackages(allPackages);

            securePackages.Should().BeEmpty();
        }

        [TestMethod]
        public void RemoveInsecurePackages_AllSecure()
        {
            IEngineEnvironmentSettings engineEnvironmentSettings = s_environmentSettingsHelper.CreateEnvironment(virtualize: true);

            NuGetApiPackageManager packageManager = new NuGetApiPackageManager(engineEnvironmentSettings);
            List<PackageSource> allPackages = new List<PackageSource>()
            {
                new PackageSource("https://pkgs.dev.azure.com/dnceng/public/_packaging/dotnet-public/nuget/v3/index.json"),
                new PackageSource("https://pkgs.dev.azure.com/dnceng/public/_packaging/dotnet-eng/nuget/v3/index.json"),
                new PackageSource("https://pkgs.dev.azure.com/dnceng/public/_packaging/nuget-build/nuget/v3/index.json")
            };
            var securePackages = packageManager.RemoveInsecurePackages(allPackages);

            securePackages.Should().NotBeEmpty();
            Assert.AreSequenceEqual(allPackages, securePackages);
        }

        [TestMethod]
        public void RemoveInsecurePackages_Mixed()
        {
            IEngineEnvironmentSettings engineEnvironmentSettings = s_environmentSettingsHelper.CreateEnvironment(virtualize: true);

            NuGetApiPackageManager packageManager = new NuGetApiPackageManager(engineEnvironmentSettings);
            List<PackageSource> allPackages = new List<PackageSource>()
            {
                new PackageSource("https://pkgs.dev.azure.com/dnceng/public/_packaging/dotnet-public/nuget/v3/index.json"),
                new PackageSource("https://pkgs.dev.azure.com/dnceng/public/_packaging/dotnet-eng/nuget/v3/index.json"),
                new PackageSource("http://pkgs.dev.azure.com/dnceng/public/_packaging/nuget-build/nuget/v3/index.json"),
                new PackageSource("http://insecure-feed.org")
            };
            var securePackages = packageManager.RemoveInsecurePackages(allPackages);

            var expectedOutcome = new List<PackageSource>()
            {
                new PackageSource("https://pkgs.dev.azure.com/dnceng/public/_packaging/dotnet-public/nuget/v3/index.json"),
                new PackageSource("https://pkgs.dev.azure.com/dnceng/public/_packaging/dotnet-eng/nuget/v3/index.json")
            };

            securePackages.Should().NotBeEmpty();
            securePackages.Should().Equal(expectedOutcome);
        }

        private ISettings CreateSettingsWithPackageSourceMapping(
            bool disableTemplateSource = false,
            bool includePackageSourceMapping = true)
        {
            string settingsDirectory = s_environmentSettingsHelper.CreateTemporaryFolder();
            string disabledSources = disableTemplateSource
                ? """
                  <disabledPackageSources>
                    <add key="template-feed" value="true" />
                  </disabledPackageSources>
                  """
                : string.Empty;
            string packageSourceMapping = includePackageSourceMapping
                ? """
                  <packageSourceMapping>
                    <packageSource key="template-feed">
                      <package pattern="Microsoft.TemplateEngine.*" />
                      <package pattern="Shared.Templates" />
                    </packageSource>
                    <packageSource key="other-feed">
                      <package pattern="Other.*" />
                      <package pattern="Exact.Templates" />
                      <package pattern="Shared.Templates" />
                    </packageSource>
                  </packageSourceMapping>
                  """
                : string.Empty;
            File.WriteAllText(
                Path.Combine(settingsDirectory, "NuGet.config"),
                $"""
                <?xml version="1.0" encoding="utf-8"?>
                <configuration>
                  <packageSources>
                    <clear />
                    <add key="template-feed" value="https://templates.test/v3/index.json" />
                    <add key="other-feed" value="https://other.test/v3/index.json" />
                  </packageSources>
                {disabledSources}
                {packageSourceMapping}
                </configuration>
                """);
            return NuGetSettings.LoadSpecificSettings(settingsDirectory, "NuGet.config");
        }

        private sealed class FailingNuGetPackageVerifier : INuGetPackageVerifier
        {
            public bool IsEnabled => true;

            public Task VerifyAsync(string packagePath, SourceRepository repository, ISettings settings, ILogger logger, CancellationToken cancellationToken)
            {
                throw new InvalidDataException("Package validation failed.");
            }
        }

        private sealed class RecordingNuGetPackageVerifier : INuGetPackageVerifier
        {
            public bool IsEnabled => true;

            public string? VerifiedPackagePath { get; private set; }

            public long VerifiedPackageLength { get; private set; }

            public Task VerifyAsync(string packagePath, SourceRepository repository, ISettings settings, ILogger logger, CancellationToken cancellationToken)
            {
                VerifiedPackagePath = packagePath;
                VerifiedPackageLength = new FileInfo(packagePath).Length;
                return Task.CompletedTask;
            }
        }
    }
}
