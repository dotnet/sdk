// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.Dotnet.Installation;
using Microsoft.Dotnet.Installation.Internal;
using Microsoft.DotNet.Tools.Bootstrapper;
using Microsoft.DotNet.Tools.Bootstrapper.Commands.Shared;
using Microsoft.DotNet.Tools.Dotnetup.Tests.Utilities;
using Microsoft.Deployment.DotNet.Releases;
using Spectre.Console;
using System.Text.Json;

namespace Microsoft.DotNet.Tools.Dotnetup.Tests;

[TestClass]
public class UpdateWorkflowTests
{
    [TestMethod]
    [DataRow(null, "10.0.1xx")]
    [DataRow("patch", "10.0.1xx")]
    [DataRow("feature", "10.0")]
    [DataRow("minor", "10")]
    [DataRow("major", "latest")]
    [DataRow("disable", "10.0.103")]
    public void GetChannelToUpdate_UsesGlobalJsonConstraintsInsteadOfCachedVersion(string? policy, string expectedChannel)
    {
        using var testEnv = new TestEnvironment();
        var path = Path.Combine(testEnv.TempRoot, "global.json");
        var policyProperty = policy is null ? "" : $""","rollForward":"{policy}" """;
        File.WriteAllText(path, $$$"""{"sdk":{"version":"10.0.103","allowPrerelease":false{{{policyProperty}}}}}""");
        var spec = RepositorySpec(path);
        spec.VersionOrChannel = "9.0.100";

        var channel = UpdateWorkflow.GetChannelToUpdate(spec)!;

        channel.Name.Should().Be(expectedChannel);
        channel.MinimumVersion!.ToString().Should().Be("10.0.103");
        channel.AllowPrerelease.Should().BeFalse();
        spec.VersionOrChannel.Should().Be("9.0.100");
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("""{"sdk":{"rollForward":"latestPatch"}}""")]
    [DataRow("""{"sdk":{"rollForward":"disable"}}""")]
    public void UpdateRemovesInactiveRepositoryRequirementAndCollectsItsSdk(string? contents)
    {
        using var testEnv = new TestEnvironment();
        using var mutex = new ScopedMutex(Constants.MutexNames.ModifyInstallationStates);
        var manifest = new DotnetupSharedManifest(testEnv.ManifestPath);
        var root = new DotnetInstallRoot(testEnv.InstallPath, InstallArchitecture.x64);
        var path = Path.Combine(testEnv.TempRoot, "global.json");
        if (contents is not null)
        {
            File.WriteAllText(path, contents);
        }
        manifest.AddInstallSpec(root, RepositorySpec(path));
        Directory.CreateDirectory(Path.Combine(root.Path, "sdk", "10.0.103"));
        manifest.AddInstallation(root, new Installation
        {
            Component = InstallComponent.SDK, Version = "10.0.103", Subcomponents = ["sdk/10.0.103"]
        });

        new UpdateWorkflow(new ChannelVersionResolver())
            .Execute(testEnv.ManifestPath, root.Path, InstallComponent.SDK, progressTarget: new NullProgressTarget());

        manifest.GetInstallSpecs(root).Should().BeEmpty();
        manifest.GetInstallations(root).Should().BeEmpty();
        Directory.Exists(Path.Combine(root.Path, "sdk", "10.0.103")).Should().BeFalse();
    }

    [TestMethod]
    public void InvalidRepositoryReportsFailureAfterOtherSpecsAreProcessed()
    {
        using var testEnv = new TestEnvironment();
        using var mutex = new ScopedMutex(Constants.MutexNames.ModifyInstallationStates);
        var manifest = new DotnetupSharedManifest(testEnv.ManifestPath);
        var root = new DotnetInstallRoot(testEnv.InstallPath, InstallArchitecture.x64);
        var invalidPath = Path.Combine(testEnv.TempRoot, "invalid.json");
        File.WriteAllText(invalidPath, "{broken");
        manifest.AddInstallSpec(root, RepositorySpec(invalidPath));
        manifest.AddInstallSpec(root, RepositorySpec(Path.Combine(testEnv.TempRoot, "missing.json")));
        manifest.AddInstallSpec(root, new InstallSpec
        {
            Component = InstallComponent.SDK, InstallSource = InstallSource.Explicit, VersionOrChannel = "9.0.100"
        });
        testEnv.StubComponentDirectories(null, (InstallComponent.SDK, "10.0.103"));
        manifest.AddInstallation(root, new Installation
        {
            Component = InstallComponent.SDK, Version = "10.0.103", Subcomponents = ["sdk/10.0.103"]
        });

        var update = () => new UpdateWorkflow(new ChannelVersionResolver())
            .Execute(testEnv.ManifestPath, root.Path, InstallComponent.SDK, progressTarget: new NullProgressTarget());
        var failure = update.Should().Throw<DotnetInstallException>().Which;
        failure.ErrorCode.Should().Be(DotnetInstallErrorCode.MalformedGlobalJson);
        failure.Message.Should().Contain(invalidPath);
        var remaining = manifest.GetInstallSpecs(root).ToList();
        remaining.Should().HaveCount(2);
        remaining.Should().Contain(s => s.GlobalJsonPath == invalidPath);
        remaining.Should().Contain(s => s.InstallSource == InstallSource.Explicit);
        manifest.GetInstallations(root).Should().ContainSingle().Which.Version.Should().Be("10.0.103");
        Directory.Exists(Path.Combine(root.Path, "sdk", "10.0.103")).Should().BeTrue();
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void UpdateUsesSavedRequirementAndDoesNotRewriteUnreadableFile(bool unreadable)
    {
        using var env = new TestEnvironment();
        using var mutex = new ScopedMutex(Constants.MutexNames.ModifyInstallationStates);
        var manifest = new DotnetupSharedManifest(env.ManifestPath);
        var root = new DotnetInstallRoot(env.InstallPath, InstallArchitecture.x64);
        var path = Path.Combine(env.TempRoot, "global.json");
        File.WriteAllText(path, """{"sdk":{"version":"10.0.103","allowPrerelease":false}}""");
        var spec = RepositorySpec(path);
        manifest.AddInstallSpec(root, spec);
        manifest.AddInstallSpec(root, RepositorySpec(Path.Combine(env.TempRoot, "missing.json")));
        foreach (var version in new[] { "10.0.103", "10.0.105" })
        {
            env.StubComponentDirectories(null, (InstallComponent.SDK, version));
            File.WriteAllText(Path.Combine(root.Path, "sdk", version, "dotnet.dll"), "");
            manifest.AddInstallation(root, new Installation
            {
                Component = InstallComponent.SDK, Version = version, Subcomponents = [$"sdk/{version}"]
            });
        }
        File.WriteAllText(Path.Combine(root.Path, DotnetupUtilities.GetDotnetExeName()), "");
        var releases = new OfflineReleaseManifest();
        var resolver = new ChannelVersionResolver(releases, new DailyChannelResolver(releases));
        var workflow = new UpdateWorkflow(resolver);
        workflow.Execute(env.ManifestPath, root.Path, InstallComponent.SDK, progressTarget: new NullProgressTarget());
        var saved = manifest.GetInstallSpecs(root).Single();
        saved.MinimumVersion.Should().Be("10.0.103");
        saved.AllowPrerelease.Should().BeFalse();
        File.WriteAllText(path, "{broken");
        using var locked = unreadable ? File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None) : null;

        workflow.Execute(env.ManifestPath, root.Path, InstallComponent.SDK,
            progressTarget: new NullProgressTarget(), updateGlobalJson: true);

        manifest.GetInstallations(root).Should().ContainSingle().Which.Version.Should().Be("10.0.105");
        var remaining = manifest.GetInstallSpecs(root).Should().ContainSingle().Subject;
        remaining.Should().BeEquivalentTo(saved);
        locked?.Dispose();
        File.ReadAllText(path).Should().Be("{broken");
    }

    [TestMethod]
    [DataRow("10.0.1xx", "10.0.103", false, false, false)]
    [DataRow("10.0", "10.0.103", false, false, true)]
    [DataRow("10.0.1xx", "10.0.102", false, false, true)]
    [DataRow("10.0.1xx", "10.0.103", true, false, true)]
    [DataRow("10.0.1xx", "10.0.103", false, true, true)]
    public void UpdateAlreadyInstalledSdk_CollectsOnlyWhenRepositoryRequirementChanges(
        string savedChannel, string savedMinimumVersion, bool savedAllowPrerelease,
        bool updateGlobalJson, bool collects)
    {
        using var env = new TestEnvironment();
        using var mutex = new ScopedMutex(Constants.MutexNames.ModifyInstallationStates);
        var manifest = new DotnetupSharedManifest(env.ManifestPath);
        var root = new DotnetInstallRoot(env.InstallPath, InstallArchitecture.x64);
        var path = Path.Combine(env.TempRoot, "global.json");
        File.WriteAllText(path, """{"sdk":{"version":"10.0.103","allowPrerelease":false}}""");
        var spec = RepositorySpec(path);
        spec.VersionOrChannel = savedChannel;
        spec.MinimumVersion = savedMinimumVersion;
        spec.AllowPrerelease = savedAllowPrerelease;
        manifest.AddInstallSpec(root, spec);
        foreach (var version in new[] { "10.0.103", "10.0.105" })
        {
            env.StubComponentDirectories(null, (InstallComponent.SDK, version));
            File.WriteAllText(Path.Combine(root.Path, "sdk", version, "dotnet.dll"), "");
            manifest.AddInstallation(root, new Installation
            {
                Component = InstallComponent.SDK, Version = version, Subcomponents = [$"sdk/{version}"]
            });
        }
        File.WriteAllText(Path.Combine(root.Path, DotnetupUtilities.GetDotnetExeName()), "");
        var releases = new OfflineReleaseManifest();

        new UpdateWorkflow(new ChannelVersionResolver(releases, new DailyChannelResolver(releases)))
            .Execute(env.ManifestPath, root.Path, InstallComponent.SDK,
                progressTarget: new NullProgressTarget(), updateGlobalJson: updateGlobalJson);

        manifest.GetInstallations(root).Should().HaveCount(collects ? 1 : 2)
            .And.Contain(i => i.Version == "10.0.105");
        Directory.Exists(Path.Combine(root.Path, "sdk", "10.0.103")).Should().Be(!collects);
        var saved = manifest.GetInstallSpecs(root).Should().ContainSingle().Subject;
        saved.VersionOrChannel.Should().Be("10.0.1xx");
        saved.MinimumVersion.Should().Be(updateGlobalJson ? "10.0.105" : "10.0.103");
        saved.AllowPrerelease.Should().BeFalse();
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void RepositoryChangedDuringUpdateReportsFailureAfterOtherSpecsAreProcessed(bool deleteFile)
    {
        using var env = new TestEnvironment();
        using var mutex = new ScopedMutex(Constants.MutexNames.ModifyInstallationStates);
        var manifest = new DotnetupSharedManifest(env.ManifestPath);
        var root = new DotnetInstallRoot(env.InstallPath, InstallArchitecture.x64);
        var path = Path.Combine(env.TempRoot, "global.json");
        var missingPath = Path.Combine(env.TempRoot, "missing.json");
        File.WriteAllText(path, """{"sdk":{"version":"10.0.103","allowPrerelease":false}}""");
        manifest.AddInstallSpec(root, RepositorySpec(path));
        manifest.AddInstallSpec(root, RepositorySpec(missingPath));
        env.StubComponentDirectories(null, (InstallComponent.SDK, "10.0.105"));
        File.WriteAllText(Path.Combine(root.Path, "sdk", "10.0.105", "dotnet.dll"), "");
        File.WriteAllText(Path.Combine(root.Path, DotnetupUtilities.GetDotnetExeName()), "");
        manifest.AddInstallation(root, new Installation
        {
            Component = InstallComponent.SDK, Version = "10.0.105", Subcomponents = ["sdk/10.0.105"]
        });
        var releases = new OfflineReleaseManifest
        {
            BeforeGetReleases = () =>
            {
                if (deleteFile)
                {
                    File.Delete(path);
                }
                else
                {
                    File.WriteAllText(path, "{broken");
                }
            }
        };

        var update = () => new UpdateWorkflow(new ChannelVersionResolver(releases, new DailyChannelResolver(releases)))
            .Execute(env.ManifestPath, root.Path, InstallComponent.SDK, progressTarget: new NullProgressTarget(), updateGlobalJson: true);

        var failure = update.Should().Throw<DotnetInstallException>().Which;
        failure.ErrorCode.Should().Be(deleteFile ? DotnetInstallErrorCode.ContextResolutionFailed : DotnetInstallErrorCode.MalformedGlobalJson);
        failure.Message.Should().Contain(path);
        if (deleteFile)
        {
            failure.InnerException.Should().BeOfType<FileNotFoundException>();
            File.Exists(path).Should().BeFalse();
        }
        else
        {
            failure.InnerException.Should().BeOfType<JsonException>();
            File.ReadAllText(path).Should().Be("{broken");
        }
        manifest.GetInstallSpecs(root).Should().NotContain(s => s.GlobalJsonPath == missingPath);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void UpdateKeepsNewerInstalledDailyBuildOnlyWhenItExistsOnDisk(bool dailyOnDisk)
    {
        using var env = new TestEnvironment();
        using var mutex = new ScopedMutex(Constants.MutexNames.ModifyInstallationStates);
        var manifest = new DotnetupSharedManifest(env.ManifestPath);
        var root = new DotnetInstallRoot(env.InstallPath, InstallArchitecture.x64);
        var path = Path.Combine(env.TempRoot, "global.json");
        File.WriteAllText(path, """{"sdk":{"version":"10.0.100-alpha.1","rollForward":"latestFeature","allowPrerelease":true}}""");
        var spec = RepositorySpec(path);
        spec.VersionOrChannel = "10.0";
        spec.MinimumVersion = "10.0.100-alpha.1";
        spec.AllowPrerelease = true;
        manifest.AddInstallSpec(root, spec);
        const string daily = "10.0.300-alpha.1.26615.106";
        const string release = "10.0.202";
        foreach (var version in dailyOnDisk ? new[] { daily } : new[] { release })
        {
            env.StubComponentDirectories(null, (InstallComponent.SDK, version));
            File.WriteAllText(Path.Combine(root.Path, "sdk", version, "dotnet.dll"), "");
        }
        File.WriteAllText(Path.Combine(root.Path, DotnetupUtilities.GetDotnetExeName()), "");
        foreach (var version in dailyOnDisk ? new[] { daily } : new[] { daily, release })
        {
            manifest.AddInstallation(root, new Installation
            {
                Component = InstallComponent.SDK, Version = version, Subcomponents = [$"sdk/{version}"]
            });
        }
        var releases = new OfflineReleaseManifest();

        new UpdateWorkflow(new ChannelVersionResolver(releases, new DailyChannelResolver(releases)))
            .Execute(env.ManifestPath, root.Path, InstallComponent.SDK, progressTarget: new NullProgressTarget());

        manifest.GetInstallations(root).Should().ContainSingle().Which.Version.Should().Be(dailyOnDisk ? daily : release);
    }

    [TestMethod]
    public void UpdateKeepsNewerStabilizedBuildMatchingThroughProductVersion()
    {
        using var env = new TestEnvironment();
        using var mutex = new ScopedMutex(Constants.MutexNames.ModifyInstallationStates);
        var manifest = new DotnetupSharedManifest(env.ManifestPath);
        var root = new DotnetInstallRoot(env.InstallPath, InstallArchitecture.x64);
        var path = Path.Combine(env.TempRoot, "global.json");
        File.WriteAllText(path, """{"sdk":{"version":"10.0.100","rollForward":"latestFeature","allowPrerelease":false}}""");
        var spec = RepositorySpec(path);
        spec.VersionOrChannel = "10.0";
        spec.MinimumVersion = "10.0.100";
        spec.AllowPrerelease = false;
        manifest.AddInstallSpec(root, spec);
        const string stabilized = "10.0.300-rtm.26615.106";
        const string release = "10.0.202";
        foreach (var layout in new[] { "10.0.300", release })
        {
            env.StubComponentDirectories(null, (InstallComponent.SDK, layout));
            File.WriteAllText(Path.Combine(root.Path, "sdk", layout, "dotnet.dll"), "");
        }
        File.WriteAllText(Path.Combine(root.Path, DotnetupUtilities.GetDotnetExeName()), "");
        manifest.AddInstallation(root, new Installation
        {
            Component = InstallComponent.SDK, Version = stabilized, ProductVersion = "10.0.300", Subcomponents = ["sdk/10.0.300"]
        });
        manifest.AddInstallation(root, new Installation
        {
            Component = InstallComponent.SDK, Version = release, Subcomponents = [$"sdk/{release}"]
        });
        var releases = new OfflineReleaseManifest();
        var output = new StringWriter();
        var previousConsole = AnsiConsole.Console;
        AnsiConsole.Console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Ansi = AnsiSupport.No, ColorSystem = ColorSystemSupport.NoColors, Interactive = InteractionSupport.No, Out = new AnsiConsoleOutput(output),
        });
        try
        {
            new UpdateWorkflow(new ChannelVersionResolver(releases, new DailyChannelResolver(releases)))
                .Execute(env.ManifestPath, root.Path, InstallComponent.SDK, progressTarget: new NullProgressTarget());
        }
        finally
        {
            AnsiConsole.Console = previousConsole;
        }

        output.ToString().Should().Contain($"already up to date ({stabilized})");
    }

    private sealed class OfflineReleaseManifest : ReleaseManifest
    {
        private readonly ReleaseIndexFixture _fixture = ReleaseIndexFixture.Create();

        public Action? BeforeGetReleases { get; init; }

        public override System.Collections.ObjectModel.ReadOnlyCollection<ProductRelease>? GetReleases(int major, int minor)
        {
            BeforeGetReleases?.Invoke();
            var product = _fixture.Index.Single(p => p.ProductVersion == $"{major}.{minor}");
            return new(_fixture.GetReleases(product).ToList());
        }
    }

    private static InstallSpec RepositorySpec(string path) => new()
    {
        Component = InstallComponent.SDK,
        InstallSource = InstallSource.GlobalJson,
        VersionOrChannel = "10.0.1xx",
        GlobalJsonPath = path
    };
}
