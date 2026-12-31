// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.Json;
using System.Xml.Linq;
using Microsoft.AspNetCore.StaticWebAssets.Tasks;
using Microsoft.NET.TestFramework;
using Microsoft.NET.TestFramework.Assertions;
using Microsoft.NET.TestFramework.Commands;
using Microsoft.NET.TestFramework.Utilities;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.NET.Sdk.StaticWebAssets.Tests
{
    // Packages that target net10.0 and earlier describe their assets with the .props package format, which ships
    // relative paths with the fingerprint token already resolved. The fingerprinted routes of those assets must still
    // get compressed representations when the package is consumed.
    [TestClass]
    public class LegacyPackageFormatCompressionIntegrationTest : IsolatedNuGetPackageFolderAspNetSdkBaselineTest
    {
        private const string PackageId = "RazorPackageLibraryDirectDependency";

        protected override string RestoreNugetPackagePath => Path.Combine(nameof(LegacyPackageFormatCompressionIntegrationTest), ".nuget");

        [TestMethod]
        public void Build_PackageWithPropsFormat_CompressesFingerprintedRoutes()
        {
            ProjectDirectory = CreatePropsFormatProjectDirectory();

            EnsureLocalPackagesExists();

            var restore = CreateRestoreCommand(ProjectDirectory, "AppWithPackageAndP2PReference");
            ExecuteCommand(restore).Should().Pass();

            var packageBuildFolder = Path.Combine(GetNuGetCachePath(), PackageId.ToLowerInvariant(), "1.0.2", "build");
            new FileInfo(Path.Combine(packageBuildFolder, "Microsoft.AspNetCore.StaticWebAssets.props")).Should().Exist();

            var build = CreateBuildCommand(ProjectDirectory, "AppWithPackageAndP2PReference");
            ExecuteCommand(build).Should().Pass();

            var intermediateOutputPath = build.GetIntermediateDirectory(DefaultTfm, "Debug").ToString();
            AssertFingerprintedRoutesAreNegotiated(intermediateOutputPath, "staticwebassets.build.endpoints.json", "gzip");
        }

        // Publish takes a separate path from build: it reloads the assets from the build manifest and defines the
        // compressed endpoints again. The linked issue was reported against published output, so cover it too.
        [TestMethod]
        public void Publish_PackageWithPropsFormat_CompressesFingerprintedRoutes()
        {
            ProjectDirectory = CreatePropsFormatProjectDirectory();

            EnsureLocalPackagesExists();

            var restore = CreateRestoreCommand(ProjectDirectory, "AppWithPackageAndP2PReference");
            ExecuteCommand(restore).Should().Pass();

            var publish = CreatePublishCommand(ProjectDirectory, "AppWithPackageAndP2PReference");
            ExecuteCommand(publish).Should().Pass();

            var intermediateOutputPath = publish.GetIntermediateDirectory(DefaultTfm, "Debug").ToString();
            AssertFingerprintedRoutesAreNegotiated(intermediateOutputPath, "staticwebassets.publish.endpoints.json", "gzip", "br");
        }

        private TestAsset CreatePropsFormatProjectDirectory()
        {
            return CreateAspNetSdkTestAsset("RazorAppWithPackageAndP2PReference")
                .WithProjectChanges((project, document) =>
                {
                    if (Path.GetFileName(project) == $"{PackageId}.csproj")
                    {
                        document.Root!.Add(new XElement("PropertyGroup",
                            new XElement("_UseJsonManifestPackaging", "false"),
                            new XElement("StaticWebAssetsFingerprintContent", "true")));
                    }
                });
        }

        private static void AssertFingerprintedRoutesAreNegotiated(string intermediateOutputPath, string endpointsManifestFileName, params string[] encodings)
        {
            var packageEndpoints = LoadEndpointsManifest(intermediateOutputPath, endpointsManifestFileName)
                .Where(e => e.Route.StartsWith($"_content/{PackageId}/", StringComparison.Ordinal))
                .ToArray();

            // Fingerprinted routes of the uncompressed assets (endpoints that serve a compressed file directly, such as
            // 'file.{fingerprint}.css.gz', already carry a Content-Encoding header and are not negotiated).
            var fingerprintedEndpoints = packageEndpoints
                .Where(e => e.Selectors.Length == 0 &&
                    e.EndpointProperties.Any(p => p.Name == "fingerprint") &&
                    !e.ResponseHeaders.Any(h => h.Name == "Content-Encoding"))
                .ToArray();

            // Both a non-fingerprinted file on disk ('?') and the fingerprinted scoped CSS bundle ('!') are covered.
            fingerprintedEndpoints.Should().Contain(e => e.Route.EndsWith(".bundle.scp.css", StringComparison.Ordinal));
            fingerprintedEndpoints.Should().Contain(e => e.Route.StartsWith($"_content/{PackageId}/css/site.", StringComparison.Ordinal));

            foreach (var endpoint in fingerprintedEndpoints)
            {
                foreach (var encoding in encodings)
                {
                    packageEndpoints.Should().Contain(
                        e => e.Route == endpoint.Route &&
                            e.Selectors.Any(s => s.Name == "Content-Encoding" && s.Value == encoding),
                        $"the fingerprinted route '{endpoint.Route}' should be content-negotiated with '{encoding}'");
                }
            }
        }

        private static StaticWebAssetEndpoint[] LoadEndpointsManifest(string intermediateOutputPath, string endpointsManifestFileName)
        {
            var path = Path.Combine(intermediateOutputPath, endpointsManifestFileName);
            var manifest = JsonSerializer.Deserialize<StaticWebAssetEndpointsManifest>(
                File.ReadAllBytes(path),
                StaticWebAssetsJsonSerializerContext.Default.StaticWebAssetEndpointsManifest);
            return manifest?.Endpoints ?? [];
        }
    }
}
