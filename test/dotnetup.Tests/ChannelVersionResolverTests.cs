// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Deployment.DotNet.Releases;
using Microsoft.Dotnet.Installation;
using Microsoft.Dotnet.Installation.Internal;
using Microsoft.DotNet.Tools.Dotnetup.Tests.Utilities;

namespace Microsoft.DotNet.Tools.Dotnetup.Tests
{
    [TestClass]
    public class ChannelVersionResolverTests(TestContext testContext)
    {
        ITestOutputHelper Log = new TestContextOutputHelper(testContext);

        [TestMethod]
        [DataRow("10", null, null, "10.0.202")]
        [DataRow("10", "10.0.103", false, "10.0.202")]
        [DataRow("10.0", null, null, "10.0.202")]
        [DataRow("10.0.1xx", null, null, "10.0.106-preview.1")]
        [DataRow("10.0.1xx", "10.0.103", false, "10.0.105")]
        [DataRow("10.0.1xx", "10.0.199", true, null)]
        [DataRow("10.0", "10.0.103", false, "10.0.202")]
        [DataRow("10.0", "10.0.250", false, null)]
        [DataRow("latest", null, null, "10.0.202")]
        [DataRow("latest", "10.0.103", false, "10.0.202")]
        [DataRow("latest", "10.0.103", true, "12.0.100-preview.1")]
        [DataRow("LTS", null, null, "10.0.202")]
        [DataRow("preview", null, null, "12.0.100-preview.1")]
        [DataRow("8.0", null, null, "8.0.100")]
        [DataRow("9", null, null, "9.0.100")]
        public void MatchingResolutionSelectsLatestEligibleRelease(string name, string? minimum, bool? previews, string? expected)
        {
            var fixture = ReleaseIndexFixture.Create();
            var channel = new UpdateChannel(name, minimum is null ? null : new ReleaseVersion(minimum), previews);

            var selected = ChannelVersionResolver.GetLatestMatchingVersion(
                channel, InstallComponent.SDK, fixture.Index, fixture.GetReleases);

            (selected?.ToString()).Should().Be(expected);
        }

        [TestMethod]
        [DoNotParallelize]
        [DataRow("latest", "not-a-version", "10.0.202")]
        [DataRow("10", "9.invalid", "10.0.202")]
        [DataRow("latest", "2147483648.0", "10.0.202")]
        [DataRow("9", "", null)]
        public void MatchingResolutionSkipsInvalidProductVersionWithWarning(string name, string invalidVersion, string? expected)
        {
            var fixture = ReleaseIndexFixture.Create(version9ProductVersion: invalidVersion);
            var loaded = new List<string>();
            using var error = new StringWriter();
            var originalError = Console.Error;
            try
            {
                Console.SetError(error);
                var selected = ChannelVersionResolver.GetLatestMatchingVersion(
                    new UpdateChannel(name), InstallComponent.SDK, fixture.Index, product =>
                    {
                        loaded.Add(product.ProductVersion);
                        return fixture.GetReleases(product);
                    });

                (selected?.ToString()).Should().Be(expected);
            }
            finally
            {
                Console.SetError(originalError);
            }

            loaded.Should().NotContain(invalidVersion);
            error.ToString().Should().Contain($"invalid product version '{invalidVersion}'");
        }

        [TestMethod]
        [DataRow(null, null)]
        [DataRow(null, false)]
        [DataRow(null, true)]
        [DataRow("8.0.100", null)]
        [DataRow("8.0.100", false)]
        [DataRow("8.0.100", true)]
        public void MatchingResolutionLatestIncludesAllSupportPhases(string? minimum, bool? previews)
        {
            var fixture = ReleaseIndexFixture.Create(version11Phase: "eol");
            var loaded = new List<string>();
            var channel = new UpdateChannel("latest", minimum is null ? null : new ReleaseVersion(minimum), previews);

            var selected = ChannelVersionResolver.GetLatestMatchingVersion(channel, InstallComponent.SDK, fixture.Index, product =>
            {
                loaded.Add(product.ProductVersion);
                return fixture.GetReleases(product);
            });

            selected!.ToString().Should().Be(previews == true ? "12.0.100-preview.1" : "11.0.100");
            loaded.Should().Equal(previews == true ? new[] { "12.0" } : new[] { "12.0", "11.0" });
        }

        [TestMethod]
        [DataRow(InstallComponent.Runtime, "10.0.5")]
        [DataRow(InstallComponent.ASPNETCore, "10.0.4")]
        [DataRow(InstallComponent.WindowsDesktop, "10.0.6")]
        public void MatchingResolutionSelectsRequestedRuntime(InstallComponent component, string expected)
        {
            var fixture = ReleaseIndexFixture.Create();

            var selected = ChannelVersionResolver.GetLatestMatchingVersion(
                new UpdateChannel("10.0", new ReleaseVersion("10.0.3"), false), component, fixture.Index, fixture.GetReleases);

            selected!.ToString().Should().Be(expected);
        }

        [TestMethod]
        [DataRow("latest", "active")]
        [DataRow("latest", "maintenance")]
        [DataRow("latest", "eol")]
        [DataRow("preview", "active")]
        [DataRow("preview", "maintenance")]
        [DataRow("preview", "eol")]
        public void MatchingResolutionSelectsStableOverOlderPreviewRegardlessOfSupportPhase(string name, string phase)
        {
            var fixture = ReleaseIndexFixture.Create(version11Phase: phase);

            var selected = ChannelVersionResolver.GetLatestMatchingVersion(
                new UpdateChannel(name), InstallComponent.SDK,
                fixture.Index.Where(p => p.ProductVersion != "12.0"), fixture.GetReleases);

            selected!.ToString().Should().Be("11.0.100");
        }

        [TestMethod]
        [DataRow("latest", "9.0.100")]
        [DataRow("preview", "9.0.100")]
        [DataRow("lts", "8.0.100")]
        public void MatchingResolutionAllowsArchivedProducts(string name, string expected)
        {
            var fixture = ReleaseIndexFixture.Create();

            var selected = ChannelVersionResolver.GetLatestMatchingVersion(
                new UpdateChannel(name), InstallComponent.SDK,
                fixture.Index.Where(p => p.ProductVersion is "8.0" or "9.0"), fixture.GetReleases);

            selected!.ToString().Should().Be(expected);
        }

        [TestMethod]
        [DataRow("latest", null, "10.0.202", "12.0,11.0,10.0")]
        [DataRow("preview", null, "12.0.100-preview.1", "12.0")]
        [DataRow("lts", null, "10.0.202", "12.0,10.0")]
        [DataRow("8.0", null, "8.0.100", "8.0")]
        [DataRow("latest", "11.0.100", null, "12.0,11.0")]
        public void MatchingResolutionLoadsProductsNewestFirstUntilSatisfied(
            string name, string? minimum, string? expected, string expectedProducts)
        {
            var fixture = ReleaseIndexFixture.Create();
            var loaded = new List<string>();
            var channel = new UpdateChannel(name, minimum is null ? null : new ReleaseVersion(minimum));

            var selected = ChannelVersionResolver.GetLatestMatchingVersion(
                channel, InstallComponent.SDK, fixture.Index, product =>
                {
                    loaded.Add(product.ProductVersion);
                    return fixture.GetReleases(product);
                });

            (selected?.ToString()).Should().Be(expected);
            loaded.Should().Equal(expectedProducts.Split(','));
        }

        [TestMethod]
        [DataRow(InstallComponent.SDK, "8.0.100")]
        [DataRow(InstallComponent.Runtime, "8.0.5")]
        [DataRow(InstallComponent.ASPNETCore, "8.0.4")]
        [DataRow(InstallComponent.WindowsDesktop, "8.0.6")]
        public void MatchingResolutionContinuesToArchivedProductWhenNewerProductsHaveNoMatch(
            InstallComponent component, string expected)
        {
            var fixture = ReleaseIndexFixture.Create();
            var loaded = new List<string>();

            var selected = ChannelVersionResolver.GetLatestMatchingVersion(
                new UpdateChannel("latest"), component, fixture.Index, product =>
                {
                    loaded.Add(product.ProductVersion);
                    return product.ProductVersion == "8.0" ? fixture.GetReleases(product) : [];
                });

            selected!.ToString().Should().Be(expected);
            loaded.Should().Equal("12.0", "11.0", "10.0", "9.0", "8.0");
        }

        [TestMethod]
        [DataRow("10")]
        [DataRow("10.0")]
        [DataRow("10.0.1xx")]
        public void MatchingResolutionLoadsOnlyProductsInChannelScope(string name)
        {
            var fixture = ReleaseIndexFixture.Create();
            var loaded = new List<string>();

            var selected = ChannelVersionResolver.GetLatestMatchingVersion(
                new UpdateChannel(name), InstallComponent.SDK, fixture.Index, product =>
                {
                    loaded.Add(product.ProductVersion);
                    return fixture.GetReleases(product);
                });

            selected.Should().NotBeNull();
            loaded.Should().Equal("10.0");
        }

        [TestMethod]
        [DataRow("10.0.103", "10.0.100", false, "10.0.103")]
        [DataRow("10.0.103", "10.0.105", false, null)]
        [DataRow("11.0.100-preview.1", null, false, null)]
        [DataRow("11.0.100-preview.1", null, true, "11.0.100-preview.1")]
        public void ExactResolutionHonorsConstraints(string name, string? minimum, bool previews, string? expected)
        {
            var channel = new UpdateChannel(name, minimum is null ? null : new ReleaseVersion(minimum), previews);
            var selected = new ChannelVersionResolver().GetLatestVersionForChannel(channel, InstallComponent.SDK);
            (selected?.ToString()).Should().Be(expected);
        }

        [TestMethod]
        public void GetLatestVersionForChannel_MajorOnly_ReturnsLatestVersion()
        {
            var manifest = new ChannelVersionResolver();
            var version = manifest.GetLatestVersionForChannel(new UpdateChannel("9"), InstallComponent.SDK);
            Assert.IsNotNull(version);
        }

        [TestMethod]
        public void GetLatestVersionForChannel_MajorMinor_ReturnsLatestVersion()
        {
            var manifest = new ChannelVersionResolver();
            var version = manifest.GetLatestVersionForChannel(new UpdateChannel("9.0"), InstallComponent.SDK);
            Assert.IsNotNull(version);
            Assert.StartsWith("9.0.", version.ToString());
        }

        [TestMethod]
        public void GetLatestVersionForChannel_KnownProductChannels_DoNotLoadIndex()
        {
            var releaseManifest = new TrackingReleaseManifest();
            var resolver = new ChannelVersionResolver(releaseManifest, new DailyChannelResolver(releaseManifest));

            resolver.GetLatestVersionForChannel(new UpdateChannel("5.0"), InstallComponent.SDK).Should().NotBeNull();
            resolver.GetLatestVersionForChannel(new UpdateChannel("5.0.1xx"), InstallComponent.SDK).Should().NotBeNull();

            releaseManifest.DirectReleaseRequestCount.Should().Be(2);
            releaseManifest.IndexRequestCount.Should().Be(0);
        }

        [TestMethod]
        [DataRow("5.0", null, true, "5.0.100-preview.7.20366.6")]
        [DataRow("5.0.1xx", null, true, "5.0.100-preview.7.20366.6")]
        [DataRow("5.0", null, false, null)]
        [DataRow("5.0.1xx", null, false, null)]
        [DataRow("5.0", "5.0.101", true, null)]
        [DataRow("5.0.1xx", "5.0.101", true, null)]
        public void GetLatestVersionForChannel_KnownProductChannels_HonorConstraintsWithoutLoadingIndex(
            string name, string? minimum, bool previews, string? expected)
        {
            var releaseManifest = new TrackingReleaseManifest();
            var resolver = CreateResolver(releaseManifest, new StubRedirectHandler(new Dictionary<string, string>()));
            var channel = new UpdateChannel(name, minimum is null ? null : new ReleaseVersion(minimum), previews);

            var selected = resolver.GetLatestVersionForChannel(channel, InstallComponent.SDK);

            (selected?.ToString()).Should().Be(expected);
            releaseManifest.DirectReleaseRequestCount.Should().Be(1);
            releaseManifest.IndexRequestCount.Should().Be(0);
        }

        [TestMethod]
        public void GetLatestVersionForChannel_MajorOnly_LoadsIndex()
        {
            var releaseManifest = new TrackingReleaseManifest();
            var resolver = new ChannelVersionResolver(releaseManifest, new DailyChannelResolver(releaseManifest));

            resolver.GetLatestVersionForChannel(new UpdateChannel("5"), InstallComponent.SDK).Should().NotBeNull();

            releaseManifest.IndexRequestCount.Should().Be(1);
            releaseManifest.DirectReleaseRequestCount.Should().Be(0);
            releaseManifest.ProductReleaseRequestCount.Should().Be(0);
        }

        [TestMethod]
        [DataRow("latest")]
        [DataRow("lts")]
        [DataRow("preview")]
        public void GetLatestVersionForChannel_NamedChannel_LoadsIndex(string channel)
        {
            var releaseManifest = new TrackingReleaseManifest();
            var resolver = new ChannelVersionResolver(releaseManifest, new DailyChannelResolver(releaseManifest));

            _ = resolver.GetLatestVersionForChannel(new UpdateChannel(channel), InstallComponent.SDK);

            releaseManifest.IndexRequestCount.Should().Be(1);
            releaseManifest.DirectReleaseRequestCount.Should().Be(0);
            releaseManifest.ProductReleaseRequestCount.Should().Be(0);
        }

        [TestMethod]
        public void TryFindReleaseFile_ExactVersion_DoesNotLoadIndex()
        {
            var releaseManifest = new TrackingReleaseManifest();
            ReleaseVersion version = releaseManifest.Releases.SelectMany(release => release.Sdks).First().Version;
            var request = new DotnetInstallRequest(
                new DotnetInstallRoot(Path.GetTempPath(), InstallerUtilities.GetDefaultInstallArchitecture()),
                new UpdateChannel(version.ToString()),
                InstallComponent.SDK,
                new InstallRequestOptions());

            FindReleaseFileResult result = releaseManifest.TryFindReleaseFile(request, version);

            result.Status.Should().NotBe(FindReleaseFileStatus.ProductNotFound);
            result.Status.Should().NotBe(FindReleaseFileStatus.ReleaseNotFound);
            releaseManifest.DirectReleaseRequestCount.Should().Be(1);
            releaseManifest.IndexRequestCount.Should().Be(0);
        }

        [TestMethod]
        [DataRow(InstallComponent.SDK)]
        [DataRow(InstallComponent.Runtime)]
        [DataRow(InstallComponent.ASPNETCore)]
        public void FindRelease_LatestAndSpecificSelectMatchingComponent(InstallComponent component)
        {
            var releases = new TrackingReleaseManifest().Releases;
            IEnumerable<ReleaseComponent> matchingComponents = releases.SelectMany(release =>
                component == InstallComponent.SDK
                    ? release.Sdks.Cast<ReleaseComponent>()
                    : release.Runtimes
                        .Where(runtime => ReleaseManifest.IsMatchingRuntimeComponent(runtime.Name, component))
                        .Cast<ReleaseComponent>());

            ReleaseComponent latest = matchingComponents.First();
            ReleaseComponent specific = matchingComponents.Last();

            ReleaseManifest.FindLatestRelease(releases, component).Should().BeSameAs(latest);
            ReleaseManifest.FindSpecificRelease(releases, specific.Version, component).Should().BeSameAs(specific);
            ReleaseManifest.FindSpecificRelease(releases, new ReleaseVersion(99, 0, 0), component).Should().BeNull();
        }

        [TestMethod]
        public void FindLatestRelease_NoReleases_ReturnsNull()
        {
            ReleaseManifest.FindLatestRelease(null, InstallComponent.SDK).Should().BeNull();
            ReleaseManifest.FindLatestRelease([], InstallComponent.SDK).Should().BeNull();
        }

        [TestMethod]
        public void GetLatestVersionForChannel_FeatureBand_ReturnsLatestVersion()
        {
            var manifest = new ChannelVersionResolver();

            var version = manifest.GetLatestVersionForChannel(new UpdateChannel("9.0.1xx"), InstallComponent.SDK);
            Log.WriteLine($"Version found: {version}");

            // Feature band version should be returned in the format 9.0.100
            Assert.IsNotNull(version);
            Assert.MatchesRegex(@"^9\.0\.1\d{2}$", version.ToString());
        }

        [TestMethod]
        public void GetLatestVersionForChannel_LTS_ReturnsLatestLTSVersion()
        {
            var manifest = new ChannelVersionResolver();
            var version = manifest.GetLatestVersionForChannel(new UpdateChannel("lts"), InstallComponent.SDK);

            Log.WriteLine($"LTS Version found: {version}");

            // Check that we got a version
            Assert.IsNotNull(version);

            // LTS versions should have even major versions (e.g., 6.0, 8.0, 10.0)
            Assert.AreEqual(0, version.Major % 2, $"LTS version {version} should have an even major version");

            // Should not be a preview version
            Assert.IsNull(version.Prerelease);
        }

        [TestMethod]
        public void GetLatestVersionForChannel_STS_IsNoLongerSupported()
        {
            var manifest = new ChannelVersionResolver();

            // "sts" channel has been removed - it should not resolve to a version
            var version = manifest.GetLatestVersionForChannel(new UpdateChannel("sts"), InstallComponent.SDK);
            Assert.IsNull(version);
        }

        [TestMethod]
        [Ignore("No preview releases may be available after GA of a major release and before preview 1 of the next")]
        public void GetLatestVersionForChannel_Preview_ReturnsLatestPreviewVersion()
        {
            var manifest = new ChannelVersionResolver();
            var version = manifest.GetLatestVersionForChannel(new UpdateChannel("preview"), InstallComponent.SDK);

            Log.WriteLine($"Preview Version found: {version}");

            // Check that we got a version
            Assert.IsNotNull(version);

            // Preview versions should contain a hyphen (e.g., "11.0.0-preview.1")
            Assert.IsNotNull(version.Prerelease);

            // Should contain preview, rc, beta, or alpha
            Assert.IsTrue(
                version.Prerelease.Contains("preview", StringComparison.OrdinalIgnoreCase) ||
                version.Prerelease.Contains("rc", StringComparison.OrdinalIgnoreCase) ||
                version.Prerelease.Contains("beta", StringComparison.OrdinalIgnoreCase) ||
                version.Prerelease.Contains("alpha", StringComparison.OrdinalIgnoreCase),
                $"Version {version} should be a preview/rc/beta/alpha version"
            );
        }

        /// <summary>
        /// Daily-channel resolution against the live aka.ms infrastructure. Probes the
        /// three forms a user might type. Bare <c>daily</c> tries major+1 first and falls
        /// back to the manifest's highest major; channel-scoped forms (<c>10.0-daily</c>,
        /// <c>11.0-daily</c>) target a specific major.minor. If aka.ms isn't redirecting
        /// for one of these majors (e.g. a fresh major hasn't started producing dailies),
        /// the version comes back null and the test fails — that's the signal we want.
        /// </summary>
        [TestMethod]
        [DataRow("daily")]
        [DataRow("10.0-daily")]
        [DataRow("11.0-daily")]
        [DataRow("11.0.1xx-preview.5-daily")]
        [DataRow("11.0.1xx-preview5-daily")]
        [DataRow("11.0-preview.5-daily")]
        public void GetLatestVersionForChannel_Daily_ResolvesAgainstLiveAkaMs(string channelName)
        {
            var resolver = new ChannelVersionResolver();
            var version = resolver.GetLatestVersionForChannel(new UpdateChannel(channelName), InstallComponent.SDK);

            Log.WriteLine($"Daily channel '{channelName}' resolved to: {version}");

            Assert.IsNotNull(version);
            Assert.IsFalse(string.IsNullOrEmpty(version.Prerelease), $"Daily-channel version {version} should have a prerelease tag");
        }

        [TestMethod]
        [DataRow("10.0.100-preview.1.32640")]
        [DataRow("11.0.100-preview.3.26170.106")]
        [DataRow("9.0.103-rc.1.24123.4")]
        public void GetLatestVersionForChannel_FullyQualifiedPrereleaseVersion_ReturnsExactVersion(string channel)
        {
            var resolver = new ChannelVersionResolver();
            var version = resolver.GetLatestVersionForChannel(new UpdateChannel(channel), InstallComponent.SDK);
            Assert.IsNotNull(version);
            Assert.AreEqual(channel, version!.ToString());
        }

        [TestMethod]
        [DataRow("preview", true)]
        [DataRow("lts", true)]
        [DataRow("LTS", true)]  // Case insensitive
        [DataRow("9", true)]
        [DataRow("9.0", true)]
        [DataRow("9.0.100", true)]
        [DataRow("9.0.1xx", true)]
        [DataRow("10", true)]
        [DataRow("99", true)]  // Max reasonable major
        [DataRow("99.0.100", true)]
        [DataRow("10.0.100-preview.1.32640", true)]  // Full prerelease version
        [DataRow("daily", true)]
        [DataRow("DAILY", true)]
        [DataRow("10-daily", true)]
        [DataRow("10.0-daily", true)]
        [DataRow("10.0.1xx-daily", true)]
        [DataRow("11.0.1xx-preview.5-daily", true)]
        [DataRow("11.0.1xx-preview5-daily", true)]
        [DataRow("10.0.1xx-rc.1-daily", true)]
        [DataRow("10.0-DAILY", true)]
        public void IsValidChannelFormat_ValidInputs_ReturnsTrue(string channel, bool expected)
        {
            Assert.AreEqual(expected, ChannelVersionResolver.IsValidChannelFormat(channel));
        }

        [TestMethod]
        [DataRow("939393939", false)]  // Way too large major version
        [DataRow("100", false)]  // Just over max reasonable
        [DataRow("999999", false)]
        [DataRow("", false)]
        [DataRow("   ", false)]
        [DataRow("abc", false)]
        [DataRow("invalid", false)]
        [DataRow("-1", false)]  // Negative
        [DataRow("9.-1.100", false)]  // Negative minor
        [DataRow("10.0.1xxx", false)]  // Invalid wildcard
        [DataRow("10.0.1xx-preview.1", false)]  // Wildcards with prerelease not supported
        [DataRow("10.0.103-daily", false)]  // Daily applies only to scopes, not specific patches
        [DataRow("-daily", false)]  // Empty scope before -daily
        [DataRow("preview-daily", false)]  // Named channels can't take -daily
        [DataRow("100-daily", false)]  // Major outside reasonable range
        [DataRow("11.0.1xx--daily", false)]  // Empty phase label
        [DataRow("11.0.1xx-preview-daily", false)]  // Phase label missing number
        [DataRow("11.0.1xx-5-daily", false)]  // Phase label missing letters
        [DataRow("11.0.103-preview.5-daily", false)]  // Specific patch + phase still rejected
        [DataRow("invalid.invalid.1xx-daily", false)]  // Non-numeric scope
        [DataRow("bad.0.1xx-preview.5-daily", false)]  // Valid phase label but invalid band still rejected
        public void IsValidChannelFormat_InvalidInputs_ReturnsFalse(string channel, bool expected)
        {
            Assert.AreEqual(expected, ChannelVersionResolver.IsValidChannelFormat(channel));
        }
        [TestMethod]
        public void GetSupportedChannels_WithFeatureBands_IncludesFeatureBandChannels()
        {
            var resolver = new ChannelVersionResolver();
            var channels = resolver.GetSupportedChannels(includeFeatureBands: true).ToList();

            // Should include named channels
            Assert.Contains("latest", channels);
            Assert.Contains("lts", channels);
            Assert.Contains("preview", channels);

            // "sts" channel has been removed
            Assert.DoesNotContain("sts", channels);

            // Should include product versions like "10.0"
            Assert.Contains(c => c.EndsWith(".0") && !c.Contains("xx"), channels);

            // Should include feature bands like "10.0.1xx"
            Assert.Contains(c => c.EndsWith("xx"), channels);
        }

        [TestMethod]
        public void GetSupportedChannels_WithoutFeatureBands_ExcludesFeatureBandChannels()
        {
            var resolver = new ChannelVersionResolver();
            var channels = resolver.GetSupportedChannels(includeFeatureBands: false).ToList();

            // Should include named channels
            Assert.Contains("latest", channels);
            Assert.Contains("lts", channels);
            Assert.Contains("preview", channels);

            // "sts" channel has been removed
            Assert.DoesNotContain("sts", channels);

            // Should include product versions like "10.0"
            Assert.Contains(c => c.EndsWith(".0") && !c.Contains("xx"), channels);

            // Should NOT include feature bands like "10.0.1xx"
            Assert.DoesNotContain(c => c.EndsWith("xx"), channels);
        }

        [TestMethod]
        public void GetSupportedChannels_DefaultIncludesFeatureBands()
        {
            var resolver = new ChannelVersionResolver();

            // Default call should include feature bands (for backward compatibility)
            var channels = resolver.GetSupportedChannels().ToList();

            Assert.Contains(c => c.EndsWith("xx"), channels);
        }

        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void GetLatestVersionForChannel_DailyChannel_RoutesThroughDailyChannelResolver(bool higherMinimum)
        {
            // Wiring test: GetLatestVersionForChannel for a daily channel must invoke
            // DailyChannelResolver, not the release-manifest path. We prove this by stubbing
            // the aka.ms redirect target — if the daily resolver isn't called, the returned
            // version won't match the redirect URL we set up.
            const string redirectTarget =
                "https://ci.dot.net/public/Sdk/10.0.100-preview.4.25216.37/dotnet-sdk-10.0.100-preview.4.25216.37-win-x64.zip";

            using var handler = new StubRedirectHandler(new Dictionary<string, string>
            {
                ["https://aka.ms/dotnet/10.0.1xx/daily/dotnet-sdk-"] = redirectTarget,
            });
            using var httpClient = new HttpClient(handler);
            using var dailyResolver = new DailyChannelResolver(new ReleaseManifest(), httpClient);

            var resolver = new ChannelVersionResolver(new ReleaseManifest(), dailyResolver);

            var channel = new UpdateChannel("10.0.1xx-daily", higherMinimum ? new ReleaseVersion("10.0.101") : null);
            var version = resolver.GetLatestVersionForChannel(channel, InstallComponent.SDK, InstallArchitecture.x64);

            (version?.ToString()).Should().Be(higherMinimum ? null : "10.0.100-preview.4.25216.37");
        }

        private const string DailySdk12 = "12.0.100-alpha.1.26615.106";
        private const string PinnedSdk12 = "12.0.100-alpha.1.26557.102";

        [TestMethod]
        [DataRow("12.0", "12.0", true)]
        [DataRow("12.0.1xx", "12.0.1xx", true)]
        [DataRow("12", "12.0", true)]
        [DataRow("12.0", "12.0", null)]
        [DataRow("12.0.1xx", "12.0.1xx", null)]
        [DataRow("12", "12.0", null)]
        public void GetLatestVersionForChannel_ChannelWithoutRelease_FallsBackToDailyScope(string name, string akaMsScope, bool? allowPrerelease)
        {
            var resolver = CreateResolver(new TrackingReleaseManifest(), DailyRedirect(akaMsScope, DailySdk12));
            var minimum = allowPrerelease is null ? null : new ReleaseVersion(PinnedSdk12);

            var version = resolver.GetLatestVersionForChannel(
                new UpdateChannel(name, minimum, allowPrerelease), InstallComponent.SDK, InstallArchitecture.x64, out bool usedDailyFallback);

            (version?.ToString()).Should().Be(DailySdk12);
            usedDailyFallback.Should().BeTrue();
        }

        [TestMethod]
        [DataRow("12.0", true, "12.0.100", null)]
        [DataRow("12.0", true, "12.0.100-alpha.1.30000.1", null)]
        [DataRow("5.0", true, "5.0.100-preview.1", "5.0.100-preview.7.20366.6")]
        public void GetLatestVersionForChannel_DailyFallback_OnlyWhenNoReleaseQualifiesAndDailyMeetsMinimum(
            string name, bool? allowPrerelease, string minimum, string? expected)
        {
            var resolver = CreateResolver(new TrackingReleaseManifest(), DailyRedirect(name, DailySdk12));

            var version = resolver.GetLatestVersionForChannel(
                new UpdateChannel(name, new ReleaseVersion(minimum), allowPrerelease), InstallComponent.SDK, InstallArchitecture.x64, out bool usedDailyFallback);

            (version?.ToString()).Should().Be(expected);
            usedDailyFallback.Should().BeFalse();
        }

        [TestMethod]
        public void GetLatestVersionForChannel_PrereleasesDisallowed_DoesNotQueryDaily()
        {
            var handler = DailyRedirect("12.0", DailySdk12);
            var resolver = CreateResolver(new TrackingReleaseManifest(), handler);

            var version = resolver.GetLatestVersionForChannel(
                new UpdateChannel("12.0", new ReleaseVersion("12.0.100"), allowPrerelease: false), InstallComponent.SDK, InstallArchitecture.x64, out bool usedDailyFallback);

            version.Should().BeNull();
            usedDailyFallback.Should().BeFalse();
            handler.RequestCount.Should().Be(0);
        }

        [TestMethod]
        public void GetLatestVersionForChannel_WithoutFallbackReporting_DoesNotFallBackToDaily()
        {
            var handler = DailyRedirect("12.0", DailySdk12);
            var resolver = CreateResolver(new TrackingReleaseManifest(), handler);

            resolver.GetLatestVersionForChannel(new UpdateChannel("12.0"), InstallComponent.SDK, InstallArchitecture.x64).Should().BeNull();
            handler.RequestCount.Should().Be(0);
        }

        [TestMethod]
        public void GetLatestVersionForChannel_ExactDailyVersion_ResolvesWithoutQueryingDaily()
        {
            var handler = DailyRedirect("12.0", DailySdk12);
            var resolver = CreateResolver(new TrackingReleaseManifest(), handler);

            var version = resolver.GetLatestVersionForChannel(
                new UpdateChannel(PinnedSdk12, new ReleaseVersion(PinnedSdk12), allowPrerelease: true), InstallComponent.SDK, InstallArchitecture.x64, out bool usedDailyFallback);

            (version?.ToString()).Should().Be(PinnedSdk12);
            usedDailyFallback.Should().BeFalse();
            handler.RequestCount.Should().Be(0);
        }

        [TestMethod]
        public void GetLatestVersionForChannel_ReleaseIndexFailure_DoesNotFallBackToDaily()
        {
            var handler = DailyRedirect("12.0", DailySdk12);
            var resolver = CreateResolver(new ThrowingReleaseManifest(), handler);

            Assert.ThrowsExactly<DotnetInstallException>(() => resolver.GetLatestVersionForChannel(
                new UpdateChannel("12.0", new ReleaseVersion(PinnedSdk12), allowPrerelease: true), InstallComponent.SDK, InstallArchitecture.x64, out _));
            handler.RequestCount.Should().Be(0);
        }

        private static ChannelVersionResolver CreateResolver(ReleaseManifest releaseManifest, StubRedirectHandler handler)
            => new(releaseManifest, new DailyChannelResolver(releaseManifest, new HttpClient(handler)));

        private static StubRedirectHandler DailyRedirect(string akaMsScope, string version) => new(new Dictionary<string, string>
        {
            [$"https://aka.ms/dotnet/{akaMsScope}/daily/dotnet-sdk-"] = $"https://ci.dot.net/public/Sdk/{version}/dotnet-sdk-{version}-win-x64.zip",
        });

        private sealed class ThrowingReleaseManifest : ReleaseManifest
        {
            public override ReadOnlyCollection<ProductRelease>? GetReleases(int major, int minor)
                => throw new DotnetInstallException(DotnetInstallErrorCode.ManifestFetchFailed, "Failed to fetch release manifest.");
        }

        /// <summary>
        /// Maps URL prefixes to redirect target URLs, emulating the post-redirect state of
        /// HttpClient after aka.ms redirects to the actual blob storage location.
        /// </summary>
        private sealed class StubRedirectHandler : HttpMessageHandler
        {
            private readonly Dictionary<string, string> _redirectMap;

            public StubRedirectHandler(Dictionary<string, string> redirectMap)
            {
                _redirectMap = redirectMap;
            }

            public int RequestCount { get; private set; }

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                RequestCount++;
                string url = request.RequestUri!.ToString();

                foreach (var (prefix, target) in _redirectMap)
                {
                    if (url.StartsWith(prefix, StringComparison.Ordinal))
                    {
                        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                        {
                            Content = new StringContent(string.Empty),
                            RequestMessage = new HttpRequestMessage(HttpMethod.Get, target),
                        });
                    }
                }

                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound) { RequestMessage = request });
            }
        }

        private sealed class TrackingReleaseManifest : ReleaseManifest
        {
            private readonly ProductCollection _index;

            public TrackingReleaseManifest()
            {
                string repoRoot = typeof(ChannelVersionResolverTests).Assembly
                    .GetCustomAttributes<AssemblyMetadataAttribute>()
                    .First(attribute => attribute.Key == "RepoRoot").Value!;
                string fixtureRoot = Path.Combine(repoRoot, "test", "TestAssets", "TestReleases", "TestRelease");
                _index = ProductCollection.GetFromFileAsync(
                    Path.Combine(fixtureRoot, "releases-index.json"),
                    downloadLatest: false).GetAwaiter().GetResult();
                Releases = Product.GetReleasesAsync(
                    Path.Combine(fixtureRoot, "5.0", "releases.json")).GetAwaiter().GetResult();
            }

            public int IndexRequestCount { get; private set; }

            public int DirectReleaseRequestCount { get; private set; }

            public int ProductReleaseRequestCount { get; private set; }

            public ReadOnlyCollection<ProductRelease> Releases { get; }

            public override ProductCollection GetReleasesIndex()
            {
                IndexRequestCount++;
                return _index;
            }

            public override ReadOnlyCollection<ProductRelease> GetReleases(Product product)
            {
                ProductReleaseRequestCount++;
                return product.ProductVersion == "5.0" ? Releases : new ReadOnlyCollection<ProductRelease>([]);
            }

            public override ReadOnlyCollection<ProductRelease>? GetReleases(int major, int minor)
            {
                DirectReleaseRequestCount++;
                return major == 5 && minor == 0 ? Releases : null;
            }
        }

        #region UpdateChannel.IsSdkVersionOrFeatureBand Tests

        [TestMethod]
        [DataRow("9.0.1xx", true)]    // Feature band pattern
        [DataRow("9.0.2xx", true)]    // Feature band pattern
        [DataRow("10.0.1xx", true)]   // Feature band pattern
        [DataRow("9.0.12x", true)]    // Partial feature band pattern (unsupported but should be caught)
        [DataRow("9.0.103", true)]    // SDK version (patch >= 100)
        [DataRow("9.0.304", true)]    // SDK version (patch >= 100)
        [DataRow("10.0.100", true)]   // SDK version (patch >= 100)
        [DataRow("9.0.12", false)]    // Runtime version (patch < 100)
        [DataRow("9.0.0", false)]     // Runtime version (patch < 100)
        [DataRow("9.0.99", false)]    // Runtime version (patch < 100, edge case)
        [DataRow("latest", false)]    // Channel name
        [DataRow("lts", false)]       // Channel name
        [DataRow("9.0", false)]       // Major.minor channel
        [DataRow("9", false)]         // Major-only channel
        public void UpdateChannel_IsSdkVersionOrFeatureBand_DetectsCorrectly(string channel, bool expectedResult)
        {
            var updateChannel = new UpdateChannel(channel);
            Assert.AreEqual(expectedResult, updateChannel.IsSdkVersionOrFeatureBand());
        }

        #endregion
    }
}
