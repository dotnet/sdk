// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.InteropServices;
using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;

namespace Microsoft.NET.Build.Tasks.UnitTests;

[TestClass]
public class GivenAResolveReadyToRunCompilers : SdkTest
{
    [TestMethod]
    [DataRow("android-arm64", "10.0.16", "linux", "arm64")]
    [DataRow("android-x64", "10.0.16", "linux", "x64")]
    [DataRow("android-arm64", "11.0.0", "android", "arm64")]
    [DataRow("android-x64", "11.0.0", "android", "x64")]
    public void ItResolvesAndroidTargetOSForTheCrossgen2Version(
        string runtimeIdentifier,
        string crossgen2Version,
        string expectedOS,
        string expectedArchitecture)
    {
        string directory = TestAssetsManager.CreateTestDirectory(
            identifier: $"{runtimeIdentifier}_{crossgen2Version}").Path;
        string runtimeGraphPath = Path.Combine(directory, "runtime.json");
        File.WriteAllText(runtimeGraphPath, """
            {
                "runtimes": {
                    "any": { "#import": [] },
                    "linux": { "#import": ["any"] },
                    "android": { "#import": ["linux"] },
                    "android-arm64": { "#import": ["android"] },
                    "android-x64": { "#import": ["android"] }
                }
            }
            """);
        string toolsDirectory = Path.Combine(directory, "tools");
        Directory.CreateDirectory(toolsDirectory);
        File.WriteAllText(Path.Combine(toolsDirectory,
            RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "crossgen2.exe" : "crossgen2"), string.Empty);

        TaskItem runtimePack = new(directory);
        runtimePack.SetMetadata(MetadataKeys.FrameworkName, "Microsoft.NETCore.App");
        runtimePack.SetMetadata(MetadataKeys.RuntimeIdentifier, runtimeIdentifier);
        runtimePack.SetMetadata(MetadataKeys.PackageDirectory, directory);

        TaskItem crossgen2Pack = new(directory);
        crossgen2Pack.SetMetadata(MetadataKeys.RuntimeIdentifier, "win-x64");
        crossgen2Pack.SetMetadata(MetadataKeys.PackageDirectory, directory);
        crossgen2Pack.SetMetadata(MetadataKeys.NuGetPackageVersion, crossgen2Version);

        ResolveReadyToRunCompilers task = new()
        {
            BuildEngine = new MockBuildEngine(),
            RuntimePacks = new ITaskItem[] { runtimePack },
            Crossgen2Packs = new ITaskItem[] { crossgen2Pack },
            TargetingPacks = Array.Empty<ITaskItem>(),
            RuntimeGraphPath = runtimeGraphPath,
            NETCoreSdkRuntimeIdentifier = "win-x64",
            ReadyToRunUseCrossgen2 = true
        };

        task.Execute().Should().BeTrue();
        task.Crossgen2Tool.GetMetadata(MetadataKeys.TargetOS).Should().Be(expectedOS);
        task.Crossgen2Tool.GetMetadata(MetadataKeys.TargetArch).Should().Be(expectedArchitecture);
    }
}
