// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Formats.Tar;
using System.Runtime.CompilerServices;
using System.Text.Json;
using FakeItEasy;
using Microsoft.Build.Framework;
using Microsoft.DotNet.Cli.Utils;
using Microsoft.NET.Build.Containers.LocalDaemons;
using Microsoft.NET.Build.Containers.Resources;
using ILogger = Microsoft.Extensions.Logging.ILogger;

namespace Microsoft.NET.Build.Containers.IntegrationTests;

[TestClass]
[ResourceLock(TestSettings.DockerDaemonResource)]
public class EndToEndTests : SdkTest, IDisposable
{
    private TestLoggerFactory? _loggerFactory;
    private TestLoggerFactory LoggerFactory => _loggerFactory ??= new TestLoggerFactory(Log);

    public static string NewImageName([CallerMemberName] string callerMemberName = "")
    {
        var (normalizedName, warning, error) = ContainerHelpers.NormalizeRepository($"{callerMemberName}-{TestSettings.TestRunId}");
        if (error is (var format, var args))
        {
            throw new ArgumentException(string.Format(Strings.ResourceManager.GetString(format)!, args));
        }

        return normalizedName!; // non-null if error is null
    }

    public void Dispose()
    {
        _loggerFactory?.Dispose();
    }

    internal static readonly string _oldFramework = "net9.0";
    // CLI will not let us to target net9.0 anymore but we still need it because images for net10.0 aren't ready yet.
    // so we let it create net10.0 app, then change the target. Since we're building just small sample applications, it works.
    internal static void ChangeTargetFrameworkAfterAppCreation(string path)
    {
        DirectoryInfo d = new DirectoryInfo(path);
        FileInfo[] Files = d.GetFiles("*.csproj"); //Getting .csproj files
        string csprojFilename = Files[0].Name; // There is only one
        string text = File.ReadAllText(Path.Combine(path, csprojFilename));
        text = text.Replace(ToolsetInfo.CurrentTargetFramework, _oldFramework);
        File.WriteAllText(Path.Combine(path, csprojFilename), text);
    }

    [TestMethod]
    [Ignore("https://github.com/dotnet/sdk/issues/49502")]
    public async Task ApiEndToEndWithRegistryPushAndPull()
    {
        ILogger logger = LoggerFactory.CreateLogger(nameof(ApiEndToEndWithRegistryPushAndPull));
        string publishDirectory = BuildLocalApp();

        // Build the image

        Registry registry = new(DockerRegistryManager.LocalRegistry, logger, RegistryMode.Push, TestContext.CancellationToken);

        ImageBuilder imageBuilder = await registry.GetImageManifestAsync(
            DockerRegistryManager.RuntimeBaseImage,
            DockerRegistryManager.Net9ImageTag,
            "linux-x64",
            ToolsetUtils.RidGraphManifestPicker,
            cancellationToken: default).ConfigureAwait(false);

        Assert.IsNotNull(imageBuilder);

        Layer l = Layer.FromDirectory(publishDirectory, "/app", false, imageBuilder.ManifestMediaType);

        imageBuilder.AddLayer(l);

        imageBuilder.SetEntrypointAndCmd(new[] { "/app/MinimalTestApp" }, Array.Empty<string>());

        BuiltImage builtImage = imageBuilder.Build();

        // Push the image back to the local registry
        var sourceReference = new SourceImageReference(registry, DockerRegistryManager.RuntimeBaseImage, DockerRegistryManager.Net9ImageTag, null);
        var destinationReference = new DestinationImageReference(registry, NewImageName(), new[] { "latest", "1.0" });

        await registry.PushAsync(builtImage, sourceReference, destinationReference, cancellationToken: default).ConfigureAwait(false);

        foreach (string tag in destinationReference.Tags)
        {
            // pull it back locally
            ContainerCli.PullCommand(Log, $"{DockerRegistryManager.LocalRegistry}/{NewImageName()}:{tag}")
                .Execute()
                .Should().Pass();

            // Run the image
            ContainerCli.RunCommand(Log, "--rm", "--tty", $"{DockerRegistryManager.LocalRegistry}/{NewImageName()}:{tag}")
                .Execute()
                .Should().Pass();
        }
    }

    [TestMethod]
    [Ignore("https://github.com/dotnet/sdk/issues/49502")]
    public async Task ApiEndToEndWithLocalLoad()
    {
        ILogger logger = LoggerFactory.CreateLogger(nameof(ApiEndToEndWithLocalLoad));
        string publishDirectory = BuildLocalApp(tfm: ToolsetInfo.CurrentTargetFramework);

        // Build the image

        Registry registry = new(DockerRegistryManager.LocalRegistry, logger, RegistryMode.Push, TestContext.CancellationToken);

        ImageBuilder imageBuilder = await registry.GetImageManifestAsync(
            DockerRegistryManager.RuntimeBaseImage,
            DockerRegistryManager.Net9ImageTag,
            "linux-x64",
            ToolsetUtils.RidGraphManifestPicker,
            cancellationToken: default).ConfigureAwait(false);
        Assert.IsNotNull(imageBuilder);

        Layer l = Layer.FromDirectory(publishDirectory, "/app", false, imageBuilder.ManifestMediaType);

        imageBuilder.AddLayer(l);

        imageBuilder.SetEntrypointAndCmd(new[] { "/app/MinimalTestApp" }, Array.Empty<string>());

        BuiltImage builtImage = imageBuilder.Build();

        // Load the image into the local registry
        var sourceReference = new SourceImageReference(registry, DockerRegistryManager.RuntimeBaseImage, DockerRegistryManager.Net9ImageTag, null);
        var destinationReference = new DestinationImageReference(registry, NewImageName(), new[] { "latest", "1.0" });

        await new ContainerRuntime(LoggerFactory).LoadAsync(builtImage, sourceReference, destinationReference, default).ConfigureAwait(false);

        // Run the image
        foreach (string tag in destinationReference.Tags)
        {
            ContainerCli.RunCommand(Log, "--rm", "--tty", $"{NewImageName()}:{tag}")
                .Execute()
                .Should().Pass();
        }
    }

    [TestMethod]
    [WslcAvailableCondition]
    public void EndToEndWithWslcLocalLoad()
    {
        DirectoryInfo newProjectDir = CreateNewProject("console");
        ChangeTargetFrameworkAfterAppCreation(newProjectDir.FullName);

        string imageName = NewImageName();
        string imageTag = "1.0";
        new DotnetCommand(
            Log,
            "publish",
            "/t:PublishContainer",
            "-f", _oldFramework,
            "-r", "linux-x64",
            $"/p:ContainerBaseImage={DockerRegistryManager.FullyQualifiedBaseImageDefault}",
            $"/p:ContainerRepository={imageName}",
            $"/p:ContainerImageTag={imageTag}",
            $"/p:LocalRegistry={KnownLocalRegistryTypes.Wslc}",
            "/p:EnableSdkContainerSupport=true",
            "/bl")
            .WithWorkingDirectory(newProjectDir.FullName)
            .Execute()
            .Should().Pass();

        new RunExeCommand(Log, ContainerRuntime.WslcCommand, "run", "--rm", $"{imageName}:{imageTag}")
            .Execute()
            .Should().Pass()
            .And.HaveStdOut("Hello, World!");

        newProjectDir.Delete(recursive: true);
    }

    [TestMethod]
    [MacOSContainerAvailableCondition]
    public void EndToEndWithMacOSContainerAndDockerManifestLocalLoad()
    {
        DirectoryInfo newProjectDir = CreateNewProject("console");
        ChangeTargetFrameworkAfterAppCreation(newProjectDir.FullName);

        string imageName = NewImageName();
        string imageTag = "1.0";
        new DotnetCommand(
            Log,
            "publish",
            "/t:PublishContainer",
            "-f", _oldFramework,
            "-r", "linux-arm64",
            $"/p:ContainerBaseImage={DockerRegistryManager.FullyQualifiedBaseImageDefault}",
            $"/p:ContainerRepository={imageName}",
            $"/p:ContainerImageTag={imageTag}",
            "/p:ContainerImageFormat=Docker",
            $"/p:LocalRegistry={KnownLocalRegistryTypes.MacOSContainer}",
            "/p:EnableSdkContainerSupport=true",
            "/bl")
            .WithWorkingDirectory(newProjectDir.FullName)
            .Execute()
            .Should().Pass();

        new RunExeCommand(Log, ContainerRuntime.MacOSContainerCommand, "run", "--rm", $"{imageName}:{imageTag}")
            .Execute()
            .Should().Pass()
            .And.HaveStdOut("Hello, World!");

        newProjectDir.Delete(recursive: true);
    }

    [TestMethod]
    [Ignore("https://github.com/dotnet/sdk/issues/49502")]
    public async Task ApiEndToEndWithArchiveWritingAndLoad()
    {
        ILogger logger = LoggerFactory.CreateLogger(nameof(ApiEndToEndWithArchiveWritingAndLoad));
        string publishDirectory = BuildLocalApp(tfm: ToolsetInfo.CurrentTargetFramework);

        // Build the image

        Registry registry = new(DockerRegistryManager.LocalRegistry, logger, RegistryMode.Push, TestContext.CancellationToken);

        ImageBuilder imageBuilder = await registry.GetImageManifestAsync(
            DockerRegistryManager.RuntimeBaseImage,
            DockerRegistryManager.Net9ImageTag,
            "linux-x64",
            ToolsetUtils.RidGraphManifestPicker,
            cancellationToken: default).ConfigureAwait(false);
        Assert.IsNotNull(imageBuilder);

        Layer l = Layer.FromDirectory(publishDirectory, "/app", false, imageBuilder.ManifestMediaType);

        imageBuilder.AddLayer(l);

        imageBuilder.SetEntrypointAndCmd(new[] { "/app/MinimalTestApp" }, Array.Empty<string>());

        BuiltImage builtImage = imageBuilder.Build();

        // Write the image to disk
        var archiveFile = Path.Combine(TestSettings.TestArtifactsDirectory,
            nameof(ApiEndToEndWithArchiveWritingAndLoad), "app.tar.gz");
        var sourceReference = new SourceImageReference(registry, DockerRegistryManager.RuntimeBaseImage, DockerRegistryManager.Net9ImageTag, null);
        var destinationReference = new DestinationImageReference(new ArchiveFileRegistry(archiveFile), NewImageName(), new[] { "latest", "1.0" });

        await destinationReference.LocalRegistry!.LoadAsync(builtImage, sourceReference, destinationReference, default).ConfigureAwait(false);

        Assert.IsTrue(File.Exists(archiveFile), $"File.Exists({archiveFile})");

        // Load the archive
        ContainerCli.LoadCommand(Log, "--input", archiveFile)
            .Execute()
            .Should().Pass();

        // Run the image
        foreach (string tag in destinationReference.Tags)
        {
            ContainerCli.RunCommand(Log, "--rm", "--tty", $"{NewImageName()}:{tag}")
                .Execute()
                .Should().Pass();
        }
    }

    [TestMethod]
    [Ignore("https://github.com/dotnet/sdk/issues/49502")]
    public async Task TarballsHaveCorrectStructure()
    {
        var archiveFile = Path.Combine(TestSettings.TestArtifactsDirectory,
            nameof(TarballsHaveCorrectStructure), "app.tar.gz");

        // 1. Create docker image and write it to a tarball
        (BuiltImage dockerImage, SourceImageReference sourceReference, DestinationImageReference destinationReference) =
            await BuildDockerImageWithArciveDestinationAsync(archiveFile, ["latest"], nameof(TarballsHaveCorrectStructure));

        await destinationReference.LocalRegistry!.LoadAsync(dockerImage, sourceReference, destinationReference, default).ConfigureAwait(false);

        Assert.IsTrue(File.Exists(archiveFile), $"File.Exists({archiveFile})");

        CheckDockerTarballStructure(archiveFile);

        // 2. Convert the docker image to an OCI image and write it to a tarball
        BuiltImage ociImage = ConvertToOciImage(dockerImage);

        await destinationReference.LocalRegistry!.LoadAsync(ociImage, sourceReference, destinationReference, default).ConfigureAwait(false);

        Assert.IsTrue(File.Exists(archiveFile), $"File.Exists({archiveFile})");

        CheckOciTarballStructure(archiveFile);
    }

    private async Task<(BuiltImage image, SourceImageReference sourceReference, DestinationImageReference destinationReference)> BuildDockerImageWithArciveDestinationAsync(string archiveFile, string[] tags, string testName)
    {
        ILogger logger = LoggerFactory.CreateLogger(testName);
        Registry registry = new(DockerRegistryManager.LocalRegistry, logger, RegistryMode.Push, TestContext.CancellationToken);

        ImageBuilder imageBuilder = await registry.GetImageManifestAsync(
            DockerRegistryManager.RuntimeBaseImage,
            DockerRegistryManager.Net8ImageTag,
            "linux-x64",
            ToolsetUtils.RidGraphManifestPicker,
            cancellationToken: default).ConfigureAwait(false);
        Assert.IsNotNull(imageBuilder);

        BuiltImage builtImage = imageBuilder.Build();

        // Write the image to disk
        var sourceReference = new SourceImageReference(registry, DockerRegistryManager.RuntimeBaseImage, DockerRegistryManager.Net7ImageTag, null);
        var destinationReference = new DestinationImageReference(new ArchiveFileRegistry(archiveFile), NewImageName(), tags);

        return (builtImage, sourceReference, destinationReference);
    }

    private BuiltImage ConvertToOciImage(BuiltImage builtImage)
    {
        // Convert the image to an OCI image
        var ociImage = new BuiltImage
        {
            Config = builtImage.Config,
            ImageDigest = builtImage.ImageDigest,
            ImageSha = builtImage.ImageSha,
            Manifest = builtImage.Manifest,
            ManifestDigest = builtImage.ManifestDigest,
            ManifestMediaType = SchemaTypes.OciManifestV1,
            Layers = builtImage.Layers,
            Architecture = builtImage.Architecture,
            OS = builtImage.OS
        };

        return ociImage;
    }

    private void CheckDockerTarballStructure(string tarball)
    {
        var layersCount = 0;
        int configJson = 0;
        int manifestJsonCount = 0;

        using (FileStream fs = new FileStream(tarball, FileMode.Open, FileAccess.Read))
        using (var tarReader = new TarReader(fs))
        {
            var entry = tarReader.GetNextEntry();

            while (entry is not null)
            {
                if (entry.Name == "manifest.json")
                {
                    manifestJsonCount++;
                }
                else if (entry.Name.EndsWith(".json"))
                {
                    configJson++;
                }
                else if (entry.Name.EndsWith("/layer.tar"))
                {
                    layersCount++;
                }
                else
                {
                    Assert.Fail($"Unexpected entry in tarball: {entry.Name}");
                }

                entry = tarReader.GetNextEntry();
            }
        }

        Assert.AreEqual(1, manifestJsonCount);
        Assert.AreEqual(1, configJson);
        Assert.IsGreaterThan(0, layersCount);
    }

    private void CheckOciTarballStructure(string tarball)
    {
        int blobsCount = 0;
        int ociLayoutCount = 0;
        int indexJsonCount = 0;

        using (FileStream fs = new FileStream(tarball, FileMode.Open, FileAccess.Read))
        using (var tarReader = new TarReader(fs))
        {
            var entry = tarReader.GetNextEntry();

            while (entry is not null)
            {
                if (entry.Name == "oci-layout")
                {
                    ociLayoutCount++;
                }
                else if (entry.Name == "index.json")
                {
                    indexJsonCount++;
                }
                else if (entry.Name.StartsWith("blobs/sha256/"))
                {
                    blobsCount++;
                }
                else
                {
                    Assert.Fail($"Unexpected entry in tarball: {entry.Name}");
                }

                entry = tarReader.GetNextEntry();
            }
        }

        Assert.AreEqual(1, ociLayoutCount);
        Assert.AreEqual(1, indexJsonCount);
        Assert.IsGreaterThan(0, blobsCount);
    }

    private string BuildLocalApp([CallerMemberName] string testName = "TestName", string tfm = ToolsetInfo.CurrentTargetFramework, string rid = "linux-x64")
    {
        string workingDirectory = Path.Combine(TestSettings.TestArtifactsDirectory, testName);

        DirectoryInfo d = new(Path.Combine(workingDirectory, "MinimalTestApp"));
        if (d.Exists)
        {
            d.Delete(recursive: true);
        }
        Directory.CreateDirectory(workingDirectory);

        new DotnetNewCommand(Log, "console", "-f", tfm, "-o", "MinimalTestApp")
            .WithVirtualHive()
            .WithWorkingDirectory(workingDirectory)
            .Execute()
            .Should().Pass();

        ChangeTargetFrameworkAfterAppCreation(Path.Combine(TestSettings.TestArtifactsDirectory, testName, "MinimalTestApp"));


        var publishCommand =
            new DotnetCommand(Log, "publish", "-bl", "MinimalTestApp", "-r", rid, "-f", _oldFramework, "-c", "Debug")
                .WithWorkingDirectory(workingDirectory);

        publishCommand.Execute()
            .Should().Pass();

        string publishDirectory = Path.Join(workingDirectory, "MinimalTestApp", "bin", "Debug", _oldFramework, rid, "publish");
        return publishDirectory;
    }

    [TestMethod]
    [Ignore("https://github.com/dotnet/sdk/issues/49502")]
    public async Task EndToEnd_MultiProjectSolution()
    {
        ILogger logger = LoggerFactory.CreateLogger(nameof(EndToEnd_MultiProjectSolution));
        DirectoryInfo newSolutionDir = new(Path.Combine(TestSettings.TestArtifactsDirectory, nameof(EndToEnd_MultiProjectSolution)));

        if (newSolutionDir.Exists)
        {
            newSolutionDir.Delete(recursive: true);
        }

        newSolutionDir.Create();

        // Create solution with projects
        new DotnetNewCommand(Log, "sln", "-n", nameof(EndToEnd_MultiProjectSolution))
            .WithVirtualHive()
            .WithWorkingDirectory(newSolutionDir.FullName)
            .Execute()
            .Should().Pass();

        new DotnetNewCommand(Log, "console", "-n", "ConsoleApp")
            .WithVirtualHive()
            .WithWorkingDirectory(newSolutionDir.FullName)
            .Execute()
            .Should().Pass();

        new DotnetCommand(Log, "sln", "add", Path.Combine("ConsoleApp", "ConsoleApp.csproj"))
            .WithWorkingDirectory(newSolutionDir.FullName)
            .Execute()
            .Should().Pass();

        new DotnetNewCommand(Log, "web", "-n", "WebApp")
            .WithVirtualHive()
            .WithWorkingDirectory(newSolutionDir.FullName)
            .Execute()
            .Should().Pass();

        new DotnetCommand(Log, "sln", "add", Path.Combine("WebApp", "WebApp.csproj"))
            .WithWorkingDirectory(newSolutionDir.FullName)
            .Execute()
            .Should().Pass();

        // set TFM for the console app
        using (FileStream stream = File.Open(Path.Join(newSolutionDir.FullName, "ConsoleApp", "ConsoleApp.csproj"), FileMode.Open, FileAccess.ReadWrite))
        {
            XDocument document = await XDocument.LoadAsync(stream, LoadOptions.None, CancellationToken.None);
            document
                .Descendants()
                .First(e => e.Name.LocalName == "TargetFramework")
                .Value = _oldFramework;

            stream.SetLength(0);
            await document.SaveAsync(stream, SaveOptions.None, CancellationToken.None);
        }

        // Set TFM for WebApp
        using (FileStream stream = File.Open(Path.Join(newSolutionDir.FullName, "WebApp", "WebApp.csproj"), FileMode.Open, FileAccess.ReadWrite))
        {
            XDocument document = await XDocument.LoadAsync(stream, LoadOptions.None, CancellationToken.None);
            document
                .Descendants()
                .First(e => e.Name.LocalName == "TargetFramework")
                .Value = _oldFramework;

            stream.SetLength(0);
            await document.SaveAsync(stream, SaveOptions.None, CancellationToken.None);
        }

        // Publish
        CommandResult commandResult = new DotnetCommand(Log, "publish", "/t:PublishContainer")
            .WithWorkingDirectory(newSolutionDir.FullName)
            .Execute();

        commandResult.Should().Pass();
        commandResult.Should().HaveStdOutContaining("Pushed image 'webapp:latest'");
        commandResult.Should().HaveStdOutContaining("Pushed image 'consoleapp:latest'");
    }

    /// <summary>
    /// Tests that a multi-project solution with a library that targets multiple frameworks can be published.
    /// This is interesting because before https://github.com/dotnet/sdk/pull/47693 the container targets
    /// wouldn't be loaded for multi-TFM project evaluations, so any calls to the PublishContainer target
    /// for libraries (which may be multi-targeted even when referenced from a single-target published app project) would fail.
    /// It's safe to load the target for libraries in a multi-targeted context because libraries don't have EnableSdkContainerSupport
    /// enabled by default, so the target will be skipped.
    /// </summary>
    [TestMethod]
    [Ignore("https://github.com/dotnet/sdk/issues/49502")]
    public async Task EndToEnd_MultiProjectSolution_with_multitargeted_library()
    {
        ILogger logger = LoggerFactory.CreateLogger(nameof(EndToEnd_MultiProjectSolution_with_multitargeted_library));
        DirectoryInfo newSolutionDir = new(Path.Combine(TestSettings.TestArtifactsDirectory, nameof(EndToEnd_MultiProjectSolution_with_multitargeted_library)));

        if (newSolutionDir.Exists)
        {
            newSolutionDir.Delete(recursive: true);
        }

        newSolutionDir.Create();

        // Create solution with projects
        new DotnetNewCommand(Log, "sln", "-n", nameof(EndToEnd_MultiProjectSolution_with_multitargeted_library))
            .WithVirtualHive()
            .WithWorkingDirectory(newSolutionDir.FullName)
            .Execute()
            .Should().Pass();

        new DotnetNewCommand(Log, "web", "-n", "WebApp")
            .WithVirtualHive()
            .WithWorkingDirectory(newSolutionDir.FullName)
            .Execute()
            .Should().Pass();

        new DotnetCommand(Log, "sln", "add", Path.Combine("WebApp", "WebApp.csproj"))
            .WithWorkingDirectory(newSolutionDir.FullName)
            .Execute()
            .Should().Pass();

        new DotnetNewCommand(Log, "classlib", "-n", "Library")
            .WithVirtualHive()
            .WithWorkingDirectory(newSolutionDir.FullName)
            .Execute()
            .Should().Pass();

        new DotnetCommand(Log, "sln", "add", Path.Combine("Library", "Library.csproj"))
            .WithWorkingDirectory(newSolutionDir.FullName)
            .Execute()
            .Should().Pass();

        // Set TFMs for Library - use current toolset + NS2.0 for compatibility
        // also set IsPublishable to false
        using (FileStream stream = File.Open(Path.Join(newSolutionDir.FullName, "Library", "Library.csproj"), FileMode.Open, FileAccess.ReadWrite))
        {
            XDocument document = await XDocument.LoadAsync(stream, LoadOptions.None, CancellationToken.None);
            var tfmNode =
                document
                .Descendants()
                .First(e => e.Name.LocalName == "TargetFramework");
            var propertyGroupNode = tfmNode.Parent!;
            tfmNode.Remove();
            propertyGroupNode.Add(new XElement("TargetFrameworks", $"{ToolsetInfo.CurrentTargetFramework};netstandard2.0"));
            propertyGroupNode.Add(new XElement("IsPublishable", "false"));
            stream.SetLength(0);
            await document.SaveAsync(stream, SaveOptions.None, CancellationToken.None);
        }

        // Publish
        CommandResult commandResult = new DotnetCommand(Log, "publish", "/t:PublishContainer")
            .WithWorkingDirectory(newSolutionDir.FullName)
            .Execute();

        commandResult.Should().Pass();
        commandResult.Should().HaveStdOutContaining("Pushed image 'webapp:latest'");
    }

    [TestMethod]
    [Ignore("https://github.com/dotnet/sdk/issues/49502")]
    [DataRow("webapi", false)]
    [DataRow("webapi", true)]
    [DataRow("worker", false)]
    [DataRow("worker", true)]
    [DataRow("console", true)]
    [DataRow("console", false)]
    public async Task EndToEnd_NoAPI_ProjectType(string projectType, bool addPackageReference)
    {
        DirectoryInfo newProjectDir = new(Path.Combine(TestSettings.TestArtifactsDirectory, $"CreateNewImageTest_{projectType}_{addPackageReference}"));
        DirectoryInfo privateNuGetAssets = new(Path.Combine(TestSettings.TestArtifactsDirectory, "ContainerNuGet"));

        if (newProjectDir.Exists)
        {
            newProjectDir.Delete(recursive: true);
        }

        if (privateNuGetAssets.Exists)
        {
            privateNuGetAssets.Delete(recursive: true);
        }

        newProjectDir.Create();
        privateNuGetAssets.Create();
        new DotnetNewCommand(Log, projectType, "-f", ToolsetInfo.CurrentTargetFramework)
            .WithVirtualHive()
            .WithWorkingDirectory(newProjectDir.FullName)
            // do not pollute the primary/global NuGet package store with the private package(s)
            .WithEnvironmentVariable("NUGET_PACKAGES", privateNuGetAssets.FullName)
            .Execute()
            .Should().Pass();

        if (addPackageReference)
        {
            File.Copy(Path.Combine(SdkTestContext.Current.TestExecutionDirectory, "NuGet.config"), Path.Combine(newProjectDir.FullName, "NuGet.config"));

            (string? packagePath, string? packageVersion) = ToolsetUtils.GetContainersPackagePath();

            new DotnetCommand(Log, "nuget", "add", "source", Path.GetDirectoryName(packagePath) ?? string.Empty, "--name", "local-temp")
                .WithEnvironmentVariable("NUGET_PACKAGES", privateNuGetAssets.FullName)
                .WithWorkingDirectory(newProjectDir.FullName)
                .Execute()
                .Should().Pass();

            // Add package to the project
            new DotnetCommand(Log, "add", "package", "Microsoft.NET.Build.Containers", "-f", ToolsetInfo.CurrentTargetFramework, "-v", packageVersion ?? string.Empty)
                .WithEnvironmentVariable("NUGET_PACKAGES", privateNuGetAssets.FullName)
                .WithWorkingDirectory(newProjectDir.FullName)
                .Execute()
                .Should().Pass();
        }
        else
        {
            string projectPath = Path.Combine(newProjectDir.FullName, newProjectDir.Name + ".csproj");

            var project = XDocument.Load(projectPath);
            var ns = project.Root?.Name.Namespace ?? throw new InvalidOperationException("Project file is empty");

            project.Save(projectPath);
        }

        string imageName = NewImageName();
        string imageTag = $"1.0-{projectType}-{addPackageReference}";

        // Build & publish the project
        CommandResult commandResult = new DotnetCommand(
            Log,
            "publish",
            "/t:PublishContainer",
            "/p:RuntimeIdentifier=linux-x64",
            $"/p:ContainerBaseImage={DockerRegistryManager.FullyQualifiedBaseImageAspNet}",
            $"/p:ContainerRegistry={DockerRegistryManager.LocalRegistry}",
            $"/p:ContainerRepository={imageName}",
            $"/p:ContainerImageTag={imageTag}",
            "/p:UseRazorSourceGenerator=false")
            .WithEnvironmentVariable("NUGET_PACKAGES", privateNuGetAssets.FullName)
            .WithWorkingDirectory(newProjectDir.FullName)
            .Execute();

        commandResult.Should().Pass();

        if (addPackageReference)
        {
            commandResult.Should().HaveStdOutContaining("warning CONTAINER005: The Microsoft.NET.Build.Containers NuGet package is explicitly referenced but the current SDK can natively publish the project as a container. Consider removing the package reference to Microsoft.NET.Build.Containers because it is no longer needed.");
        }
        else
        {
            commandResult.Should().NotHaveStdOutContaining("warning");
        }

        ContainerCli.PullCommand(Log, $"{DockerRegistryManager.LocalRegistry}/{imageName}:{imageTag}")
            .Execute()
            .Should().Pass();

        var containerName = $"test-container-1-{projectType}-{addPackageReference}-{TestSettings.TestRunId}";
        CommandResult processResult = ContainerCli.RunCommand(
            Log,
            [
                "--rm",
                "--name",
                containerName,
                "-P",
                ..projectType != "console" ? ["--detach"] : new string[]{},
                $"{DockerRegistryManager.LocalRegistry}/{imageName}:{imageTag}"
            ])
        .Execute();
        processResult.Should().Pass();
        Assert.IsNotNull(processResult.StdOut);
        string appContainerId = processResult.StdOut.Trim();
        bool everSucceeded = false;
        if (projectType == "webapi")
        {
            var portCommand =
            ContainerCli.PortCommand(Log, containerName, 8080)
                .Execute();
            portCommand.Should().Pass();
            var port = portCommand.StdOut?.Trim().Split("\n")[0]; // only take the first port, which should be 0.0.0.0:PORT. the second line will be an ip6 port, if any.
            Log.WriteLine($"Discovered port was '{port}'");
            var tempUri = new Uri($"http://{port}", UriKind.Absolute);
            var appUri = new UriBuilder(tempUri)
            {
                Host = "localhost"
            }.Uri;
            HttpClient client = new();
            client.BaseAddress = appUri;
            // Give the server a moment to catch up, but no more than necessary.
            for (int retry = 0; retry < 10; retry++)
            {
                try
                {
                    var response = await client.GetAsync($"weatherforecast", TestContext.CancellationToken).ConfigureAwait(false);

                    if (response.IsSuccessStatusCode)
                    {
                        everSucceeded = true;
                        break;
                    }
                }
                catch { }

                await Task.Delay(TimeSpan.FromSeconds(1), TestContext.CancellationToken).ConfigureAwait(false);
            }
            ContainerCli.LogsCommand(Log, appContainerId)
            .Execute()
            .Should().Pass();
            Assert.IsTrue(everSucceeded, $"{appUri}weatherforecast never responded.");

            ContainerCli.StopCommand(Log, appContainerId)
            .Execute()
            .Should().Pass();
        }
        else if (projectType == "worker")
        {
            // the worker template needs a second to start up and emit the logs we are looking for
            await Task.Delay(TimeSpan.FromSeconds(5), TestContext.CancellationToken).ConfigureAwait(false);
            ContainerCli.LogsCommand(Log, appContainerId)
                .Execute()
                .Should().Pass()
                .And.HaveStdOutContaining("Worker running at");

            ContainerCli.StopCommand(Log, appContainerId)
            .Execute()
            .Should().Pass();

        }
        else if (projectType == "console")
        {
            processResult.Should().Pass().And.HaveStdOutContaining("Hello, World!");
        }

        newProjectDir.Delete(true);
        privateNuGetAssets.Delete(true);
    }

    [TestMethod]
    [Ignore("https://github.com/dotnet/sdk/issues/49502")]
    [DataRow(DockerRegistryManager.FullyQualifiedBaseImageAspNet)]
    [DataRow(DockerRegistryManager.FullyQualifiedBaseImageAspNetDigest)]
    public void EndToEnd_NoAPI_Console(string baseImage)
    {
        DirectoryInfo newProjectDir = new(Path.Combine(TestSettings.TestArtifactsDirectory, "CreateNewImageTest"));
        DirectoryInfo privateNuGetAssets = new(Path.Combine(TestSettings.TestArtifactsDirectory, "ContainerNuGet"));

        if (newProjectDir.Exists)
        {
            newProjectDir.Delete(recursive: true);
        }

        if (privateNuGetAssets.Exists)
        {
            privateNuGetAssets.Delete(recursive: true);
        }

        newProjectDir.Create();
        privateNuGetAssets.Create();

        new DotnetNewCommand(Log, "console", "-f", ToolsetInfo.CurrentTargetFramework)
            .WithVirtualHive()
            .WithWorkingDirectory(newProjectDir.FullName)
            // do not pollute the primary/global NuGet package store with the private package(s)
            .WithEnvironmentVariable("NUGET_PACKAGES", privateNuGetAssets.FullName)
            .Execute()
            .Should().Pass();
        ChangeTargetFrameworkAfterAppCreation(newProjectDir.FullName);

        File.Copy(Path.Combine(SdkTestContext.Current.TestExecutionDirectory, "NuGet.config"), Path.Combine(newProjectDir.FullName, "NuGet.config"));

        (string? packagePath, string? packageVersion) = ToolsetUtils.GetContainersPackagePath();

        new DotnetCommand(Log, "nuget", "add", "source", Path.GetDirectoryName(packagePath) ?? string.Empty, "--name", "local-temp")
            .WithEnvironmentVariable("NUGET_PACKAGES", privateNuGetAssets.FullName)
            .WithWorkingDirectory(newProjectDir.FullName)
            .Execute()
            .Should().Pass();

        // Add package to the project
        new DotnetCommand(Log, "add", "package", "Microsoft.NET.Build.Containers", "-f", _oldFramework, "-v", packageVersion ?? string.Empty)
            .WithEnvironmentVariable("NUGET_PACKAGES", privateNuGetAssets.FullName)
            .WithWorkingDirectory(newProjectDir.FullName)
            .Execute()
            .Should().Pass();

        string imageName = NewImageName();
        string imageTag = "1.0";

        // Build & publish the project
        new DotnetCommand(
            Log,
            "publish",
            "/t:PublishContainer",
            "/p:runtimeidentifier=linux-x64",
            $"/p:ContainerBaseImage={baseImage}",
            $"/p:ContainerRegistry={DockerRegistryManager.LocalRegistry}",
            $"/p:ContainerRepository={imageName}",
            $"/p:ContainerImageTag={imageTag}")
            .WithEnvironmentVariable("NUGET_PACKAGES", privateNuGetAssets.FullName)
            .WithWorkingDirectory(newProjectDir.FullName)
            .Execute()
            .Should().Pass();

        ContainerCli.PullCommand(Log, $"{DockerRegistryManager.LocalRegistry}/{imageName}:{imageTag}")
            .Execute()
            .Should().Pass();

        var containerName = $"test-container-2-{TestSettings.TestRunId}";
        CommandResult processResult = ContainerCli.RunCommand(
            Log,
            "--rm",
            "--name",
            containerName,
            $"{DockerRegistryManager.LocalRegistry}/{imageName}:{imageTag}")
        .Execute();
        processResult.Should().Pass().And.HaveStdOut("Hello, World!");

        newProjectDir.Delete(true);
        privateNuGetAssets.Delete(true);
    }

    [TestMethod]
    [Ignore("https://github.com/dotnet/sdk/issues/49502")]
    public void EndToEnd_SingleArch_NoRid()
    {
        // Create a new console project
        DirectoryInfo newProjectDir = CreateNewProject("console", _oldFramework);

        string imageName = NewImageName();
        string imageTag = "1.0";

        // Run PublishContainer for multi-arch
        CommandResult commandResult = new DotnetCommand(
            Log,
            "publish",
            "/t:PublishContainer",
            $"/p:ContainerBaseImage={DockerRegistryManager.FullyQualifiedBaseImageAspNet}",
            $"/p:ContainerRepository={imageName}",
            $"/p:ContainerImageTag={imageTag}")
            .WithWorkingDirectory(newProjectDir.FullName)
            .Execute();
        commandResult.Should().Pass();

        // Check that the containers can be run
        CommandResult processResultX64 = ContainerCli.RunCommand(
            Log,
            "--rm",
            "--name",
            $"test-container-singlearch-norid-{TestSettings.TestRunId}",
            $"{imageName}:{imageTag}")
        .Execute();
        processResultX64.Should().Pass().And.HaveStdOut("Hello, World!");
    }

    [TestMethod]
    [DynamicData(nameof(AvailableMultiArchLocalRegistryData))]
    public void EndToEndMultiArch_LocalRegistry(string imageName, string localRegistry)
    {
        string tag = "1.0";
        string image = $"{imageName}:{tag}";
        string command = localRegistry switch
        {
            KnownLocalRegistryTypes.Docker => ContainerRuntime.DockerCommand,
            KnownLocalRegistryTypes.Podman => ContainerRuntime.PodmanCommand,
            KnownLocalRegistryTypes.Wslc => ContainerRuntime.WslcCommand,
            KnownLocalRegistryTypes.MacOSContainer => ContainerRuntime.MacOSContainerCommand,
            _ => throw new ArgumentOutOfRangeException(nameof(localRegistry))
        };

        // Create a new console project
        DirectoryInfo newProjectDir = CreateNewProject("console");
        ChangeTargetFrameworkAfterAppCreation(newProjectDir.FullName);

        // Run PublishContainer for multi-arch
        CommandResult commandResult = new DotnetCommand(
            Log,
            "publish",
            "/t:PublishContainer",
            "-f", _oldFramework,
            "/p:RuntimeIdentifiers=\"linux-x64;linux-arm64\"",
            $"/p:ContainerBaseImage={DockerRegistryManager.FullyQualifiedBaseImageAspNet}",
            $"/p:ContainerRepository={imageName}",
            $"/p:ContainerImageTag={tag}",
            $"/p:LocalRegistry={localRegistry}")
            .WithWorkingDirectory(newProjectDir.FullName)
            .Execute();

        // Check that the app was published for each RID, one image was created locally
        commandResult.Should().Pass()
            .And.HaveStdOutContaining(GetPublishArtifactsPath(newProjectDir.FullName, _oldFramework, "linux-x64"))
            .And.HaveStdOutContaining(GetPublishArtifactsPath(newProjectDir.FullName, _oldFramework, "linux-arm64"))
            .And.HaveStdOutContaining($"Building image '{imageName}' for runtime identifier 'linux-x64'")
            .And.HaveStdOutContaining($"Building image '{imageName}' for runtime identifier 'linux-arm64'")
            .And.HaveStdOutContaining($"Pushed image '{image}' to local registry");

        // Check that the containers can be run
        List<string> x64Arguments =
        [
            "run",
            "--rm",
            "--platform",
            "linux/amd64"
        ];
        if (localRegistry == KnownLocalRegistryTypes.MacOSContainer)
        {
            x64Arguments.Add("--rosetta");
        }
        x64Arguments.AddRange(
        [
            "--name",
            $"test-container-{imageName.Replace('/', '-')}-x64",
            image
        ]);

        CommandResult processResultX64 = new RunExeCommand(Log, command, [.. x64Arguments]).Execute();
        processResultX64.Should().Pass().And.HaveStdOut("Hello, World!");

        CommandResult processResultArm64 = new RunExeCommand(
            Log,
            command,
            "run",
            "--rm",
            "--platform",
            "linux/arm64",
            "--name",
            $"test-container-{imageName.Replace('/', '-')}-arm64",
            image)
        .Execute();
        processResultArm64.Should().Pass().And.HaveStdOut("Hello, World!");

        // Cleanup
        newProjectDir.Delete(true);
    }

    [TestMethod]
    [DynamicData(nameof(AvailableMultiArchLocalRegistryData))]
    public void EndToEndMultiArch_LocalRegistry_DualPublish(string imageName, string localRegistry)
    {
        string tag = "1.0";
        string image = $"{imageName}:{tag}";

        // Create a new console project
        DirectoryInfo newProjectDir = CreateNewProject("console");
        ChangeTargetFrameworkAfterAppCreation(newProjectDir.FullName);

        string[] publishArgs =
        [
            "publish",
            "/t:PublishContainer",
            "-f", _oldFramework,
            "/p:RuntimeIdentifiers=\"linux-x64;linux-arm64\"",
            $"/p:ContainerBaseImage={DockerRegistryManager.FullyQualifiedBaseImageAspNet}",
            $"/p:ContainerRepository={imageName}",
            $"/p:ContainerImageTag={tag}",
            $"/p:LocalRegistry={localRegistry}"
        ];

        // First publish
        CommandResult firstResult = new DotnetCommand(Log, publishArgs)
            .WithWorkingDirectory(newProjectDir.FullName)
            .Execute();

        firstResult.Should().Pass()
            .And.HaveStdOutContaining($"Pushed image '{image}' to local registry");

        // Second publish to the same image name should also succeed
        CommandResult secondResult = new DotnetCommand(Log, publishArgs)
            .WithWorkingDirectory(newProjectDir.FullName)
            .Execute();

        secondResult.Should().Pass()
            .And.HaveStdOutContaining($"Pushed image '{image}' to local registry");

        // Cleanup
        newProjectDir.Delete(true);
    }

    [TestMethod]
    [WslcAvailableCondition]
    public void EndToEndMultiArch_WslcIsRejected()
    {
        DirectoryInfo newProjectDir = CreateNewProject("console");
        ChangeTargetFrameworkAfterAppCreation(newProjectDir.FullName);

        CommandResult commandResult = new DotnetCommand(
            Log,
            "publish",
            "/t:PublishContainer",
            "-f", _oldFramework,
            "/p:RuntimeIdentifiers=\"linux-x64;linux-arm64\"",
            $"/p:ContainerBaseImage={DockerRegistryManager.FullyQualifiedBaseImageAspNet}",
            $"/p:ContainerRepository={NewImageName()}",
            "/p:ContainerImageTag=1.0",
            $"/p:LocalRegistry={KnownLocalRegistryTypes.Wslc}",
            "/bl")
            .WithWorkingDirectory(newProjectDir.FullName)
            .Execute();

        commandResult.Should().Fail().And.HaveStdOutContaining(Strings.ImageLoadFailed_WslcMultiArchUnsupported);

        newProjectDir.Delete(true);
    }

    public static IEnumerable<TestDataRow<(string ImageName, string LocalRegistry)>> AvailableMultiArchLocalRegistryData()
    {
        string[] imageNames =
        [
            $"endtoendmultiarch-localregistry-{TestSettings.TestRunId}",
            $"myteam/endtoendmultiarch-localregistry-{TestSettings.TestRunId}"
        ];

        string[] localRegistries = [.. MultiArchLocalRegistryTestData.AvailableRuntimes()];
        if (localRegistries.Length == 0)
        {
            yield return new((string.Empty, string.Empty))
            {
                IgnoreMessage = "No multi-architecture local container runtime is available."
            };

            yield break;
        }

        foreach (string localRegistry in localRegistries)
        {
            foreach (string imageName in imageNames)
            {
                yield return new((imageName, localRegistry));
            }
        }
    }

    [TestMethod]
    [Ignore("https://github.com/dotnet/sdk/issues/49502")]
    public void MultiArchStillAllowsSingleRID()
    {
        string imageName = NewImageName();
        string imageTag = "1.0";
        string qualifiedImageName = $"{imageName}:{imageTag}";

        // Create a new console project
        DirectoryInfo newProjectDir = CreateNewProject("console", _oldFramework);

        // Run PublishContainer for multi-arch-capable, but single-arch actual
        CommandResult commandResult = new DotnetCommand(
            Log,
            "publish",
            "/t:PublishContainer",
            // make it so the app is _able_ to target both linux TFMs
            "/p:RuntimeIdentifiers=\"linux-x64;linux-arm64\"",
            // and that it opts into to multi-targeting containers for both of those linux TFMs
            "/p:ContainerRuntimeIdentifiers=\"linux-x64;linux-arm64\"",
            // but then only actually publishes for one of them
            "/p:ContainerRuntimeIdentifier=linux-x64",
            $"/p:ContainerBaseImage={DockerRegistryManager.FullyQualifiedBaseImageAspNet}",
            $"/p:ContainerRepository={imageName}",
            $"/p:ContainerImageTag={imageTag}",
            "/bl")
            .WithWorkingDirectory(newProjectDir.FullName)
            .Execute();

        // Check that the app was published for each RID,
        // images were created locally for each RID
        // and image index was NOT created
        commandResult.Should().Pass()
            // no rid-specific path because we didn't pass RuntimeIdentifier
            .And.NotHaveStdOutContaining(GetPublishArtifactsPath(newProjectDir.FullName, _oldFramework, "linux-x64"))
            .And.HaveStdOutContaining($"Pushed image '{qualifiedImageName}' to local registry")
            .And.NotHaveStdOutContaining("Pushed image index");

        // Check that the containers can be run
        CommandResult processResultX64 = ContainerCli.RunCommand(
            Log,
            "--rm",
            "--name",
            $"test-container-{imageName}",
            qualifiedImageName)
        .Execute();
        processResultX64.Should().Pass().And.HaveStdOut("Hello, World!");

        // Cleanup
        newProjectDir.Delete(true);
    }

    [TestMethod]
    [Ignore("https://github.com/dotnet/sdk/issues/49502")]
    public void MultiArchStillAllowsSingleRIDUsingJustRIDProperties()
    {
        string imageName = NewImageName();
        string imageTag = "1.0";
        string qualifiedImageName = $"{imageName}:{imageTag}";

        // Create a new console project
        DirectoryInfo newProjectDir = CreateNewProject("console", _oldFramework);

        // Run PublishContainer for multi-arch-capable, but single-arch actual
        CommandResult commandResult = new DotnetCommand(
            Log,
            "publish",
            "/t:PublishContainer",
            // make it so the app is _able_ to target both linux TFMs
            "/p:RuntimeIdentifiers=\"linux-x64;linux-arm64\"",
            // but then only actually publishes for one of them
            "-r", "linux-x64",
            $"/p:ContainerBaseImage={DockerRegistryManager.FullyQualifiedBaseImageAspNet}",
            $"/p:ContainerRepository={imageName}",
            $"/p:ContainerImageTag={imageTag}",
            "/bl")
            .WithWorkingDirectory(newProjectDir.FullName)
            .Execute();

        // Check that the app was published for each RID,
        // images were created locally for each RID
        // and image index was NOT created
        commandResult.Should().Pass()
            .And.HaveStdOutContaining(GetPublishArtifactsPath(newProjectDir.FullName, _oldFramework, "linux-x64", configuration: "Release"))
            .And.NotHaveStdOutContaining(GetPublishArtifactsPath(newProjectDir.FullName, _oldFramework, "linux-arm64", configuration: "Release"))
            .And.HaveStdOutContaining($"Pushed image '{qualifiedImageName}' to local registry")
            .And.NotHaveStdOutContaining("Pushed image index");

        // Check that the containers can be run
        CommandResult processResultX64 = ContainerCli.RunCommand(
            Log,
            "--rm",
            "--name",
            $"test-container-{imageName}-x64",
            qualifiedImageName)
        .Execute();
        processResultX64.Should().Pass().And.HaveStdOut("Hello, World!");

        // Cleanup
        newProjectDir.Delete(true);
    }

    [TestMethod]
    public void ArchivePublishingUsesIncrementalCacheWhenEligible()
    {
        DirectoryInfo newProjectDir = CreateNewProject("console");
        ChangeTargetFrameworkAfterAppCreation(newProjectDir.FullName);
        string archivePath = Path.Combine(TestSettings.TestArtifactsDirectory, $"{nameof(ArchivePublishingUsesIncrementalCacheWhenEligible)}.tar.gz");
        string imageName = NewImageName();
        string cacheDirectory = Path.Combine(newProjectDir.FullName, "obj", "Debug", _oldFramework);
        string linuxX64CachePath = Path.Combine(cacheDirectory, "linux-x64", "container", "publish.cache.json");
        string linuxArm64CachePath = Path.Combine(cacheDirectory, "linux-arm64", "container", "publish.cache.json");
        DateTime sentinelTime = DateTime.UnixEpoch;
        int binlogNumber = 0;

        CommandResult Publish(bool multiRid = false, bool disableIncrementalCache = false)
        {
            List<string> arguments =
            [
                "publish",
                "/t:PublishContainer",
                "-f", _oldFramework,
                "-c", "Debug",
                $"/p:ContainerBaseImage={DockerRegistryManager.FullyQualifiedBaseImageDefault}",
                $"/p:ContainerRepository={imageName}",
                "/p:ContainerImageTag=latest",
                $"/p:ContainerArchiveOutputPath={archivePath}",
                "/p:EnableSdkContainerSupport=true",
                $"/bl:archive-publish-{++binlogNumber}.binlog"
            ];

            if (multiRid)
            {
                arguments.Add("/p:RuntimeIdentifiers=\"linux-x64;linux-arm64\"");
            }
            else
            {
                arguments.AddRange(["-r", "linux-x64", "--no-self-contained"]);
            }

            if (disableIncrementalCache)
            {
                arguments.Add("/p:ContainerArchiveNoIncremental=true");
            }

            return new DotnetCommand(Log, arguments.ToArray())
                .WithWorkingDirectory(newProjectDir.FullName)
                .Execute();
        }

        try
        {
            Publish().Should().Pass();
            Assert.IsTrue(File.Exists(archivePath));
            Assert.IsTrue(File.Exists(linuxX64CachePath));

            File.SetLastWriteTimeUtc(archivePath, sentinelTime);
            Publish().Should().Pass();
            Assert.AreEqual(sentinelTime, File.GetLastWriteTimeUtc(archivePath), "The second eligible publish should reuse the archive.");

            File.SetLastWriteTimeUtc(archivePath, sentinelTime);
            Publish(disableIncrementalCache: true).Should().Pass();
            Assert.AreNotEqual(sentinelTime, File.GetLastWriteTimeUtc(archivePath), "The opt-out should rebuild and replace the archive.");

            File.Delete(linuxX64CachePath);
            Publish(multiRid: true).Should().Pass();
            Assert.IsFalse(File.Exists(linuxX64CachePath), "Multi-RID inner builds must not write an incremental cache.");
            Assert.IsFalse(File.Exists(linuxArm64CachePath), "Multi-RID inner builds must not write an incremental cache.");
        }
        finally
        {
            newProjectDir.Delete(recursive: true);
        }
    }

    private DirectoryInfo CreateNewProject(string template, string tfm = ToolsetInfo.CurrentTargetFramework, [CallerMemberName] string callerMemberName = "")
    {
        DirectoryInfo newProjectDir = new DirectoryInfo(Path.Combine(TestSettings.TestArtifactsDirectory, callerMemberName));

        if (newProjectDir.Exists)
        {
            newProjectDir.Delete(recursive: true);
        }

        newProjectDir.Create();

        new DotnetNewCommand(Log, template, "-f", tfm)
            .WithVirtualHive()
            .WithWorkingDirectory(newProjectDir.FullName)
            .Execute()
            .Should().Pass();

        return newProjectDir;
    }

    private string GetPublishArtifactsPath(string projectDir, string tfm, string rid, string configuration = "Debug")
        => Path.Combine(projectDir, "bin", configuration, tfm, rid, "publish");

    /**
    [DataRow("endtoendmultiarch-archivepublishing")]
    [DataRow("myteam/endtoendmultiarch-archivepublishing")]
    [TestMethod]
    [Ignore("https://github.com/dotnet/sdk/issues/49502")]
    public void EndToEndMultiArch_ArchivePublishing(string imageName)
    {
        string tag = "1.0";
        string image = $"{imageName}:{tag}";
        string archiveOutput = TestSettings.TestArtifactsDirectory;
        string imageTarball = Path.Combine(archiveOutput, $"{imageName}.tar.gz");

        // Create a new console project
        DirectoryInfo newProjectDir = CreateNewProject("console", _oldFramework);

        // Run PublishContainer for multi-arch with ContainerArchiveOutputPath
        CommandResult commandResult = new DotnetCommand(
            Log,
            "build",
            "/t:PublishContainer",
            "/p:RuntimeIdentifiers=\"linux-x64;linux-arm64\"",
            $"/p:ContainerArchiveOutputPath={archiveOutput}",
            $"/p:ContainerBaseImage={DockerRegistryManager.FullyQualifiedBaseImageAspNet}",
            $"/p:ContainerRepository={imageName}",
            $"/p:ContainerImageTag={tag}")
            .WithWorkingDirectory(newProjectDir.FullName)
            .Execute();

        // Check that the app was published for each RID, one image was created in local archive
        commandResult.Should().Pass()
            .And.HaveStdOutContaining(GetPublishArtifactsPath(newProjectDir.FullName, _oldFramework, "linux-x64"))
            .And.HaveStdOutContaining(GetPublishArtifactsPath(newProjectDir.FullName, _oldFramework, "linux-arm64"))
            .And.HaveStdOutContaining($"Building image '{imageName}' for runtime identifier 'linux-x64'")
            .And.HaveStdOutContaining($"Building image '{imageName}' for runtime identifier 'linux-arm64'")
            .And.HaveStdOutContaining($"Pushed image '{image}' to local archive at '{imageTarball}'");

        // Check that tarball were created
        File.Exists(imageTarball).Should().BeTrue();

        // Load the multi-arch image from the tarball
        ContainerCli.LoadCommand(Log, "--input", imageTarball)
           .Execute()
           .Should().Pass();

        // Check that the containers can be run
        CommandResult processResultX64 = ContainerCli.RunCommand(
            Log,
            "--rm",
            "--platform",
            "linux/amd64",
            "--name",
            $"test-container-{imageName.Replace('/', '-')}-x64",
            image)
        .Execute();
        processResultX64.Should().Pass().And.HaveStdOut("Hello, World!");

        CommandResult processResultArm64 = ContainerCli.RunCommand(
            Log,
            "--rm",
            "--platform",
            "linux/arm64",
            "--name",
            $"test-container-{imageName.Replace('/', '-')}-arm64",
            image)
        .Execute();
        processResultArm64.Should().Pass().And.HaveStdOut("Hello, World!");

        // Cleanup
        newProjectDir.Delete(true);
    }
    */

    [TestMethod]
    [DockerSupportsArchCondition("linux/arm64", checkContainerdStoreAvailability: true)]
    public void EndToEndMultiArch_RemoteRegistry()
    {
        string imageName = NewImageName();
        string imageTag = "1.0";
        string registry = DockerRegistryManager.LocalRegistry;
        string imageX64 = $"{imageName}:{imageTag}-linux-x64";
        string imageArm64 = $"{imageName}:{imageTag}-linux-arm64";
        string imageIndex = $"{imageName}:{imageTag}";
        string imageFromRegistry = $"{registry}/{imageIndex}";

        // Create a new console project
        DirectoryInfo newProjectDir = CreateNewProject("console", _oldFramework);

        // Run PublishContainer for multi-arch with ContainerRegistry
        CommandResult commandResult = new DotnetCommand(
            Log,
            "build",
            "/t:PublishContainer",
            "/p:RuntimeIdentifiers=\"linux-x64;linux-arm64\"",
            $"/p:ContainerBaseImage={DockerRegistryManager.FullyQualifiedBaseImageAspNet}",
            $"/p:ContainerRegistry={registry}",
            $"/p:ContainerRepository={imageName}",
            $"/p:ContainerImageTag={imageTag}")
            .WithWorkingDirectory(newProjectDir.FullName)
            .Execute();

        // Check that the app was published for each RID,
        // images for each RID were pushed to remote registry
        // and image index was pushed to remote registry
        commandResult.Should().Pass()
            .And.HaveStdOutContaining(GetPublishArtifactsPath(newProjectDir.FullName, _oldFramework, "linux-x64"))
            .And.HaveStdOutContaining(GetPublishArtifactsPath(newProjectDir.FullName, _oldFramework, "linux-arm64"))
            .And.HaveStdOutContaining($"Pushed image '{imageX64}' to registry '{registry}'.")
            .And.HaveStdOutContaining($"Pushed image '{imageArm64}' to registry '{registry}'.")
            .And.HaveStdOutContaining($"Pushed image index '{imageIndex}' to registry '{registry}'.");

        // Check that the containers can be run
        // First pull the image from the registry for each platform
        ContainerCli.PullCommand(
            Log,
            "--platform",
            "linux/amd64",
            imageFromRegistry)
            .Execute()
            .Should().Pass();
        ContainerCli.PullCommand(
            Log,
            "--platform",
            "linux/arm64",
            imageFromRegistry)
            .Execute()
            .Should().Pass();

        // Run the containers
        ContainerCli.RunCommand(
            Log,
            "--rm",
            "--platform",
            "linux/amd64",
            "--name",
            $"test-container-{imageName}-x64",
            imageFromRegistry)
        .Execute().Should().Pass().And.HaveStdOut("Hello, World!");
        ContainerCli.RunCommand(
            Log,
            "--rm",
            "--platform",
            "linux/arm64",
            "--name",
            $"test-container-{imageName}-arm64",
            imageFromRegistry)
        .Execute().Should().Pass().And.HaveStdOut("Hello, World!");

        // Cleanup
        newProjectDir.Delete(true);
    }

    [TestMethod]
    [Ignore("https://github.com/dotnet/sdk/issues/45181")]
    public void EndToEndMultiArch_ContainerRuntimeIdentifiersOverridesRuntimeIdentifiers()
    {
        // Create a new console project
        DirectoryInfo newProjectDir = CreateNewProject("console", _oldFramework);
        string imageName = NewImageName();
        string imageTag = "1.0";

        // Run PublishContainer for multi-arch with ContainerRuntimeIdentifiers
        // RuntimeIdentifiers should contain all the RIDs from ContainerRuntimeIdentifiers to be able to publish
        CommandResult commandResult = new DotnetCommand(
            Log,
            "build",
            "/t:PublishContainer",
            "/p:RuntimeIdentifiers=\"linux-x64;linux-arm64\"",
            "/p:ContainerRuntimeIdentifiers=linux-arm64",
            $"/p:ContainerBaseImage={DockerRegistryManager.FullyQualifiedBaseImageAspNet}",
            $"/p:ContainerRepository={imageName}",
            $"/p:ContainerImageTag={imageTag}")
            .WithWorkingDirectory(newProjectDir.FullName)
            .Execute();

        // Check that the app was published only for RID from ContainerRuntimeIdentifiers
        // images were built only for RID for from ContainerRuntimeIdentifiers
        commandResult.Should().Pass()
            .And.NotHaveStdOutContaining(GetPublishArtifactsPath(newProjectDir.FullName, _oldFramework, "linux-x64"))
            .And.HaveStdOutContaining(GetPublishArtifactsPath(newProjectDir.FullName, _oldFramework, "linux-arm64"))
            .And.NotHaveStdOutContaining($"Building image '{imageName}' for runtime identifier 'linux-x64'")
            .And.HaveStdOutContaining($"Building image '{imageName}' for runtime identifier 'linux-arm64'");

        // Cleanup
        newProjectDir.Delete(true);
    }

    [TestMethod]
    [DockerSupportsArchCondition("linux/arm64", checkContainerdStoreAvailability: true)]
    public void EndToEndMultiArch_EnvVariables()
    {
        string imageName = NewImageName();
        string tag = "1.0";
        string image = $"{imageName}:{tag}";

        // Create new console app, set ContainerEnvironmentVariables, and set to output env variable
        DirectoryInfo newProjectDir = CreateNewProject("console", _oldFramework);
        var csprojPath = Path.Combine(newProjectDir.FullName, $"{nameof(EndToEndMultiArch_EnvVariables)}.csproj");
        var csprojContent = File.ReadAllText(csprojPath);
        csprojContent = csprojContent.Replace("</Project>",
            """
                <ItemGroup>
                    <ContainerEnvironmentVariable Include="GoodEnvVar" Value="Foo" />
                    <ContainerEnvironmentVariable Include="AnotherEnvVar" Value="Bar" />
                </ItemGroup>
            </Project>
            """);
        File.WriteAllText(csprojPath, csprojContent);
        File.WriteAllText(Path.Combine(newProjectDir.FullName, "Program.cs"),
            """
            Console.Write(Environment.GetEnvironmentVariable("GoodEnvVar"));
            Console.Write(Environment.GetEnvironmentVariable("AnotherEnvVar"));
            """);

        // Run PublishContainer for multi-arch
        new DotnetCommand(
            Log,
            "build",
            "/t:PublishContainer",
            "/p:RuntimeIdentifiers=\"linux-x64;linux-arm64\"",
            $"/p:ContainerBaseImage={DockerRegistryManager.FullyQualifiedBaseImageAspNet}",
            $"/p:ContainerRepository={imageName}",
            $"/p:ContainerImageTag={tag}")
            .WithWorkingDirectory(newProjectDir.FullName)
            .Execute()
            .Should().Pass();

        // Check that the env var is printed for linux/amd64 platform
        string containerNameX64 = $"test-container-{imageName}-x64";
        CommandResult processResultX64 = ContainerCli.RunCommand(
            Log,
            "--rm",
            "--platform",
            "linux/amd64",
            "--name",
            containerNameX64,
            image)
        .Execute();
        processResultX64.Should().Pass().And.HaveStdOut("FooBar");

        // Check that the env var is printed for linux/arm64 platform
        string containerNameArm64 = $"test-container-{imageName}-arm64";
        CommandResult processResultArm64 = ContainerCli.RunCommand(
            Log,
            "--rm",
            "--platform",
            "linux/arm64",
            "--name",
            containerNameArm64,
            image)
        .Execute();
        processResultArm64.Should().Pass().And.HaveStdOut("FooBar");

        // Cleanup
        newProjectDir.Delete(true);
    }

    [TestMethod]
    [DockerSupportsArchCondition("linux/arm64", checkContainerdStoreAvailability: true)]
    public void EndToEndMultiArch_Ports()
    {
        string imageName = NewImageName();
        string tag = "1.0";
        string image = $"{imageName}:{tag}";

        // Create new web app, set ContainerPort
        DirectoryInfo newProjectDir = CreateNewProject("webapp", _oldFramework);
        var csprojPath = Path.Combine(newProjectDir.FullName, $"{nameof(EndToEndMultiArch_Ports)}.csproj");
        var csprojContent = File.ReadAllText(csprojPath);
        csprojContent = csprojContent.Replace("</Project>",
            """
                <ItemGroup>
                    <ContainerPort Include="8082" Type="tcp" />
                    <ContainerPort Include="8083" Type="tcp" />
                </ItemGroup>
            </Project>
            """);
        File.WriteAllText(csprojPath, csprojContent);

        // Run PublishContainer for multi-arch
        new DotnetCommand(
            Log,
            "build",
            "/t:PublishContainer",
            "/p:RuntimeIdentifiers=\"linux-x64;linux-arm64\"",
            $"/p:ContainerBaseImage={DockerRegistryManager.FullyQualifiedBaseImageAspNet}",
            $"/p:ContainerRepository={imageName}",
            $"/p:ContainerImageTag={tag}")
            .WithWorkingDirectory(newProjectDir.FullName)
            .Execute()
            .Should().Pass();

        // Check that the ports are correct for linux/amd64 platform
        var containerNameX64 = $"test-container-{imageName}-x64";
        CommandResult processResultX64 = ContainerCli.RunCommand(
            Log,
            "--rm",
            "--platform",
            "linux/amd64",
            "--name",
            containerNameX64,
            "-P",
            "--detach",
            image)
        .Execute();
        processResultX64.Should().Pass();

        // 8080 is the default port
        CheckPorts(containerNameX64, [8080, 8082, 8083], [8081]);

        // Check that the ports are correct for linux/arm64 platform
        var containerNameArm64 = $"test-container-{imageName}-arm64";
        CommandResult processResultArm64 = ContainerCli.RunCommand(
            Log,
            "--rm",
            "--platform",
            "linux/arm64",
            "--name",
            containerNameArm64,
            "-P",
            "--detach",
            image)
        .Execute();
        processResultArm64.Should().Pass();

        // 8080 is the default port
        CheckPorts(containerNameArm64, [8080, 8082, 8083], [8081]);

        // Cleanup
        // we ran containers with detached option, so we need to stop them
        ContainerCli.StopCommand(Log, containerNameX64)
           .Execute()
           .Should().Pass();
        ContainerCli.StopCommand(Log, containerNameArm64)
           .Execute()
           .Should().Pass();
        newProjectDir.Delete(true);
    }

    private void CheckPorts(string containerName, int[] correctPorts, int[] incorrectPorts)
    {
        foreach (var port in correctPorts)
        {
            // Check the provided port is available
            ContainerCli.PortCommand(Log, containerName, port)
                .Execute().Should().Pass();
        }
        foreach (var port in incorrectPorts)
        {
            // Check that not provided port is not available
            ContainerCli.PortCommand(Log, containerName, port)
                .Execute().Should().Fail();
        }
    }

    [TestMethod]
    [DockerUnavailableCondition]
    [ContainerdStoreUnavailableCondition]
    public void EndToEndMultiArch_Labels()
    {
        string imageName = NewImageName();
        string tag = "1.0";
        string image = $"{imageName}:{tag}";

        // Create new console app
        DirectoryInfo newProjectDir = CreateNewProject("webapp");

        // Run PublishContainer for multi-arch with ContainerGenerateLabels
        new DotnetCommand(
            Log,
            "publish",
            "/t:PublishContainer",
            "/p:RuntimeIdentifiers=\"linux-x64;linux-arm64\"",
            $"/p:ContainerBaseImage={DockerRegistryManager.FullyQualifiedBaseImageAspNet}",
            $"/p:ContainerRepository={imageName}",
            $"/p:ContainerImageTag={tag}")
            .WithWorkingDirectory(newProjectDir.FullName)
            .Execute()
            .Should().Pass();

        // Check that labels are set
        CommandResult inspectResult = ContainerCli.InspectCommand(
            Log,
            "--format={{json .Config.Labels}}",
            image)
        .Execute();
        inspectResult.Should().Pass();
        var labels = JsonSerializer.Deserialize<Dictionary<string, string>>(inspectResult.StdOut ?? string.Empty);
        labels.Should().NotBeNull().And.HaveCountGreaterThan(0);
        labels!.Values.Should().AllSatisfy(value => value.Should().NotBeNullOrEmpty());

        // Cleanup
        newProjectDir.Delete(true);
    }

    [DataRow("linux/arm/v7", "linux-arm", "/app")]
    [DataRow("linux/arm64/v8", "linux-arm64", "/app")]
    [DataRow("linux/386", "linux-x86", "/app")]
    [DataRow("windows/amd64", "win-x64", "C:\\app")]
    [DataRow("linux/amd64", "linux-x64", "/app")]
    [TestMethod]
    [Ignore("https://github.com/dotnet/sdk/issues/49300")]
    public async Task CanPackageForAllSupportedContainerRIDs(string dockerPlatform, string rid, string workingDir)
    {
        ILogger logger = LoggerFactory.CreateLogger(nameof(CanPackageForAllSupportedContainerRIDs));
        string publishDirectory = BuildLocalApp(tfm: ToolsetInfo.CurrentTargetFramework, rid: rid);

        // Build the image
        Registry registry = new(DockerRegistryManager.BaseImageSource, logger, RegistryMode.Push, TestContext.CancellationToken);
        var isWin = rid.StartsWith("win");
        ImageBuilder? imageBuilder = await registry.GetImageManifestAsync(
            DockerRegistryManager.RuntimeBaseImage,
            isWin ? DockerRegistryManager.Net8PreviewWindowsSpecificImageTag : DockerRegistryManager.Net9ImageTag,
            rid,
            ToolsetUtils.RidGraphManifestPicker,
            cancellationToken: default).ConfigureAwait(false);
        Assert.IsNotNull(imageBuilder);

        Layer l = Layer.FromDirectory(publishDirectory, isWin ? "C:\\app" : "/app", isWin, imageBuilder.ManifestMediaType);

        imageBuilder.AddLayer(l);
        imageBuilder.SetWorkingDirectory(workingDir);

        string[] entryPoint = DecideEntrypoint(rid, "MinimalTestApp", workingDir);
        imageBuilder.SetEntrypointAndCmd(entryPoint, Array.Empty<string>());

        BuiltImage builtImage = imageBuilder.Build();

        // Load the image into the local registry
        var sourceReference = new SourceImageReference(registry, DockerRegistryManager.RuntimeBaseImage, DockerRegistryManager.Net9ImageTag, null);
        var destinationReference = new DestinationImageReference(registry, NewImageName(), new[] { rid });
        await new ContainerRuntime(LoggerFactory).LoadAsync(builtImage, sourceReference, destinationReference, default).ConfigureAwait(false);

        // Run the image
        ContainerCli.RunCommand(
            Log,
            "--rm",
            "--tty",
            "--platform",
            dockerPlatform,
            $"{NewImageName()}:{rid}")
            .Execute()
            .Should()
            .Pass();

        static string[] DecideEntrypoint(string rid, string appName, string workingDir)
        {
            var binary = rid.StartsWith("win", StringComparison.Ordinal) ? $"{appName}.exe" : appName;
            return new[] { $"{workingDir}/{binary}" };
        }
    }

    [TestMethod]
    [Ignore("https://github.com/dotnet/sdk/issues/49502")]
    public async Task CheckDownloadErrorMessageWhenSourceRepositoryThrows()
    {
        var loggerFactory = new TestLoggerFactory(Log);
        var logger = loggerFactory.CreateLogger(nameof(CheckDownloadErrorMessageWhenSourceRepositoryThrows));
        string rid = "win-x64";
        string publishDirectory = BuildLocalApp(tfm: ToolsetInfo.CurrentTargetFramework, rid: rid);

        // Build the image
        Registry registry = new(DockerRegistryManager.BaseImageSource, logger, RegistryMode.Push, TestContext.CancellationToken);
        ImageBuilder? imageBuilder = await registry.GetImageManifestAsync(
            DockerRegistryManager.RuntimeBaseImage,
            DockerRegistryManager.Net8PreviewWindowsSpecificImageTag,
            rid,
            ToolsetUtils.RidGraphManifestPicker,
            cancellationToken: default).ConfigureAwait(false);
        Assert.IsNotNull(imageBuilder);

        Layer l = Layer.FromDirectory(publishDirectory, "C:\\app", true, imageBuilder.ManifestMediaType);

        imageBuilder.AddLayer(l);
        imageBuilder.SetWorkingDirectory("C:\\app");

        string[] entryPoint = DecideEntrypoint(rid, "MinimalTestApp", "C:\\app");
        imageBuilder.SetEntrypointAndCmd(entryPoint, Array.Empty<string>());

        BuiltImage builtImage = imageBuilder.Build();

        // Load the image into the local registry
        var sourceReference = new SourceImageReference(registry, "some_random_image", DockerRegistryManager.Net9ImageTag, null);
        string archivePath = Path.Combine(TestSettings.TestArtifactsDirectory, nameof(CheckDownloadErrorMessageWhenSourceRepositoryThrows));
        var destinationReference = new DestinationImageReference(new ArchiveFileRegistry(archivePath), NewImageName(), new[] { rid });

        (var taskLog, var errors) = SetupTaskLog();
        var telemetry = new Telemetry(sourceReference, destinationReference, taskLog, TestContext.CancellationToken);

        await ImagePublisher.PublishImageAsync(builtImage, sourceReference, destinationReference, false, taskLog, telemetry, CancellationToken.None)
            .ConfigureAwait(false);

        // Assert the error message
        Assert.IsTrue(taskLog.HasLoggedErrors);
        Assert.IsNotNull(errors);
        Assert.ContainsSingle(errors);
        Assert.Contains("Unable to download image from the repository", errors[0]!);

        static string[] DecideEntrypoint(string rid, string appName, string workingDir)
        {
            var binary = rid.StartsWith("win", StringComparison.Ordinal) ? $"{appName}.exe" : appName;
            return new[] { $"{workingDir}/{binary}" };
        }

        static (Microsoft.Build.Utilities.TaskLoggingHelper, List<string?> errors) SetupTaskLog()
        {
            // We can use any Task, we just need TaskLoggingHelper
            Tasks.CreateNewImage cni = new();
            List<string?> errors = new();
            IBuildEngine buildEngine = A.Fake<IBuildEngine>();
            A.CallTo(() => buildEngine.LogWarningEvent(A<BuildWarningEventArgs>.Ignored)).Invokes((BuildWarningEventArgs e) => errors.Add(e.Message));
            A.CallTo(() => buildEngine.LogErrorEvent(A<BuildErrorEventArgs>.Ignored)).Invokes((BuildErrorEventArgs e) => errors.Add(e.Message));
            A.CallTo(() => buildEngine.LogMessageEvent(A<BuildMessageEventArgs>.Ignored)).Invokes((BuildMessageEventArgs e) => errors.Add(e.Message));
            cni.BuildEngine = buildEngine;
            return (cni.Log, errors);
        }
    }

    [TestMethod]
    public void MultiArchArchivePreservesLabelsAndEnvironmentVariables()
    {
        DirectoryInfo newProjectDir = CreateNewProject("webapp");
        string projectPath = Path.Combine(newProjectDir.FullName, $"{nameof(MultiArchArchivePreservesLabelsAndEnvironmentVariables)}.csproj");
        string projectContent = File.ReadAllText(projectPath).Replace("</Project>",
            """
                <PropertyGroup>
                    <Description>Schedules jobs; runs them: 100%253B</Description>
                </PropertyGroup>
                <ItemGroup>
                    <ContainerLabel Include="example.custom" Value="It's a; b:c=100%253B" />
                    <ContainerLabel Include="example.empty" Value="" />
                    <ContainerEnvironmentVariable Include="EXAMPLE_VALUE" Value="It's a; b:c=100%253B" />
                    <ContainerEnvironmentVariable Include="EXAMPLE_EMPTY" Value="" />
                    <ContainerPort Include="8082" Type="tcp" />
                </ItemGroup>
            </Project>
            """);
        File.WriteAllText(projectPath, projectContent);

        var publishResult = new DotnetCommand(
            Log,
            "publish",
            "/t:PublishContainer",
            "/p:RuntimeIdentifiers=\"linux-x64;linux-arm64\"",
            $"/p:ContainerBaseImage={DockerRegistryManager.FullyQualifiedBaseImageAspNet}",
            $"/p:ContainerRepository={NewImageName()}",
            "/p:ContainerArchiveOutputPath=archive.tar.gz",
            "-getItem:GeneratedContainer")
            .WithWorkingDirectory(newProjectDir.FullName)
            .Execute();

        publishResult.Should().Pass();
        File.Exists(Path.Combine(newProjectDir.FullName, "archive.tar.gz")).Should().BeTrue();
        using var result = JsonDocument.Parse(publishResult.StdOut!);
        var containers = result.RootElement.GetProperty("Items").GetProperty("GeneratedContainer").EnumerateArray().ToArray();
        var architectures = new HashSet<string>();
        foreach (var container in containers)
        {
            using var configuration = JsonDocument.Parse(container.GetProperty("Configuration").GetString()!);
            architectures.Add(configuration.RootElement.GetProperty("architecture").GetString()!);
            var config = configuration.RootElement.GetProperty("config");
            var labels = config.GetProperty("Labels");
            labels.GetProperty("org.opencontainers.image.description").GetString().Should().Be("Schedules jobs; runs them: 100%3B");
            labels.GetProperty("example.custom").GetString().Should().Be("It's a; b:c=100%3B");
            labels.GetProperty("example.empty").GetString().Should().BeEmpty();
            var environment = config.GetProperty("Env").EnumerateArray().Select(item => item.GetString()).ToArray();
            environment.Should().Contain("EXAMPLE_VALUE=It's a; b:c=100%3B");
            environment.Should().Contain("EXAMPLE_EMPTY=");
            config.GetProperty("ExposedPorts").TryGetProperty("8082/tcp", out _).Should().BeTrue();
        }
        architectures.Should().BeEquivalentTo(["amd64", "arm64"]);
        newProjectDir.Delete(true);
    }

    [TestMethod]
    [DockerUnavailableCondition]
    [ContainerdStoreUnavailableCondition]
    public void EnforcesOciSchemaForMultiRIDTarballOutput()
    {
        string imageName = NewImageName();
        string tag = "1.0";

        // Create new console app
        DirectoryInfo newProjectDir = CreateNewProject("webapp");

        // Run PublishContainer for multi-arch with ContainerGenerateLabels
        var publishResult = new DotnetCommand(
            Log,
            "publish",
            "/t:PublishContainer",
            "/p:RuntimeIdentifiers=\"linux-x64;linux-arm64\"",
            $"/p:ContainerBaseImage={DockerRegistryManager.FullyQualifiedBaseImageAspNet}",
            $"/p:ContainerRepository={imageName}",
            $"/p:ContainerImageTag={tag}",
            "/p:EnableSdkContainerSupport=true",
            "/p:ContainerArchiveOutputPath=archive.tar.gz",
            "-getProperty:GeneratedImageIndex",
            "-getItem:GeneratedContainer",
            "/bl")
            .WithWorkingDirectory(newProjectDir.FullName)
            .Execute();

        publishResult.Should().Pass();
        publishResult.StdOut.Should().NotBeNull();
        var jsonDump = JsonDocument.Parse(publishResult.StdOut);
        var index = JsonDocument.Parse(jsonDump.RootElement.GetProperty("Properties").GetProperty("GeneratedImageIndex").ToString());
        var containers = jsonDump.RootElement.GetProperty("Items").GetProperty("GeneratedContainer").EnumerateArray().ToArray();

        index.RootElement.GetProperty("mediaType").GetString().Should().Be("application/vnd.oci.image.index.v1+json");
        containers.Should().HaveCountGreaterThanOrEqualTo(2);
        foreach (var container in containers)
        {
            container.GetProperty("ManifestMediaType").GetString().Should().Be("application/vnd.oci.image.manifest.v1+json");
        }
        // Cleanup
        newProjectDir.Delete(true);
    }
}
