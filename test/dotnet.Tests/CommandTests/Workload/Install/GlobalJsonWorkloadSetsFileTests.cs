// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.IO.Pipes;
using System.Runtime.CompilerServices;
using System.Runtime.Versioning;
using System.Security;
using System.Security.Principal;
using System.Text.Json;
using Microsoft.DotNet.Cli.Commands.Workload;
using Microsoft.DotNet.Cli.Installer.Windows;
using Microsoft.NET.Sdk.WorkloadManifestReader;

namespace Microsoft.DotNet.Cli.Workload.Install.Tests;

[TestClass]
public class GlobalJsonWorkloadSetsFileTests : SdkTest
{
    private static readonly SdkFeatureBand s_featureBand = new("10.0.100");

    private static DriveType DriveLookupNotExpected(string root) =>
        throw new InvalidOperationException($"Drive type lookup for '{root}' was not expected.");

    [TestMethod]
    [OSCondition(OperatingSystems.Windows)]
    [DataRow(@"\\server\share\global.json")]
    [DataRow(@"//server/share/global.json")]
    [DataRow(@"\\server@SSL\DavWWWRoot\global.json")]
    [DataRow(@"\\server@8080\share\global.json")]
    [DataRow(@"\\?\UNC\server\share\global.json")]
    [DataRow(@"\\?\C:\repo\global.json")]
    [DataRow(@"\\.\C:\repo\global.json")]
    [DataRow(@"\??\C:\repo\global.json")]
    [DataRow(@"\repo\global.json")]
    [DataRow(@"repo\global.json")]
    [DataRow(@"global.json")]
    [DataRow(@"C:global.json")]
    [DataRow(@"file://server/share/global.json")]
    [DataRow(@"https://server/global.json")]
    [DataRow(@"C:\repo\global.json:stream")]
    public void GivenNonLocalPathOnWindowsItThrowsBeforeOpeningFiles(string globalJsonPath)
    {
        GivenUnsupportedPathItThrows(globalJsonPath, DriveLookupNotExpected, identifier: globalJsonPath.GetHashCode().ToString("x8"));
    }

    [TestMethod]
    [OSCondition(ConditionMode.Exclude, OperatingSystems.Windows)]
    [DataRow(@"global.json")]
    [DataRow(@"repo/global.json")]
    [DataRow(@"\\server\share\global.json")]
    [DataRow(@"C:\repo\global.json")]
    [DataRow(@"file:///repo/global.json")]
    public void GivenNonLocalPathOnUnixItThrowsBeforeOpeningFiles(string globalJsonPath)
    {
        GivenUnsupportedPathItThrows(globalJsonPath, DriveLookupNotExpected, identifier: globalJsonPath.GetHashCode().ToString("x8"));
    }

    [TestMethod]
    [OSCondition(OperatingSystems.Windows)]
    [DataRow(@"\\localhost\{0}$\{1}")]
    [DataRow(@"\\127.0.0.1\{0}$\{1}")]
    [DataRow(@"\\0--1.ipv6-literal.net\{0}$\{1}")]
    [DataRow(@"\\?\UNC\localhost\{0}$\{1}")]
    [DataRow(@"\\localhost@80\DavWWWRoot\{0}$\{1}")]
    public void GivenLoopbackPathToTestProjectGlobalJsonItThrows(string pathFormat)
    {
        var (localGlobalJsonPath, loopbackPath) = GetLoopbackPathToTestProjectGlobalJson(pathFormat);
        File.Exists(localGlobalJsonPath).Should().BeTrue();

        //  DriveLookupNotExpected also proves the path is rejected from its syntax alone, without touching the drive.
        GivenUnsupportedPathItThrows(loopbackPath, DriveLookupNotExpected, identifier: pathFormat.GetHashCode().ToString("x8"));
    }

    //  Demonstrates the attack the validation blocks: the loopback path really resolves to the test project's
    //  global.json, so without validation the elevated reader would open it over SMB. Administrative shares can be
    //  disabled or blocked by policy, in which case the test reports Inconclusive rather than passing silently.
    [TestMethod]
    [OSCondition(OperatingSystems.Windows)]
    [DataRow(@"\\localhost\{0}$\{1}")]
    [DataRow(@"\\127.0.0.1\{0}$\{1}")]
    public void GivenReachableLoopbackPathToTestProjectGlobalJsonItIsRejectedInsteadOfRead(string pathFormat)
    {
        var (_, loopbackPath) = GetLoopbackPathToTestProjectGlobalJson(pathFormat);

        string? versionReadOverLoopback;
        try
        {
            versionReadOverLoopback = SdkDirectoryWorkloadManifestProvider.GlobalJsonReader.GetWorkloadVersionFromGlobalJson(loopbackPath, out _);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Assert.Inconclusive($"The loopback administrative share is not reachable, so '{loopbackPath}' cannot be read: {ex.Message}");
            return;
        }

        versionReadOverLoopback.Should().Be("10.0.100");

        GivenUnsupportedPathItThrows(loopbackPath, DriveLookupNotExpected, identifier: pathFormat.GetHashCode().ToString("x8"));
    }

    /// <summary>
    ///  Copies the WorkloadSetGlobalJson test project and returns the local path of its global.json together with a
    ///  loopback path (for example <c>\\localhost\D$\...\global.json</c>) that points back at the same file.
    /// </summary>
    private (string LocalPath, string LoopbackPath) GetLoopbackPathToTestProjectGlobalJson(string pathFormat,
        [CallerMemberName] string testName = "")
    {
        var testAsset = TestAssetsManager.CopyTestAsset("WorkloadSetGlobalJson", testName, identifier: pathFormat.GetHashCode().ToString("x8"))
            .WithSource();
        var localGlobalJsonPath = Path.GetFullPath(Path.Combine(testAsset.Path, "global.json"));
        var root = Path.GetPathRoot(localGlobalJsonPath)!;
        return (localGlobalJsonPath, string.Format(pathFormat, root[0], localGlobalJsonPath.Substring(root.Length)));
    }

    [TestMethod]
    [OSCondition(OperatingSystems.Windows)]
    //  Directory link to a UNC share.
    [DataRow(@"C:\repo\link\global.json", @"C:\repo\link=>\\server\share", false)]
    //  File link to a WebDAV location.
    [DataRow(@"C:\repo\global.json", @"C:\repo\global.json=>\\server@SSL\DavWWWRoot\global.json", false)]
    //  Device-namespace UNC link target.
    [DataRow(@"C:\repo\link\global.json", @"C:\repo\link=>\\?\UNC\server\share", false)]
    //  Local link whose target directory contains a second link to a UNC share.
    [DataRow(@"C:\a\repo\global.json", @"C:\a=>D:\b|D:\b\repo=>\\localhost\D$\repo", false)]
    //  Link to a mapped network drive.
    [DataRow(@"C:\repo\link\global.json", @"C:\repo\link=>Z:\share", false)]
    //  Link cycle.
    [DataRow(@"C:\a\global.json", @"C:\a=>C:\b|C:\b=>C:\a", false)]
    //  Links that stay local, including a relative target, are accepted.
    [DataRow(@"C:\repo\link\global.json", @"C:\repo\link=>D:\elsewhere", true)]
    [DataRow(@"C:\repo\link\global.json", @"C:\repo\link=>..\other", true)]
    [DataRow(@"C:\repo\global.json", "", true)]
    public void ItValidatesLinkTargetsWithoutFollowingThem(string path, string links, bool expected)
    {
        var linkTargets = links
            .Split('|', StringSplitOptions.RemoveEmptyEntries)
            .Select(link => link.Split("=>"))
            .ToDictionary(parts => parts[0], parts => parts[1], StringComparer.OrdinalIgnoreCase);
        DriveType GetDriveType(string root) => root.Equals(@"Z:\", StringComparison.OrdinalIgnoreCase) ? DriveType.Network : DriveType.Fixed;

        var queriedPaths = new List<string>();
        string? GetLinkTarget(string candidate)
        {
            //  Only components already proven local may be inspected; a link target must never be followed.
            GlobalJsonWorkloadSetsFile.IsLocalFullyQualifiedPath(candidate, GetDriveType).Should().BeTrue(
                $"'{candidate}' should have been validated before it was inspected");
            queriedPaths.Add(candidate);
            return linkTargets.TryGetValue(candidate, out var target) ? target : null;
        }

        GlobalJsonWorkloadSetsFile.ResolvesToLocalPath(path, GetDriveType, GetLinkTarget).Should().Be(expected);
        queriedPaths.Should().NotBeEmpty();
    }

    [TestMethod]
    [OSCondition(OperatingSystems.Windows)]
    public void GivenJunctionToLocalTestProjectItReadsGlobalJson()
    {
        var testAsset = TestAssetsManager.CopyTestAsset("WorkloadSetGlobalJson").WithSource();
        var junctionPath = Path.Combine(CreateTestDirectory(), "junction");

        //  Junctions can be created without the symbolic-link privilege.
        new RunExeCommand(Log, "cmd", "/c", "mklink", "/J", junctionPath, testAsset.Path)
            .Execute()
            .Should().Pass();

        var globalJsonPath = Path.Combine(junctionPath, "global.json");
        var file = new GlobalJsonWorkloadSetsFile(s_featureBand, Path.Combine(CreateTestDirectory(identifier: "dotnet"), "dotnet"), _ => DriveType.Fixed);
        WriteGcRoots(file, new Dictionary<string, string> { [globalJsonPath] = "10.0.100" });

        file.GetGlobalJsonWorkloadSetVersions().Should().BeEquivalentTo(new Dictionary<string, string> { [globalJsonPath] = "10.0.100" });
    }

    //  Two junctions that point at each other prove that real links are inspected before anything is opened: without the
    //  link check, opening the path fails with an IOException from the file system instead of the validation error.
    [TestMethod]
    [OSCondition(OperatingSystems.Windows)]
    public void GivenJunctionCycleItThrowsWithoutFollowingIt()
    {
        var testDirectory = CreateTestDirectory();
        var first = Path.Combine(testDirectory, "first");
        var second = Path.Combine(testDirectory, "second");
        Directory.CreateDirectory(second);
        new RunExeCommand(Log, "cmd", "/c", "mklink", "/J", first, second).Execute().Should().Pass();
        Directory.Delete(second);
        new RunExeCommand(Log, "cmd", "/c", "mklink", "/J", second, first).Execute().Should().Pass();

        try
        {
            GivenUnsupportedPathItThrows(Path.Combine(first, "global.json"), _ => DriveType.Fixed, identifier: "gcroots");
        }
        finally
        {
            //  Test directory cleanup cannot enumerate a junction cycle, so remove the junctions themselves.
            Directory.Delete(first);
            Directory.Delete(second);
        }
    }

    //  A local directory symbolic link that points at the test project through the loopback administrative share.
    //  Opening the path would silently go over SMB, so it must be rejected even though the path itself is local.
    [TestMethod]
    [OSCondition(OperatingSystems.Windows)]
    public void GivenSymbolicLinkToLoopbackTestProjectItThrows()
    {
        var (_, loopbackPath) = GetLoopbackPathToTestProjectGlobalJson(@"\\localhost\{0}$\{1}");
        var linkPath = Path.Combine(CreateTestDirectory(), "link");

        try
        {
            Directory.CreateSymbolicLink(linkPath, Path.GetDirectoryName(loopbackPath)!);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Assert.Inconclusive($"Creating a symbolic link requires elevation or Developer Mode: {ex.Message}");
            return;
        }

        GivenUnsupportedPathItThrows(Path.Combine(linkPath, "global.json"), _ => DriveType.Fixed, identifier: "gcroots");
    }

    [TestMethod]
    [OSCondition(OperatingSystems.Windows)]
    public void GivenMappedNetworkDrivePathItThrows()
    {
        var queriedRoots = new List<string>();
        GivenUnsupportedPathItThrows(@"Z:\repo\global.json", root =>
        {
            queriedRoots.Add(root);
            return DriveType.Network;
        });

        queriedRoots.Should().Equal(@"Z:\");
    }

    [TestMethod]
    [OSCondition(OperatingSystems.Windows)]
    public void GivenAnyInvalidPathItThrowsBeforeReadingValidPaths()
    {
        var testDirectory = CreateTestDirectory();
        var validGlobalJsonPath = WriteGlobalJson(testDirectory, "10.0.100");
        var invalidGlobalJsonPath = @"\\server\share\global.json";

        var file = new GlobalJsonWorkloadSetsFile(s_featureBand, Path.Combine(testDirectory, "dotnet"), _ => DriveType.Fixed);
        WriteGcRoots(file, new Dictionary<string, string>
        {
            [validGlobalJsonPath] = "10.0.100",
            [invalidGlobalJsonPath] = "10.0.100",
        });

        //  Hold the valid global.json open exclusively. If it were read before validation completed, this
        //  would surface as an IOException instead of the expected validation error.
        using (File.Open(validGlobalJsonPath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var exception = Assert.ThrowsExactly<InvalidDataException>(() => file.GetGlobalJsonWorkloadSetVersions());
            exception.Message.Should().Contain(invalidGlobalJsonPath);
        }
    }

    [TestMethod]
    [OSCondition(OperatingSystems.Windows)]
    [SupportedOSPlatform("windows")]
    public async Task GivenDirectoryReplacementTrackedPathsAreReadAsPipeClient()
    {
        var testDirectory = CreateTestDirectory();
        var trackedDirectory = Path.Combine(testDirectory, "tracked");
        var originalDirectory = Path.Combine(testDirectory, "original");
        var replacementDirectory = Path.Combine(testDirectory, "replacement");
        var trackedPath = WriteGlobalJson(trackedDirectory, "10.0.100");
        WriteGlobalJson(replacementDirectory, "10.0.101");
        var otherPath = WriteGlobalJson(Path.Combine(testDirectory, "other"), "10.0.100");

        string pipeName = Guid.NewGuid().ToString();
        using var serverPipe = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1,
            PipeTransmissionMode.Message, PipeOptions.Asynchronous);
        using var clientPipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut,
            PipeOptions.Asynchronous, TokenImpersonationLevel.Impersonation);
        var connection = serverPipe.WaitForConnectionAsync(TestContext.CancellationToken);
        await clientPipe.ConnectAsync(TestContext.CancellationToken);
        await connection;
        // Impersonation uses the identity associated with the last message read by the server.
        var request = clientPipe.WriteAsync(new byte[] { 1 }, TestContext.CancellationToken);
        serverPipe.ReadByte().Should().Be(1);
        await request;
        var dispatcher = new InstallMessageDispatcher(serverPipe);
        using var caller = WindowsIdentity.GetCurrent();

        void AssertClientIdentity()
        {
            using var identity = WindowsIdentity.GetCurrent(ifImpersonating: true);
            Assert.IsNotNull(identity);
            identity.ImpersonationLevel.Should().Be(TokenImpersonationLevel.Impersonation);
            Assert.AreEqual(caller.User, identity.User);
        }

        int inspectedPaths = 0;
        bool junctionCreated = false;
        var file = new GlobalJsonWorkloadSetsFile(s_featureBand, Path.Combine(testDirectory, "dotnet"), _ =>
        {
            AssertClientIdentity();
            if (++inspectedPaths == 2)
            {
                // The first entry has passed inspection. Replace its directory before it is opened.
                // A local junction exercises replacement without requiring symlink privileges or an SMB server.
                Directory.Move(trackedDirectory, originalDirectory);
                new RunExeCommand(Log, "cmd", "/c", "mklink", "/J", trackedDirectory, replacementDirectory)
                    .Execute().Should().Pass();
                junctionCreated = true;
            }
            return DriveType.Fixed;
        });
        WriteGcRoots(file, new Dictionary<string, string>
        {
            [trackedPath] = "10.0.100",
            [otherPath] = "10.0.100",
        });

        try
        {
            var versions = file.GetGlobalJsonWorkloadSetVersions(action => dispatcher.RunAsClient(() =>
            {
                AssertClientIdentity();
                action();
                AssertClientIdentity();
                // Both reads must have completed before impersonation ends. A later path-based read must fail.
                Directory.Delete(trackedDirectory);
                junctionCreated = false;
                File.Delete(otherPath);
            }));

            inspectedPaths.Should().Be(2);
            // The replacement version was read, not the original one, and therefore its GC root was pruned.
            versions.Should().BeEquivalentTo(new Dictionary<string, string> { [otherPath] = "10.0.100" });
            ReadGcRoots(file).Should().BeEquivalentTo(versions);
            using var impersonatedIdentity = WindowsIdentity.GetCurrent(ifImpersonating: true);
            impersonatedIdentity.Should().BeNull();
        }
        finally
        {
            if (junctionCreated)
            {
                Directory.Delete(trackedDirectory);
            }
        }
    }

    [TestMethod]
    [OSCondition(OperatingSystems.Windows)]
    [SupportedOSPlatform("windows")]
    [DataRow(TokenImpersonationLevel.Anonymous)]
    [DataRow(TokenImpersonationLevel.Identification)]
    [DataRow(TokenImpersonationLevel.Impersonation)]
    public async Task GivenTrackedPathAccessFailureItRestoresServerIdentity(TokenImpersonationLevel impersonationLevel)
    {
        var testDirectory = CreateTestDirectory(identifier: impersonationLevel.ToString());
        var globalJsonPath = impersonationLevel == TokenImpersonationLevel.Impersonation
            ? @"\\server\share\global.json"
            : WriteGlobalJson(testDirectory, "10.0.100");
        var file = new GlobalJsonWorkloadSetsFile(s_featureBand, Path.Combine(testDirectory, "dotnet"), DriveLookupNotExpected);
        WriteGcRoots(file, new Dictionary<string, string> { [globalJsonPath] = "10.0.100" });
        string originalContents = File.ReadAllText(file.Path);
        string pipeName = Guid.NewGuid().ToString();
        using var serverPipe = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1,
            PipeTransmissionMode.Message, PipeOptions.Asynchronous);
        using var clientPipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut,
            PipeOptions.Asynchronous, impersonationLevel);
        var connection = serverPipe.WaitForConnectionAsync(TestContext.CancellationToken);
        await clientPipe.ConnectAsync(TestContext.CancellationToken);
        await connection;
        var request = clientPipe.WriteAsync(new byte[] { 1 }, TestContext.CancellationToken);
        serverPipe.ReadByte().Should().Be(1);
        await request;
        var dispatcher = new InstallMessageDispatcher(serverPipe);

        if (impersonationLevel == TokenImpersonationLevel.Impersonation)
        {
            Assert.ThrowsExactly<InvalidDataException>(() => file.GetGlobalJsonWorkloadSetVersions(dispatcher.RunAsClient));
        }
        else
        {
            Assert.ThrowsExactly<SecurityException>(() => file.GetGlobalJsonWorkloadSetVersions(dispatcher.RunAsClient));
        }

        File.ReadAllText(file.Path).Should().Be(originalContents);
        using var identity = WindowsIdentity.GetCurrent(ifImpersonating: true);
        identity.Should().BeNull();
    }

    [TestMethod]
    public void GivenLocalPathItReturnsWorkloadSetVersions()
    {
        var testDirectory = CreateTestDirectory();
        var unchangedGlobalJsonPath = WriteGlobalJson(Path.Combine(testDirectory, "unchanged"), "10.0.100");
        var changedGlobalJsonPath = WriteGlobalJson(Path.Combine(testDirectory, "changed"), "10.0.101");

        var file = new GlobalJsonWorkloadSetsFile(s_featureBand, Path.Combine(testDirectory, "dotnet"), _ => DriveType.Fixed);
        WriteGcRoots(file, new Dictionary<string, string>
        {
            [unchangedGlobalJsonPath] = "10.0.100",
            [changedGlobalJsonPath] = "10.0.100",
        });

        var versions = file.GetGlobalJsonWorkloadSetVersions();

        versions.Should().BeEquivalentTo(new Dictionary<string, string> { [unchangedGlobalJsonPath] = "10.0.100" });
        ReadGcRoots(file).Should().BeEquivalentTo(versions);
    }

    private void GivenUnsupportedPathItThrows(string globalJsonPath, Func<string, DriveType> getDriveType,
        [CallerMemberName] string testName = "", string identifier = "")
    {
        var testDirectory = CreateTestDirectory(testName, identifier);
        var file = new GlobalJsonWorkloadSetsFile(s_featureBand, Path.Combine(testDirectory, "dotnet"), getDriveType);
        WriteGcRoots(file, new Dictionary<string, string> { [globalJsonPath] = "10.0.100" });
        var originalContents = File.ReadAllText(file.Path);

        var exception = Assert.ThrowsExactly<InvalidDataException>(() => file.GetGlobalJsonWorkloadSetVersions());

        exception.Message.Should().Contain($"'{globalJsonPath}'");
        exception.Message.Should().Contain(file.Path);
        File.ReadAllText(file.Path).Should().Be(originalContents);
    }

    private string CreateTestDirectory([CallerMemberName] string testName = "", string identifier = "") =>
        TestAssetsManager.CreateTestDirectory(testName, identifier: identifier).Path;

    private static string WriteGlobalJson(string directory, string workloadVersion)
    {
        Directory.CreateDirectory(directory);
        var globalJsonPath = Path.Combine(directory, "global.json");
        File.WriteAllText(globalJsonPath, $$"""{ "sdk": { "workloadVersion": "{{workloadVersion}}" } }""");
        return globalJsonPath;
    }

    private static void WriteGcRoots(GlobalJsonWorkloadSetsFile file, Dictionary<string, string> contents)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file.Path)!);
        File.WriteAllText(file.Path, JsonSerializer.Serialize(contents));
    }

    private static Dictionary<string, string>? ReadGcRoots(GlobalJsonWorkloadSetsFile file) =>
        JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file.Path));
}
