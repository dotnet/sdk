// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#nullable disable

using System.Runtime.CompilerServices;

namespace Microsoft.NET.Publish.Tests
{
    [TestClass]
    public class GivenThatWeWantToPublishWithPublishUrl : SdkTest
    {
        [TestMethod]
        [DataRow("web", "<WebPublishMethod>FileSystem</WebPublishMethod><publishUrl>custom</publishUrl>", "custom/")]
        [DataRow("protocol", "<PublishProtocol>FileSystem</PublishProtocol><PublishUrl>custom</PublishUrl>", "custom/")]
        [DataRow("publishDirWins", "<WebPublishMethod>FileSystem</WebPublishMethod><PublishUrl>custom</PublishUrl><PublishDir>explicit</PublishDir>", "explicit/")]
        [DataRow("msdeploy", "<WebPublishMethod>MSDeploy</WebPublishMethod><PublishUrl>custom</PublishUrl>", null)]
        [DataRow("protocolWins", "<PublishProtocol>MSDeploy</PublishProtocol><WebPublishMethod>FileSystem</WebPublishMethod><PublishUrl>custom</PublishUrl>", null)]
        [DataRow("noMethod", "<PublishUrl>custom</PublishUrl>", null)]
        [DataRow("noUrl", "<WebPublishMethod>FileSystem</WebPublishMethod>", null)]
        public void It_defaults_PublishDir_to_PublishUrl_only_for_file_system_profiles(string scenario, string profileProperties, string expectedPublishDir)
        {
            var testAsset = CreateProjectWithPublishProfile(profileProperties, identifier: scenario);

            var command = new GetValuesCommand(testAsset, "PublishDir")
            {
                DependsOnTargets = string.Empty,
                ShouldCompile = false
            };
            command.Execute("/p:PublishProfile=test")
                .Should()
                .Pass();

            var defaultPublishDir = $"bin/Debug/{ToolsetInfo.CurrentTargetFramework}/publish/";
            var publishDir = command.GetValues().Single().Replace('\\', '/');

            publishDir.Should().Be(expectedPublishDir ?? defaultPublishDir);
        }

        [TestMethod]
        [DataRow("Microsoft.NET.Sdk")]
        [DataRow("Microsoft.NET.Sdk.Web")]
        public void It_publishes_to_the_PublishUrl_of_a_folder_profile(string projectSdk)
        {
            var testAsset = CreateProjectWithPublishProfile(
                "<WebPublishMethod>FileSystem</WebPublishMethod><PublishUrl>custom</PublishUrl>",
                identifier: projectSdk,
                projectSdk: projectSdk);
            var projectDirectory = Path.Combine(testAsset.TestRoot, "PublishUrlProject");

            new DotnetPublishCommand(Log, projectDirectory)
                .Execute("/p:PublishProfile=test")
                .Should()
                .Pass();

            new FileInfo(Path.Combine(projectDirectory, "custom", "PublishUrlProject.dll")).Should().Exist();
        }

        [TestMethod]
        public void It_still_publishes_a_web_project_to_PublishUrl_when_deploying_on_build()
        {
            var testAsset = CreateProjectWithPublishProfile(
                "<WebPublishMethod>FileSystem</WebPublishMethod><PublishUrl>custom</PublishUrl>",
                projectSdk: "Microsoft.NET.Sdk.Web");
            var projectDirectory = Path.Combine(testAsset.TestRoot, "PublishUrlProject");

            new DotnetBuildCommand(Log, projectDirectory)
                .Execute("/p:PublishProfile=test", "/p:DeployOnBuild=true")
                .Should()
                .Pass();

            new FileInfo(Path.Combine(projectDirectory, "custom", "PublishUrlProject.dll")).Should().Exist();
            new FileInfo(Path.Combine(projectDirectory, "custom", "web.config")).Should().Exist();
        }

        [TestMethod]
        public void It_prefers_the_output_option_over_PublishUrl()
        {
            var testAsset = CreateProjectWithPublishProfile(
                "<WebPublishMethod>FileSystem</WebPublishMethod><PublishUrl>custom</PublishUrl>");
            var projectDirectory = Path.Combine(testAsset.TestRoot, "PublishUrlProject");

            new DotnetPublishCommand(Log)
                .WithWorkingDirectory(projectDirectory)
                .Execute("/p:PublishProfile=test", "-o", "fromCommandLine")
                .Should()
                .Pass();

            new FileInfo(Path.Combine(projectDirectory, "fromCommandLine", "PublishUrlProject.dll")).Should().Exist();
            new DirectoryInfo(Path.Combine(projectDirectory, "custom")).Should().NotExist();
        }

        [TestMethod]
        public void It_uses_PublishUrl_instead_of_the_artifacts_publish_path()
        {
            var testAsset = CreateProjectWithPublishProfile(
                "<WebPublishMethod>FileSystem</WebPublishMethod><PublishUrl>custom</PublishUrl>");

            var command = new GetValuesCommand(testAsset, "PublishDir")
            {
                DependsOnTargets = string.Empty,
                ShouldCompile = false
            };
            command.Execute("/p:PublishProfile=test", "/p:UseArtifactsOutput=true")
                .Should()
                .Pass();

            command.GetValues().Single().Replace('\\', '/').Should().Be("custom/");
        }

        private TestAsset CreateProjectWithPublishProfile(
            string profileProperties,
            string identifier = null,
            string projectSdk = "Microsoft.NET.Sdk",
            [CallerMemberName] string callingMethod = "")
        {
            var testProject = new TestProject()
            {
                Name = "PublishUrlProject",
                TargetFrameworks = ToolsetInfo.CurrentTargetFramework,
                ProjectSdk = projectSdk,
                IsExe = true,
            };

            var testAsset = TestAssetsManager.CreateTestProject(testProject, callingMethod, identifier);

            var publishProfilesDirectory = Path.Combine(testAsset.TestRoot, testProject.Name, "Properties", "PublishProfiles");
            Directory.CreateDirectory(publishProfilesDirectory);
            File.WriteAllText(
                Path.Combine(publishProfilesDirectory, "test.pubxml"),
                $"<Project><PropertyGroup>{profileProperties}</PropertyGroup></Project>");

            return testAsset;
        }
    }
}
