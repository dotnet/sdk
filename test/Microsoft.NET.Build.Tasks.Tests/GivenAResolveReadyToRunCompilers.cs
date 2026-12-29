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
        [DataRow("win-x64", "windows", "x64")]
        [DataRow("win-arm64", "windows", "arm64")]
        [DataRow("linux-x64", "linux", "x64")]
        [DataRow("linux-musl-arm64", "linux", "arm64")]
        [DataRow("linux-bionic-arm64", "linux", "arm64")]
        [DataRow("android-arm64", "android", "arm64")]
        [DataRow("openharmony-arm64", "openharmony", "arm64")]
        [DataRow("osx-arm64", "osx", "arm64")]
        [DataRow("maccatalyst-arm64", "maccatalyst", "arm64")]
        [DataRow("ios-arm64", "ios", "arm64")]
        [DataRow("iossimulator-x64", "iossimulator", "x64")]
        [DataRow("tvos-arm64", "tvos", "arm64")]
        [DataRow("tvossimulator-arm64", "tvossimulator", "arm64")]
        [DataRow("freebsd-x64", "freebsd", "x64")]
        [DataRow("openbsd-x64", "openbsd", "x64")]
        [DataRow("illumos-x64", "illumos", "x64")]
#if !NETFRAMEWORK
        [DataRow("browser-wasm", "browser", "wasm")]
        [DataRow("wasi-wasm", "wasi", "wasm")]
#endif
        public void It_derives_the_target_os_from_a_portable_rid(string runtimeIdentifier, string expectedOS, string expectedArchitecture)
        {
            ITaskItem crossgen2Tool = ResolveCrossgen2(runtimeIdentifier, sdkRuntimeIdentifier: "linux-x64", sdkPortableRuntimeIdentifier: "linux-x64");

            crossgen2Tool.GetMetadata(MetadataKeys.TargetOS).Should().Be(expectedOS);
            crossgen2Tool.GetMetadata(MetadataKeys.TargetArch).Should().Be(expectedArchitecture);
        }

        [TestMethod]
        [DataRow("centos.8-x64", "linux-x64", "linux")]
        [DataRow("alpine.3.22-x64", "linux-musl-x64", "linux")]
        [DataRow("freebsd.14-x64", "freebsd-x64", "freebsd")]
        public void It_uses_the_portable_sdk_rid_when_targeting_the_non_portable_sdk_rid(string sdkRuntimeIdentifier, string sdkPortableRuntimeIdentifier, string expectedOS)
        {
            ITaskItem crossgen2Tool = ResolveCrossgen2(sdkRuntimeIdentifier, sdkRuntimeIdentifier, sdkPortableRuntimeIdentifier);

            crossgen2Tool.GetMetadata(MetadataKeys.TargetOS).Should().Be(expectedOS);
        }

        [TestMethod]
        [DataRow("linux", "linux")]
        [DataRow("linux-musl", "linux")]
        [DataRow("win", "windows")]
        [DataRow("windows", "windows")]
        public void It_prefers_the_target_os_override(string targetOSOverride, string expectedOS)
        {
            // Building for a non-portable RID that is not the RID of the SDK, as source-build does.
            ITaskItem crossgen2Tool = ResolveCrossgen2("fedora.42-x64", "centos.8-x64", "linux-x64", targetOSOverride);

            crossgen2Tool.GetMetadata(MetadataKeys.TargetOS).Should().Be(expectedOS);
        }

        private static ITaskItem ResolveCrossgen2(
            string runtimeIdentifier,
            string sdkRuntimeIdentifier,
            string sdkPortableRuntimeIdentifier,
            string? targetOSOverride = null)
        {
            string packageDirectory = Path.Combine(Path.GetTempPath(), "r2r-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(packageDirectory, "tools"));

            try
            {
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
                crossgen2Pack.SetMetadata(MetadataKeys.RuntimeIdentifier, sdkRuntimeIdentifier);
                crossgen2Pack.SetMetadata(MetadataKeys.PackageDirectory, packageDirectory);
                crossgen2Pack.SetMetadata(MetadataKeys.NuGetPackageVersion, "11.0.0");

                ResolveReadyToRunCompilers task = new()
                {
                    BuildEngine = new MockBuildEngine(),
                    RuntimePacks = new ITaskItem[] { runtimePack },
                    Crossgen2Packs = new ITaskItem[] { crossgen2Pack },
                    TargetingPacks = Array.Empty<ITaskItem>(),
                    // Only used to resolve the crossgen that predates crossgen2.
                    RuntimeGraphPath = string.Empty,
                    NETCoreSdkRuntimeIdentifier = sdkRuntimeIdentifier,
                    NETCoreSdkPortableRuntimeIdentifier = sdkPortableRuntimeIdentifier,
                    Crossgen2TargetOS = targetOSOverride,
                    ReadyToRunUseCrossgen2 = true
                };

                task.Execute().Should().BeTrue();
                task.Crossgen2Tool.Should().NotBeNull();
                return task.Crossgen2Tool;
            }
            finally
            {
                Directory.Delete(packageDirectory, recursive: true);
            }
        }
    }
}
