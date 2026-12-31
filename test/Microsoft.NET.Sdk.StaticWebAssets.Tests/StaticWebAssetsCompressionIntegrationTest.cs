// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.IO.Compression;
using System.Text.RegularExpressions;
using Microsoft.NET.TestFramework;
using Microsoft.NET.TestFramework.Commands;
using Microsoft.NET.TestFramework.Assertions;
using Microsoft.NET.TestFramework.Utilities;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.StaticWebAssets.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;
namespace Microsoft.NET.Sdk.StaticWebAssets.Tests
{
    [TestClass]
    public class StaticWebAssetsCompressionIntegrationTest : AspNetSdkBaselineTest
    {
        [TestMethod]

        public void Build_Detects_PrecompressedAssets()
        {
            var expectedManifest = LoadBuildManifest();
            var testAsset = "RazorAppWithP2PReference";
            ProjectDirectory = CreateAspNetSdkTestAsset(testAsset);

            var file = Path.Combine(ProjectDirectory.Path, "ClassLibrary", "wwwroot", "js", "project-transitive-dep.js");
            var gzipFile = Path.Combine(ProjectDirectory.Path, "ClassLibrary", "wwwroot", "js", "project-transitive-dep.js.gz");
            var brotliFile = Path.Combine(ProjectDirectory.Path, "ClassLibrary", "wwwroot", "js", "project-transitive-dep.js.br");

            // Compress file into gzip and brotli
            using (var gzipStream = new GZipStream(File.Create(gzipFile), CompressionLevel.NoCompression))
            {
                using var stream = File.OpenRead(file);
                stream.CopyTo(gzipStream);
            }

            using (var brotliStream = new BrotliStream(File.Create(brotliFile), CompressionLevel.NoCompression))
            {
                using var stream = File.OpenRead(file);
                stream.CopyTo(brotliStream);
            }

            var build = CreateBuildCommand(ProjectDirectory, "AppWithP2PReference");
            ExecuteCommand(build).Should().Pass();

            var intermediateOutputPath = build.GetIntermediateDirectory(DefaultTfm, "Debug").ToString();
            var outputPath = build.GetOutputDirectory(DefaultTfm, "Debug").ToString();

            // GenerateStaticWebAssetsManifest should generate the manifest file.
            var path = Path.Combine(intermediateOutputPath, "staticwebassets.build.json");
            new FileInfo(path).Should().Exist();
            var manifest = StaticWebAssetsManifest.FromJsonBytes(File.ReadAllBytes(path));
            AssertManifest(manifest, expectedManifest);

            // GenerateStaticWebAssetsManifest should copy the file to the output folder.
            var finalPath = Path.Combine(outputPath, "AppWithP2PReference.staticwebassets.runtime.json");
            new FileInfo(finalPath).Should().Exist();

            var manifest1 = StaticWebAssetsManifest.FromJsonBytes(File.ReadAllBytes(Path.Combine(intermediateOutputPath, "staticwebassets.build.json")));
            AssertManifest(manifest1, expectedManifest);
            AssertBuildAssets(manifest1, outputPath, intermediateOutputPath);

            var manifest2 = StaticWebAssetsManifest.FromJsonBytes(File.ReadAllBytes(Path.Combine(intermediateOutputPath, "staticwebassets.build.json")));

            var standardEndpoints = manifest2.Endpoints.Where(e => string.Equals(e.AssetFile, file, StringComparison.Ordinal)).ToArray();
            var gzipEndpoints = manifest2.Endpoints.Where(e => string.Equals(e.AssetFile, gzipFile, StringComparison.Ordinal)).ToArray();
            var brotliEndpoints = manifest2.Endpoints.Where(e => string.Equals(e.AssetFile, brotliFile, StringComparison.Ordinal)).ToArray();

            var gzipAsset = manifest2.Assets.Single(a => string.Equals(a.Identity, gzipFile, StringComparison.Ordinal));
            var brotliAsset = manifest2.Assets.Single(a => string.Equals(a.Identity, brotliFile, StringComparison.Ordinal));

            standardEndpoints.Should().HaveCount(1);
            gzipEndpoints.Should().HaveCount(2);
            brotliEndpoints.Should().HaveCount(2);


            foreach (var endpoint in gzipEndpoints)
            {
                endpoint.ResponseHeaders.Where(e => e.Name == "Content-Encoding").Select(e => e.Value).Single().Should().Be("gzip");

                var etags = endpoint.ResponseHeaders.Where(e => e.Name == "ETag").Select(e => EntityTagHeaderValue.Parse(e.Value));
                etags.Where(e=> !e.IsWeak).Select(e => e.Tag).Single().Should().BeEquivalentTo($"\"{gzipAsset.Integrity}\"");
                if (endpoint.Route.EndsWith(".gz"))
                {
                    continue;
                }
            }

            foreach (var endpoint in brotliEndpoints)
            {
                endpoint.ResponseHeaders.Where(e => e.Name == "Content-Encoding").Select(e => e.Value).Single().Should().Be("br");

                var etags = endpoint.ResponseHeaders.Where(e => e.Name == "ETag").Select(e => EntityTagHeaderValue.Parse(e.Value));
                etags.Where(e => !e.IsWeak).Select(e => e.Tag).Single().Should().BeEquivalentTo($"\"{brotliAsset.Integrity}\"");
                if (endpoint.Route.EndsWith(".br"))
                {
                    continue;
                }
            }
        }

        [TestMethod]
        public void CanEnable_CompressionOnAllAssets()
        {
            var expectedManifest = LoadBuildManifest();
            var testAsset = "RazorAppWithP2PReference";
            ProjectDirectory = CreateAspNetSdkTestAsset(testAsset)
                .WithProjectChanges((project, xml) =>
                {
                    if (project.Contains("ClassLibrary"))
                    {
                        xml.Descendants("PropertyGroup")
                            .First().Add(new XElement("StaticWebAssetBuildCompressAllAssets", "true"));
                    }
                });

            var build = CreateBuildCommand(ProjectDirectory, "AppWithP2PReference");
            ExecuteCommand(build).Should().Pass();

            var intermediateOutputPath = build.GetIntermediateDirectory(DefaultTfm, "Debug").ToString();
            var outputPath = build.GetOutputDirectory(DefaultTfm, "Debug").ToString();

            // GenerateStaticWebAssetsManifest should generate the manifest file.
            var path = Path.Combine(intermediateOutputPath, "staticwebassets.build.json");
            new FileInfo(path).Should().Exist();
            var manifest = StaticWebAssetsManifest.FromJsonBytes(File.ReadAllBytes(path));
            AssertManifest(manifest, expectedManifest);

            // GenerateStaticWebAssetsManifest should copy the file to the output folder.
            var finalPath = Path.Combine(outputPath, "AppWithP2PReference.staticwebassets.runtime.json");
            new FileInfo(finalPath).Should().Exist();
        }

        [TestMethod]
        public void PublishWorks_With_PrecompressedAssets()
        {
            var expectedManifest = LoadBuildManifest();
            var testAsset = "RazorAppWithP2PReference";
            ProjectDirectory = CreateAspNetSdkTestAsset(testAsset);

            var file = Path.Combine(ProjectDirectory.Path, "ClassLibrary", "wwwroot", "js", "project-transitive-dep.js");
            var gzipFile = Path.Combine(ProjectDirectory.Path, "ClassLibrary", "wwwroot", "js", "project-transitive-dep.js.gz");
            var brotliFile = Path.Combine(ProjectDirectory.Path, "ClassLibrary", "wwwroot", "js", "project-transitive-dep.js.br");

            // Compress file into gzip and brotli
            using (var gzipStream = new GZipStream(File.Create(gzipFile), CompressionLevel.NoCompression))
            {
                using var stream = File.OpenRead(file);
                stream.CopyTo(gzipStream);
            }

            using (var brotliStream = new BrotliStream(File.Create(brotliFile), CompressionLevel.NoCompression))
            {
                using var stream = File.OpenRead(file);
                stream.CopyTo(brotliStream);
            }

            var build = CreatePublishCommand(ProjectDirectory, "AppWithP2PReference");
            ExecuteCommand(build).Should().Pass();

            var intermediateOutputPath = build.GetIntermediateDirectory(DefaultTfm, "Debug").ToString();
            var outputPath = build.GetOutputDirectory(DefaultTfm, "Debug").ToString();

            // GenerateStaticWebAssetsManifest should generate the manifest file.
            var path = Path.Combine(intermediateOutputPath, "staticwebassets.build.json");
            new FileInfo(path).Should().Exist();
            var manifest = StaticWebAssetsManifest.FromJsonBytes(File.ReadAllBytes(path));
            AssertManifest(manifest, expectedManifest);


            var manifest1 = StaticWebAssetsManifest.FromJsonBytes(File.ReadAllBytes(Path.Combine(intermediateOutputPath, "staticwebassets.build.json")));
            AssertManifest(manifest1, expectedManifest);
            AssertBuildAssets(manifest1, outputPath, intermediateOutputPath);

            var manifest2 = StaticWebAssetsManifest.FromJsonBytes(File.ReadAllBytes(Path.Combine(intermediateOutputPath, "staticwebassets.publish.json")));

            var standardEndpoints = manifest2.Endpoints.Where(e => string.Equals(e.AssetFile, file, StringComparison.Ordinal)).ToArray();
            var gzipEndpoints = manifest2.Endpoints.Where(e => string.Equals(e.AssetFile, gzipFile, StringComparison.Ordinal)).ToArray();
            var brotliEndpoints = manifest2.Endpoints.Where(e => string.Equals(e.AssetFile, brotliFile, StringComparison.Ordinal)).ToArray();

            var gzipAsset = manifest2.Assets.Single(a => string.Equals(a.Identity, gzipFile, StringComparison.Ordinal));
            var brotliAsset = manifest2.Assets.Single(a => string.Equals(a.Identity, brotliFile, StringComparison.Ordinal));

            standardEndpoints.Should().HaveCount(1);
            gzipEndpoints.Should().HaveCount(2);
            brotliEndpoints.Should().HaveCount(2);


            foreach (var endpoint in gzipEndpoints)
            {
                endpoint.ResponseHeaders.Where(e => e.Name == "Content-Encoding").Select(e => e.Value).Single().Should().Be("gzip");

                var etags = endpoint.ResponseHeaders.Where(e => e.Name == "ETag").Select(e => EntityTagHeaderValue.Parse(e.Value));
                etags.Where(e => !e.IsWeak).Select(e => e.Tag).Single().Should().BeEquivalentTo($"\"{gzipAsset.Integrity}\"");
                if (endpoint.Route.EndsWith(".gz"))
                {
                    continue;
                }
            }

            foreach (var endpoint in brotliEndpoints)
            {
                endpoint.ResponseHeaders.Where(e => e.Name == "Content-Encoding").Select(e => e.Value).Single().Should().Be("br");

                var etags = endpoint.ResponseHeaders.Where(e => e.Name == "ETag").Select(e => EntityTagHeaderValue.Parse(e.Value));
                etags.Where(e => !e.IsWeak).Select(e => e.Tag).Single().Should().BeEquivalentTo($"\"{brotliAsset.Integrity}\"");
                if (endpoint.Route.EndsWith(".br"))
                {
                    continue;
                }
            }
        }

        [TestMethod]
        public void Publish_CompressesAssetsWithZstandard()
        {
            var testAsset = "RazorAppWithP2PReference";
            ProjectDirectory = CreateAspNetSdkTestAsset(testAsset);

            var publish = CreatePublishCommand(ProjectDirectory, "AppWithP2PReference");
            ExecuteCommand(publish).Should().Pass();

            var intermediateOutputPath = publish.GetIntermediateDirectory(DefaultTfm, "Debug").ToString();
            var manifest = StaticWebAssetsManifest.FromJsonBytes(File.ReadAllBytes(Path.Combine(intermediateOutputPath, "staticwebassets.publish.json")));

            var zstdAssets = manifest.Assets.Where(a => a.AssetTraitName == "Content-Encoding" && a.AssetTraitValue == "zstd").ToArray();
            zstdAssets.Should().NotBeEmpty();

            foreach (var zstdAsset in zstdAssets)
            {
                zstdAsset.RelativePath.Should().EndWith(".zst");

                using var decompressed = new MemoryStream();
                using (var zstdStream = new ZstandardStream(File.OpenRead(zstdAsset.Identity), CompressionMode.Decompress))
                {
                    zstdStream.CopyTo(decompressed);
                }

                decompressed.ToArray().Should().Equal(File.ReadAllBytes(manifest.Assets.Single(a => a.Identity == zstdAsset.RelatedAsset).Identity));

                var endpoints = manifest.Endpoints.Where(e => string.Equals(e.AssetFile, zstdAsset.Identity, StringComparison.Ordinal)).ToArray();
                endpoints.Should().NotBeEmpty();
                endpoints.Should().OnlyContain(e => e.ResponseHeaders.Any(h => h.Name == "Content-Encoding" && h.Value == "zstd"));
            }
        }

        [TestMethod]
        public void Publish_CompressesOnlyWithZstandard_WhenDefaultFormatsAreDisabled()
        {
            ProjectDirectory = CreateAspNetSdkTestAsset("RazorAppWithP2PReference")
                .WithProjectChanges(document => document.Descendants("PropertyGroup")
                    .First()
                    .Add(
                        new XElement("EnableDefaultCompressionFormats", "false"),
                        new XElement("PublishCompressionFormats", "zstd")));

            var publish = CreatePublishCommand(ProjectDirectory, "AppWithP2PReference");
            ExecuteCommand(publish).Should().Pass();

            var intermediateOutputPath = publish.GetIntermediateDirectory(DefaultTfm, "Debug").ToString();
            var manifest = StaticWebAssetsManifest.FromJsonBytes(File.ReadAllBytes(Path.Combine(intermediateOutputPath, "staticwebassets.publish.json")));

            var compressedAssets = manifest.Assets.Where(a => a.AssetTraitName == "Content-Encoding").ToArray();
            compressedAssets.Should().NotBeEmpty();
            compressedAssets.Should().OnlyContain(a => a.AssetTraitValue == "zstd");
        }

        [TestMethod]
        public void Build_CompressesAssetsWithZstandard_WhenBuildFormatIsZstd()
        {
            ProjectDirectory = CreateAspNetSdkTestAsset("RazorAppWithP2PReference")
                .WithProjectChanges(document => document.Descendants("PropertyGroup")
                    .First()
                    .Add(new XElement("BuildCompressionFormats", "zstd")));

            var build = CreateBuildCommand(ProjectDirectory, "AppWithP2PReference");
            ExecuteCommand(build).Should().Pass();

            var intermediateOutputPath = build.GetIntermediateDirectory(DefaultTfm, "Debug").ToString();
            var manifest = StaticWebAssetsManifest.FromJsonBytes(File.ReadAllBytes(Path.Combine(intermediateOutputPath, "staticwebassets.build.json")));

            var zstdAssets = manifest.Assets.Where(a => a.AssetTraitName == "Content-Encoding" && a.AssetTraitValue == "zstd").ToArray();
            zstdAssets.Should().NotBeEmpty();

            foreach (var zstdAsset in zstdAssets)
            {
                new FileInfo(zstdAsset.Identity).Should().Exist();

                var endpoints = manifest.Endpoints.Where(e => e.AssetFile == zstdAsset.Identity).ToArray();
                endpoints.Should().NotBeEmpty();
                endpoints.Should().OnlyContain(e => e.ResponseHeaders.Any(h => h.Name == "Content-Encoding" && h.Value == "zstd"));
            }
        }

        [TestMethod]
        public void Publish_DoesNotCompressWithZstandard_WhenTargetingNet8()
        {
            ProjectDirectory = CreateAspNetSdkTestAsset("RazorComponentApp")
                .WithTargetFramework("net8.0")
                .WithProjectChanges(document => document.Descendants("PropertyGroup")
                    .First()
                    .Add(new XElement("EnableDefaultCompressedItems", "true")));

            var publish = CreatePublishCommand(ProjectDirectory);
            ExecuteCommand(publish).Should().Pass();

            var intermediateOutputPath = publish.GetIntermediateDirectory("net8.0", "Debug").ToString();
            var manifest = StaticWebAssetsManifest.FromJsonBytes(File.ReadAllBytes(Path.Combine(intermediateOutputPath, "staticwebassets.publish.json")));

            manifest.Assets.Should().Contain(a => a.AssetTraitName == "Content-Encoding" && a.AssetTraitValue == "br");
            manifest.Assets.Should().NotContain(a => a.AssetTraitValue == "zstd");
        }

        [TestMethod]
        public void Build_Detects_PrecompressedZstandardAssets()
        {
            var testAsset = "RazorAppWithP2PReference";
            ProjectDirectory = CreateAspNetSdkTestAsset(testAsset);

            var file = Path.Combine(ProjectDirectory.Path, "ClassLibrary", "wwwroot", "js", "project-transitive-dep.js");
            var zstdFile = file + ".zst";

            using (var zstdStream = new ZstandardStream(File.Create(zstdFile), CompressionMode.Compress))
            {
                using var stream = File.OpenRead(file);
                stream.CopyTo(zstdStream);
            }

            var build = CreateBuildCommand(ProjectDirectory, "AppWithP2PReference");
            ExecuteCommand(build).Should().Pass();

            var intermediateOutputPath = build.GetIntermediateDirectory(DefaultTfm, "Debug").ToString();
            var manifest = StaticWebAssetsManifest.FromJsonBytes(File.ReadAllBytes(Path.Combine(intermediateOutputPath, "staticwebassets.build.json")));

            var zstdAsset = manifest.Assets.Single(a => a.RelativePath == "js/project-transitive-dep.js.zst");
            zstdAsset.AssetRole.Should().Be("Alternative");
            zstdAsset.AssetTraitName.Should().Be("Content-Encoding");
            zstdAsset.AssetTraitValue.Should().Be("zstd");
            manifest.Assets.Single(a => a.Identity == zstdAsset.RelatedAsset).RelativePath.Should().Be("js/project-transitive-dep.js");

            manifest.Assets.Should().NotContain(a => a.RelativePath.StartsWith("js/project-transitive-dep.js.zst."));

            var endpoints = manifest.Endpoints.Where(e => e.AssetFile == zstdAsset.Identity).ToArray();
            endpoints.Should().NotBeEmpty();
            endpoints.Should().OnlyContain(e => e.ResponseHeaders.Any(h => h.Name == "Content-Encoding" && h.Value == "zstd"));
        }

        [TestMethod]
        public void Publish_PassesZstandardCompressionLevel_ToZstandardCompressTask()
        {
            var testAsset = "RazorAppWithP2PReference";
            ProjectDirectory = CreateAspNetSdkTestAsset(testAsset)
                .WithProjectChanges((project, xml) =>
                {
                    if (!project.Contains("ClassLibrary"))
                    {
                        xml.Descendants("PropertyGroup")
                            .First().Add(new XElement("ZstandardCompressionLevel", "3"));
                    }
                });

            var publish = CreatePublishCommand(ProjectDirectory, "AppWithP2PReference");
            var result = ExecuteCommand(publish, "-v:diag");
            result.Should().Pass();

            var zstdTasks = Regex.Matches(
                result.StdOut!,
                @"Task ""ZstandardCompress"".*?Done executing task ""ZstandardCompress""",
                RegexOptions.Singleline);

            zstdTasks.Cast<Match>().Should().Contain(
                task => task.Value.Contains("CompressionLevel=3")
                    && Regex.IsMatch(task.Value, @"^\s*-c\s*\r?\n\s*3\s*$", RegexOptions.Multiline),
                "the publish-time ZstandardCompress task should receive and pass on the level");
        }

        [TestMethod]
        [DataRow("BrotliCompressionLevel")]
        [DataRow("_BlazorBrotliCompressionLevel")]
        public void Publish_PassesBrotliCompressionLevel_ToBrotliCompressTask(string propertyName)
        {
            var testAsset = "RazorAppWithP2PReference";
            ProjectDirectory = CreateAspNetSdkTestAsset(testAsset)
                .WithProjectChanges((project, xml) =>
                {
                    if (!project.Contains("ClassLibrary"))
                    {
                        xml.Descendants("PropertyGroup")
                            .First().Add(new XElement(propertyName, "Optimal"));
                    }
                });

            var publish = CreatePublishCommand(ProjectDirectory, "AppWithP2PReference");
            var result = ExecuteCommand(publish, "-v:diag");
            result.Should().Pass();

            var brotliTasks = Regex.Matches(
                result.StdOut!,
                @"Task ""BrotliCompress"".*?Done executing task ""BrotliCompress""",
                RegexOptions.Singleline);

            brotliTasks.Cast<Match>().Should().Contain(
                task => task.Value.Contains("CompressionLevel=Optimal")
                    && Regex.IsMatch(task.Value, @"^\s*-c\s*\r?\n\s*Optimal\s*$", RegexOptions.Multiline),
                "the publish-time BrotliCompress task should receive and pass on the Optimal level");
        }
    }
}
