// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.InteropServices;
using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;

namespace Microsoft.NET.Build.Tasks.UnitTests
{
    [TestClass]
    public class GivenAResolveReadyToRunCompilers
    {
        [TestMethod]
        [DataRow("linux-x64", "linux", "x64")]
        [DataRow("android-arm64", "android", "arm64")]
        [DataRow("openharmony-arm64", "openharmony", "arm64")]
        [DataRow("openharmony-x64", "openharmony", "x64")]
        [DataRow("osx-x64", "osx", "x64")]
        [DataRow("win-x64", "windows", "x64")]
        [DataRow("ios-arm64", "ios", "arm64")]
        [DataRow("iossimulator-arm64", "iossimulator", "arm64")]
        [DataRow("tvos-arm64", "tvos", "arm64")]
        [DataRow("tvossimulator-arm64", "tvossimulator", "arm64")]
        [DataRow("maccatalyst-arm64", "maccatalyst", "arm64")]
        [DataRow("freebsd-x64", "freebsd", "x64")]
        [DataRow("openbsd-x64", "openbsd", "x64")]
        [DataRow("browser-wasm", "browser", "wasm")]
        [DataRow("wasi-wasm", "wasi", "wasm")]
        public void It_resolves_crossgen2_metadata_for_supported_target_os_rids(
            string runtimeIdentifier,
            string expectedTargetOS,
            string expectedArchitecture)
        {
            var (task, _, packageDirectory, runtimeGraphPath) = CreateTask(runtimeIdentifier);

            try
            {
                task.Execute().Should().BeTrue();
                task.Crossgen2Tool.Should().NotBeNull();
                task.Crossgen2Tool.GetMetadata(MetadataKeys.TargetOS).Should().Be(expectedTargetOS);
                task.Crossgen2Tool.GetMetadata(MetadataKeys.TargetArch).Should().Be(expectedArchitecture);
            }
            finally
            {
                File.Delete(runtimeGraphPath);
                Directory.Delete(packageDirectory, recursive: true);
            }
        }

        [TestMethod]
        [DataRow("illumos-x64")]
        [DataRow("solaris-x64")]
        [DataRow("haiku-x64")]
        public void It_rejects_crossgen2_for_unsupported_target_os_rids(string runtimeIdentifier)
        {
            var (task, buildEngine, packageDirectory, runtimeGraphPath) = CreateTask(runtimeIdentifier);

            try
            {
                task.Execute().Should().BeFalse();
                task.Crossgen2Tool.Should().BeNull();
                buildEngine.Errors.Should().ContainSingle();
            }
            finally
            {
                File.Delete(runtimeGraphPath);
                Directory.Delete(packageDirectory, recursive: true);
            }
        }

        private static (ResolveReadyToRunCompilers Task, MockBuildEngine BuildEngine, string PackageDirectory, string RuntimeGraphPath) CreateTask(
            string runtimeIdentifier)
        {
            string packageDirectory = Path.Combine(Path.GetTempPath(), "r2r-" + Guid.NewGuid().ToString("N"));
            string runtimeGraphPath = Path.GetTempFileName();
            Directory.CreateDirectory(Path.Combine(packageDirectory, "tools"));

            int separator = runtimeIdentifier.LastIndexOf('-');
            string platform = runtimeIdentifier.Substring(0, separator);
            string runtimeGraph = $$"""
                {
                    "runtimes": {
                        "any": {
                            "#import": []
                        },
                        "{{platform}}": {
                            "#import": ["any"]
                        },
                        "{{runtimeIdentifier}}": {
                            "#import": ["{{platform}}"]
                        }
                    }
                }
                """;

            File.WriteAllText(runtimeGraphPath, runtimeGraph);
            File.WriteAllText(
                Path.Combine(
                    packageDirectory,
                    "tools",
                    RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "crossgen2.exe" : "crossgen2"),
                string.Empty);

            TaskItem runtimePack = new(packageDirectory);
            runtimePack.SetMetadata(MetadataKeys.FrameworkName, "Microsoft.NETCore.App");
            runtimePack.SetMetadata(MetadataKeys.RuntimeIdentifier, runtimeIdentifier);
            runtimePack.SetMetadata(MetadataKeys.PackageDirectory, packageDirectory);

            TaskItem crossgen2Pack = new(packageDirectory);
            crossgen2Pack.SetMetadata(MetadataKeys.RuntimeIdentifier, "linux-x64");
            crossgen2Pack.SetMetadata(MetadataKeys.PackageDirectory, packageDirectory);
            crossgen2Pack.SetMetadata(MetadataKeys.NuGetPackageVersion, "11.0.0");

            MockBuildEngine buildEngine = new();
            ResolveReadyToRunCompilers task = new()
            {
                BuildEngine = buildEngine,
                RuntimePacks = new ITaskItem[] { runtimePack },
                Crossgen2Packs = new ITaskItem[] { crossgen2Pack },
                TargetingPacks = Array.Empty<ITaskItem>(),
                RuntimeGraphPath = runtimeGraphPath,
                NETCoreSdkRuntimeIdentifier = "linux-x64",
                ReadyToRunUseCrossgen2 = true
            };

            return (task, buildEngine, packageDirectory, runtimeGraphPath);
        }
    }
}
