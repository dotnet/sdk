// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.InteropServices;
using EndToEnd.Installer.Tests.Utilities;

namespace EndToEnd.Installer.Tests;

[TestClass]
public class GivenDotNetLinuxInstallers : SdkTest
{
    private static readonly string[] ExcludedDebSuffixes = ["-newkey"];
    private static readonly string[] ExcludedRpmSuffixes = ["-newkey", "-azl"];

    [TestMethod]
    public void DebPackagePreservesSymbolicLinks() =>
        FileLinkHelpers.VerifyInstallerSymlinks(
            OSPlatform.Linux,
            "dotnet-sdk-*.deb",
            ExcludedDebSuffixes,
            ExtractDebPackage,
            TestAssetsManager,
            Log);

    private void ExtractDebPackage(string installerPath, string tempDir)
    {
        // Extract the deb package (ar archive containing data.tar.gz)
        var dataDir = Path.Combine(tempDir, "data");
        Directory.CreateDirectory(dataDir);

        new RunExeCommand(Log, "ar")
            .WithWorkingDirectory(tempDir)
            .Execute("x", installerPath)
            .Should().Pass();

        // Find and extract data.tar (could be .gz, .xz, or .zst)
        var dataTar = Directory.GetFiles(tempDir, "data.tar*").FirstOrDefault();
        if (dataTar != null)
        {
            FileLinkHelpers.ExtractTar(dataTar, dataDir, Log);
        }
    }

    [TestMethod]
    public void RpmPackagePreservesSymbolicLinks() =>
        FileLinkHelpers.VerifyInstallerSymlinks(
            OSPlatform.Linux,
            "dotnet-sdk-*.rpm",
            ExcludedRpmSuffixes,
            ExtractRpmPackage,
            TestAssetsManager,
            Log);

    private void ExtractRpmPackage(string installerPath, string tempDir) =>
        // Extract rpm using rpm2cpio and cpio
        new RunExeCommand(Log, "sh")
            .WithWorkingDirectory(tempDir)
            .Execute("-c", $"rpm2cpio '{installerPath}' | cpio -idmv")
            .Should().Pass();
}
