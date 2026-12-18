// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#nullable disable

using System.Runtime.CompilerServices;
using Microsoft.DotNet.Cli.Utils;
using Microsoft.NET.Build.Tasks;
using NuGet.Frameworks;
using static Microsoft.NET.Publish.Tests.PublishTestUtils;

namespace Microsoft.NET.Publish.Tests
{
    [TestClass]
    public class GivenThatWeWantToPublishASingleFileApp : SdkTest
    {
        private const string TestProjectName = "HelloWorldWithSubDirs";

        private const string PublishSingleFile = "/p:PublishSingleFile=true";
        private const string FrameworkDependent = "/p:SelfContained=false";
        private const string PlaceStamp = "/p:PlaceStamp=true";
        private const string ExcludeNewest = "/p:ExcludeNewest=true";
        private const string ExcludeAlways = "/p:ExcludeAlways=true";
        private const string DontUseAppHost = "/p:UseAppHost=false";
        private const string ReadyToRun = "/p:PublishReadyToRun=true";
        private const string ReadyToRunCompositeOn = "/p:PublishReadyToRunComposite=true";
        private const string ReadyToRunCompositeOff = "/p:PublishReadyToRunComposite=false";
        private const string ReadyToRunWithSymbols = "/p:PublishReadyToRunEmitSymbols=true";
        private const string UseAppHost = "/p:UseAppHost=true";
        private const string IncludeDefault = "/p:IncludeSymbolsInSingleFile=false";
        private const string IncludePdb = "/p:IncludeSymbolsInSingleFile=true";
        private const string IncludeNative = "/p:IncludeNativeLibrariesForSelfExtract=true";
        private const string DontIncludeNative = "/p:IncludeNativeLibrariesForSelfExtract=false";
        private const string IncludeAllContent = "/p:IncludeAllContentForSelfExtract=true";

        private readonly string RuntimeIdentifier = $"/p:RuntimeIdentifier={RuntimeInformation.RuntimeIdentifier}";
        private readonly string SingleFile = $"{TestProjectName}{Constants.ExeSuffix}";
        private readonly string PdbFile = $"{TestProjectName}.pdb";
        private const string NewestContent = "Signature.Newest.Stamp";
        private const string AlwaysContent = "Signature.Always.Stamp";

        private const string SmallNameDir = "SmallNameDir";
        private const string LargeNameDir = "This is a directory with a really long name for one that only contains a small file";
        private readonly string SmallNameDirWord = Path.Combine(SmallNameDir, "word").Replace('\\', '/'); // DirectoryInfoAssertions normalizes Path-Separator.
        private readonly string LargeNameDirWord = Path.Combine(SmallNameDir, LargeNameDir, ".word").Replace('\\', '/');

        private PublishCommand GetPublishCommand(string identifier = null, [CallerMemberName] string callingMethod = "", Action<XDocument> projectChanges = null)
        {
            if (projectChanges == null)
            {
                projectChanges = d => { };
            }

            var testAsset = TestAssetsManager
               .CopyTestAsset(TestProjectName, callingMethod, identifier)
               .WithSource()
               .WithProjectChanges(projectChanges);

            // Create the following content:
            //  <TestRoot>/SmallNameDir/This is a directory with a really long name for one that only contains a small file/.word
            //
            // This content is not checked in to the test assets, but generated during test execution
            // in order to circumvent certain issues like:
            // Git Clone: Cannot clone files with long names on Windows if long file name support is not enabled
            // Nuget Pack: By default ignores files starting with "."
            string longDirPath = Path.Combine(testAsset.TestRoot, SmallNameDir, LargeNameDir);
            Directory.CreateDirectory(longDirPath);
            using (var writer = File.CreateText(Path.Combine(longDirPath, ".word")))
            {
                writer.Write("World!");
            }

            return new PublishCommand(testAsset);
        }

        private string GetNativeDll(string baseName)
        {
            return RuntimeInformation.RuntimeIdentifier.StartsWith("win") ? baseName + ".dll" :
                   RuntimeInformation.RuntimeIdentifier.StartsWith("osx") ? "lib" + baseName + ".dylib" : "lib" + baseName + ".so";
        }

        private DirectoryInfo GetPublishDirectory(PublishCommand publishCommand, string targetFramework = ToolsetInfo.CurrentTargetFramework, string runtimeIdentifier = null)
        {
            return publishCommand.GetOutputDirectory(targetFramework: targetFramework,
                                                     runtimeIdentifier: runtimeIdentifier ?? RuntimeInformation.RuntimeIdentifier);
        }

        [TestMethod]
        public void Incremental_add_single_file()
        {
            var testProject = new TestProject()
            {
                Name = "SingleFileTest",
                TargetFrameworks = ToolsetInfo.CurrentTargetFramework,
                IsExe = true,
            };
            testProject.AdditionalProperties.Add("SelfContained", $"{true}");

            var testAsset = TestAssetsManager.CreateTestProject(testProject);
            var cmd = new PublishCommand(testAsset);

            var singleFilePath = Path.Combine(GetPublishDirectory(cmd).FullName, $"SingleFileTest{Constants.ExeSuffix}");
            cmd.Execute(RuntimeIdentifier).Should().Pass();
            var time1 = File.GetLastWriteTimeUtc(singleFilePath);

            WaitForUtcNowToAdvance();

            cmd.Execute(PublishSingleFile, RuntimeIdentifier).Should().Pass();
            var time2 = File.GetLastWriteTimeUtc(singleFilePath);

            time2.Should().BeAfter(time1);

            var exeCommand = new RunExeCommand(Log, singleFilePath);
            exeCommand.Execute()
                .Should()
                .Pass()
                .And
                .HaveStdOutContaining("Hello World");
        }

        [TestMethod]
        public void It_errors_when_publishing_single_file_without_apphost()
        {
            GetPublishCommand()
                .Execute(PublishSingleFile, RuntimeIdentifier, FrameworkDependent, DontUseAppHost)
                .Should()
                .Fail()
                .And
                .HaveStdOutContaining(Strings.CannotHaveSingleFileWithoutAppHost);
        }

        [TestMethod]
        [DataRow("Microsoft.NET.Sdk")]
        [DataRow("Microsoft.NET.Sdk.Web")]
        public void Target_after_AfterSdkPublish_executes(string sdk)
        {
            var projectChanges = (XDocument doc) =>
            {
                doc.Root.SetAttributeValue("Sdk", sdk);
                var ns = doc.Root.Name.Namespace;
                var target = new XElement("Target");
                target.ReplaceAttributes(new XAttribute[] { new XAttribute("Name", "AfterAfterSdkPublish"), new XAttribute("AfterTargets", "AfterSdkPublish") });
                var message = new XElement("Message");
                message.ReplaceAttributes(new XAttribute[] { new XAttribute("Importance", "High"), new XAttribute("Text", "Executed AfterAfterSdkPublish") });
                target.Add(message);
                doc.Root.Add(target);
            };

            var publishResults = GetPublishCommand(projectChanges: projectChanges).Execute();
            publishResults.Should().Pass();
            publishResults.Should().HaveStdOutContaining("Executed AfterAfterSdkPublish");
        }

        [TestMethod]
        public void It_errors_when_publishing_single_file_lib()
        {
            var testProject = new TestProject()
            {
                Name = "ClassLib",
                TargetFrameworks = "netstandard2.0",
                IsExe = false,
            };

            var testAsset = TestAssetsManager.CreateTestProject(testProject);

            var publishCommand = new PublishCommand(testAsset);

            publishCommand.Execute(PublishSingleFile, RuntimeIdentifier)
                .Should()
                .Fail()
                .And
                .HaveStdOutContaining(Strings.CannotHaveSingleFileWithoutExecutable)
                .And
                .NotHaveStdOutContaining(Strings.CanOnlyHaveSingleFileWithNetCoreApp);
        }

        [TestMethod]
        public void It_errors_when_targetting_netstandard()
        {
            var testProject = new TestProject()
            {
                Name = "NetStandardExe",
                TargetFrameworks = "netstandard2.0",
                IsExe = true,
            };

            var testAsset = TestAssetsManager.CreateTestProject(testProject);

            var publishCommand = new PublishCommand(testAsset);

            publishCommand.Execute(PublishSingleFile, RuntimeIdentifier, UseAppHost)
                .Should()
                .Fail()
                .And
                .HaveStdOutContaining(Strings.CanOnlyHaveSingleFileWithNetCoreApp)
                .And
                .NotHaveStdOutContaining(Strings.CannotHaveSingleFileWithoutExecutable);
        }

        [TestMethod]
        public void It_errors_when_targetting_netcoreapp_2_x()
        {
            var testProject = new TestProject()
            {
                Name = "ConsoleApp",
                TargetFrameworks = "netcoreapp2.2",
                IsExe = true,
            };

            var testAsset = TestAssetsManager.CreateTestProject(testProject);

            var publishCommand = new PublishCommand(testAsset);

            publishCommand.Execute(PublishSingleFile, RuntimeIdentifier)
                .Should()
                .Fail()
                .And
                .HaveStdOutContaining(Strings.PublishSingleFileRequiresVersion30);
        }

        [TestMethod]
        [RequiresMSBuildVersion("16.8.0")]
        public void It_warns_when_using_IncludeAllContentForSelfExtract()
        {
            var publishCommand = GetPublishCommand();
            publishCommand
                .Execute(PublishSingleFile, RuntimeIdentifier, IncludeAllContent)
                .Should()
                .Pass()
                .And
                .HaveStdOutContaining(Strings.IncludeAllContentForSelfExtractIsLegacy);
        }

        [TestMethod]
        [RequiresMSBuildVersion("16.8.0")]
        public void It_errors_when_including_all_content_but_not_native_libraries()
        {
            var publishCommand = GetPublishCommand();
            publishCommand
                .Execute(PublishSingleFile, RuntimeIdentifier, IncludeAllContent, DontIncludeNative)
                .Should()
                .Fail()
                .And
                .HaveStdOutContaining(Strings.CannotIncludeAllContentButNotNativeLibrariesInSingleFile);
        }

        [TestMethod]
        [RequiresMSBuildVersion("16.8.0")]
        public void It_generates_a_single_file_for_framework_dependent_apps()
        {
            var publishCommand = GetPublishCommand();
            publishCommand
                .Execute(PublishSingleFile, RuntimeIdentifier, FrameworkDependent)
                .Should()
                .Pass();

            string[] expectedFiles = { SingleFile, PdbFile, SmallNameDirWord, LargeNameDirWord };
            GetPublishDirectory(publishCommand)
                .Should()
                .OnlyHaveFiles(expectedFiles);
        }

        [TestMethod]
        [RequiresMSBuildVersion("16.8.0")]
        public void It_generates_a_single_file_for_self_contained_apps()
        {
            var publishCommand = GetPublishCommand();
            publishCommand
                .Execute(PublishSingleFile, RuntimeIdentifier)
                .Should()
                .Pass();

            string[] expectedFiles = { SingleFile, PdbFile, SmallNameDirWord, LargeNameDirWord };
            string[] unexpectedFiles = { GetNativeDll("hostfxr"), GetNativeDll("hostpolicy") };

            GetPublishDirectory(publishCommand)
                .Should()
                .HaveFiles(expectedFiles)
                .And
                .NotHaveFiles(unexpectedFiles);
        }

        [TestMethod]
        [RequiresMSBuildVersion("17.0.0.32901")]
        public void No_runtime_files()
        {
            var testProject = new TestProject()
            {
                Name = "SingleFileTest",
                TargetFrameworks = ToolsetInfo.CurrentTargetFramework,
                IsExe = true,
            };

            var testAsset = TestAssetsManager.CreateTestProject(testProject);
            var publishCommand = new PublishCommand(testAsset);

            publishCommand
                .Execute(PublishSingleFile, RuntimeIdentifier)
                .Should()
                .Pass();

            string[] expectedFiles = { $"{testProject.Name}{Constants.ExeSuffix}", $"{testProject.Name}.pdb" };
            GetPublishDirectory(publishCommand, ToolsetInfo.CurrentTargetFramework)
                .Should()
                .OnlyHaveFiles(expectedFiles);
        }


        [TestMethod]
        [RequiresMSBuildVersion("17.0.0.32901")]
        [DataRow(true)]
        [DataRow(false)]
        public void It_supports_composite_r2r(bool extractAll)
        {
            var projName = "SingleFileTest";
            if (extractAll)
            {
                projName += "Extracted";
            }

            var testProject = new TestProject()
            {
                Name = projName,
                TargetFrameworks = ToolsetInfo.CurrentTargetFramework,
                IsExe = true,
            };

            var testAsset = TestAssetsManager.CreateTestProject(testProject);
            var publishCommand = new PublishCommand(testAsset);
            var extraArgs = new List<string>() { PublishSingleFile, ReadyToRun, ReadyToRunCompositeOn, RuntimeIdentifier, this.BinLogArgument([nameof(extractAll), extractAll.ToString()]) };

            if (extractAll)
            {
                extraArgs.Add(IncludeAllContent);
            }

            publishCommand
                .WithWorkingDirectory(testAsset.TestRoot)
                .Execute(extraArgs.ToArray())
                .Should()
                .Pass();

            var publishDir = GetPublishDirectory(publishCommand, targetFramework: ToolsetInfo.CurrentTargetFramework).FullName;
            var singleFilePath = Path.Combine(publishDir, $"{testProject.Name}{Constants.ExeSuffix}");

            var command = new RunExeCommand(Log, singleFilePath);
            command.Execute()
                .Should()
                .Pass()
                .And
                .HaveStdOutContaining("Hello World");
        }

        [TestMethod]
        [RequiresMSBuildVersion("16.8.0")]
        public void It_generates_a_single_file_with_native_binaries_for_framework_dependent_apps()
        {
            var publishCommand = GetPublishCommand();
            publishCommand
                .Execute(PublishSingleFile, RuntimeIdentifier, FrameworkDependent, IncludeNative)
                .Should()
                .Pass();

            string[] expectedFiles = { SingleFile, PdbFile, SmallNameDirWord, LargeNameDirWord };
            GetPublishDirectory(publishCommand)
                .Should()
                .OnlyHaveFiles(expectedFiles);
        }

        [TestMethod]
        [RequiresMSBuildVersion("16.8.0")]
        public void It_generates_a_single_file_with_native_binaries_for_self_contained_apps()
        {
            var publishCommand = GetPublishCommand();
            publishCommand
                .Execute(PublishSingleFile, RuntimeIdentifier, IncludeNative)
                .Should()
                .Pass();

            string[] expectedFiles = { SingleFile, PdbFile, SmallNameDirWord, LargeNameDirWord };
            GetPublishDirectory(publishCommand)
                .Should()
                .OnlyHaveFiles(expectedFiles);
        }

        [TestMethod]
        [RequiresMSBuildVersion("16.8.0")]
        public void It_generates_a_single_file_with_all_content_for_framework_dependent_apps()
        {
            var publishCommand = GetPublishCommand();
            publishCommand
                .Execute(PublishSingleFile, RuntimeIdentifier, FrameworkDependent, IncludeAllContent)
                .Should()
                .Pass();

            string[] expectedFiles = { SingleFile, PdbFile };
            GetPublishDirectory(publishCommand)
                .Should()
                .OnlyHaveFiles(expectedFiles);
        }

        [TestMethod]
        [RequiresMSBuildVersion("16.8.0")]
        public void It_generates_a_single_file_with_all_content_for_self_contained_apps()
        {
            var publishCommand = GetPublishCommand();
            publishCommand
                .Execute(PublishSingleFile, RuntimeIdentifier, IncludeAllContent)
                .Should()
                .Pass();

            string[] expectedFiles = { SingleFile, PdbFile };
            GetPublishDirectory(publishCommand)
                .Should()
                .OnlyHaveFiles(expectedFiles);
        }

        //  https://github.com/dotnet/sdk/issues/49665
        //   error NETSDK1084: There is no application host available for the specified RuntimeIdentifier 'osx-arm64'.
        [TestMethod]
        [OSCondition(ConditionMode.Exclude, OperatingSystems.OSX)]
        [DataRow("netcoreapp3.0")]
        [DataRow("netcoreapp3.1")]
        public void It_generates_a_single_file_including_pdbs(string targetFramework)
        {
            var testProject = new TestProject()
            {
                Name = "SingleFileTest",
                TargetFrameworks = targetFramework,
                IsExe = true,
            };

            var testAsset = TestAssetsManager.CreateTestProject(testProject, identifier: targetFramework);
            var publishCommand = new PublishCommand(testAsset);

            publishCommand
                .Execute(PublishSingleFile, RuntimeIdentifier, IncludeAllContent, IncludePdb)
                .Should()
                .Pass();

            string[] expectedFiles = { $"{testProject.Name}{Constants.ExeSuffix}" };
            GetPublishDirectory(publishCommand, targetFramework)
                .Should()
                .OnlyHaveFiles(expectedFiles);
        }

        [TestMethod]
        [RequiresMSBuildVersion("16.8.0")]
        [OSCondition(ConditionMode.Exclude, OperatingSystems.OSX)]
        public void It_excludes_ni_pdbs_from_single_file()
        {
            var publishCommand = GetPublishCommand();
            publishCommand
                .Execute(PublishSingleFile, RuntimeIdentifier, IncludeAllContent, ReadyToRun, ReadyToRunWithSymbols, ReadyToRunCompositeOff)
                .Should()
                .Pass();

            string targetFramework = ToolsetInfo.CurrentTargetFramework;
            NuGetFramework framework = NuGetFramework.Parse(targetFramework);

            var intermediateDirectory = publishCommand.GetIntermediateDirectory(targetFramework, runtimeIdentifier: RuntimeInformation.RuntimeIdentifier);
            var mainProjectDll = Path.Combine(intermediateDirectory.FullName, $"{TestProjectName}.dll");
            var niPdbFile = GivenThatWeWantToPublishReadyToRun.GetPDBFileName(mainProjectDll, framework, RuntimeInformation.RuntimeIdentifier);

            string[] expectedFiles = { SingleFile, PdbFile, niPdbFile };
            GetPublishDirectory(publishCommand)
                .Should()
                .OnlyHaveFiles(expectedFiles);
        }

        [TestMethod]
        [RequiresMSBuildVersion("16.8.0")]
        [OSCondition(ConditionMode.Exclude, OperatingSystems.OSX)]
        [DataRow("netcoreapp3.0")]
        [DataRow("netcoreapp3.1")]
        public void It_can_include_ni_pdbs_in_single_file(string targetFramework)
        {
            var testProject = new TestProject()
            {
                Name = "SingleFileTest",
                TargetFrameworks = targetFramework,
                IsExe = true,
            };

            var testAsset = TestAssetsManager.CreateTestProject(testProject, identifier: targetFramework);
            var publishCommand = new PublishCommand(testAsset);

            publishCommand
                .Execute(PublishSingleFile, RuntimeIdentifier, ReadyToRun, ReadyToRunWithSymbols, IncludeAllContent, IncludePdb)
                .Should()
                .Pass();

            string[] expectedFiles = { $"{testProject.Name}{Constants.ExeSuffix}" };
            GetPublishDirectory(publishCommand, targetFramework)
                .Should()
                .OnlyHaveFiles(expectedFiles);
        }

        [TestMethod]
        [RequiresMSBuildVersion("16.8.0")]
        [DataRow(ExcludeNewest, NewestContent)]
        [DataRow(ExcludeAlways, AlwaysContent)]
        public void It_generates_a_single_file_excluding_content(string exclusion, string content)
        {
            var publishCommand = GetPublishCommand(exclusion);
            publishCommand
                .Execute(PublishSingleFile, RuntimeIdentifier, IncludeAllContent, PlaceStamp, exclusion)
                .Should()
                .Pass();

            string[] expectedFiles = { SingleFile, PdbFile, content };
            GetPublishDirectory(publishCommand)
                .Should()
                .OnlyHaveFiles(expectedFiles);
        }

        [TestMethod]
        [RequiresMSBuildVersion("16.8.0")]
        public void It_generates_a_single_file_for_R2R_compiled_Apps()
        {
            var publishCommand = GetPublishCommand();
            publishCommand
                .Execute(PublishSingleFile, RuntimeIdentifier, IncludeAllContent, ReadyToRun, ReadyToRunCompositeOff)
                .Should()
                .Pass();

            string[] expectedFiles = { SingleFile, PdbFile };
            GetPublishDirectory(publishCommand)
                .Should()
                .OnlyHaveFiles(expectedFiles);
        }

        [TestMethod]
        [RequiresMSBuildVersion("16.8.0")]
        public void It_does_not_rewrite_the_single_file_unnecessarily()
        {
            var publishCommand = GetPublishCommand();
            var singleFilePath = Path.Combine(GetPublishDirectory(publishCommand).FullName, SingleFile);

            publishCommand
                .Execute(PublishSingleFile, RuntimeIdentifier, FrameworkDependent)
                .Should()
                .Pass();
            DateTime fileWriteTimeAfterFirstRun = File.GetLastWriteTimeUtc(singleFilePath);

            WaitForUtcNowToAdvance();

            publishCommand
                .Execute(PublishSingleFile, RuntimeIdentifier, FrameworkDependent)
                .Should()
                .Pass();
            DateTime fileWriteTimeAfterSecondRun = File.GetLastWriteTimeUtc(singleFilePath);

            fileWriteTimeAfterSecondRun.Should().Be(fileWriteTimeAfterFirstRun);
        }

        [TestMethod]
        [RequiresMSBuildVersion("16.8.0")]
        [DataRow(true)]
        [DataRow(false)]
        public void It_uses_appropriate_host_on_publish_with_no_build(bool selfContained)
        {
            var testProject = new TestProject()
            {
                Name = "SingleFileTest",
                TargetFrameworks = ToolsetInfo.CurrentTargetFramework,
                RuntimeIdentifier = RuntimeInformation.RuntimeIdentifier,
                IsExe = true,
            };
            testProject.AdditionalProperties.Add("SelfContained", selfContained.ToString());
            TestAsset testAsset = TestAssetsManager.CreateTestProject(testProject, identifier: selfContained.ToString());

            // Build will create app using apphost
            var buildCommand = new BuildCommand(testAsset);
            buildCommand
                .Execute()
                .Should()
                .Pass();

            // Enable single-file publishing without rebuilding.
            var publishCommand = new PublishCommand(testAsset);
            publishCommand
                .Execute(PublishSingleFile, "/p:NoBuild=true")
                .Should()
                .Pass();
            string singleFilePath = Path.Combine(
                GetPublishDirectory(publishCommand).FullName,
                $"{testProject.Name}{Constants.ExeSuffix}");

            // Make sure published app runs correctly
            var command = new RunExeCommand(Log, singleFilePath);
            command.Execute()
                .Should()
                .Pass()
                .And.HaveStdOutContaining("Hello World");
        }

        [TestMethod]
        [DataRow(true, false)]
        [DataRow(false, false)]
        [DataRow(true, true)]
        [DataRow(false, true)]
        public void It_reports_missing_inputs_on_single_file_publish_with_no_build(bool selfContained, bool multipleMissingFiles)
        {
            var testProject = new TestProject()
            {
                Name = "SingleFileTest",
                TargetFrameworks = ToolsetInfo.CurrentTargetFramework,
                RuntimeIdentifier = RuntimeInformation.RuntimeIdentifier,
                IsExe = true,
            };
            testProject.AdditionalProperties.Add("SelfContained", selfContained.ToString());
            var testAsset = TestAssetsManager.CreateTestProject(testProject, identifier: $"{selfContained}_{multipleMissingFiles}");
            var publishCommand = new PublishCommand(testAsset);
            publishCommand.Execute(PublishSingleFile).Should().Pass();

            var intermediateDirectory = publishCommand.GetIntermediateDirectory(
                ToolsetInfo.CurrentTargetFramework, runtimeIdentifier: RuntimeInformation.RuntimeIdentifier);
            string assemblyPath = Path.Combine(intermediateDirectory.FullName, $"{testProject.Name}.dll");
            byte[] assemblyContents = File.ReadAllBytes(assemblyPath);
            File.Delete(assemblyPath);

            var outputDirectory = new BuildCommand(testAsset).GetOutputDirectory(
                ToolsetInfo.CurrentTargetFramework, runtimeIdentifier: RuntimeInformation.RuntimeIdentifier);
            string runtimeConfigPath = Path.Combine(outputDirectory.FullName, $"{testProject.Name}.runtimeconfig.json");
            if (multipleMissingFiles)
            {
                File.Exists(runtimeConfigPath).Should().BeTrue();
                File.Delete(runtimeConfigPath);
            }

            publishCommand.Execute(PublishSingleFile, "/p:NoBuild=true")
                .Should()
                .ExitWith(1)
                .And.HaveStdOutContaining(string.Format(Strings.PublishInputFileNotFound, assemblyPath))
                .And.NotHaveStdOutContaining("MSB4018");

            if (multipleMissingFiles)
            {
                File.WriteAllBytes(assemblyPath, assemblyContents);
                publishCommand.Execute(PublishSingleFile, "/p:NoBuild=true")
                    .Should()
                    .ExitWith(1)
                    .And.HaveStdOutContaining(string.Format(Strings.PublishInputFileNotFound, runtimeConfigPath))
                    .And.NotHaveStdOutContaining("MSB4018");
            }
        }

        // https://github.com/dotnet/sdk/issues/37367: building without a RuntimeIdentifier writes the
        // intermediate assembly to a non-RID directory, so a RID-specific no-build publish can't find it.
        [TestMethod]
        public void It_reports_missing_inputs_on_no_build_publish_with_runtime_identifier_not_used_by_build()
        {
            var testProject = new TestProject()
            {
                Name = "SingleFileTest",
                TargetFrameworks = ToolsetInfo.CurrentTargetFramework,
                IsExe = true,
            };
            var testAsset = TestAssetsManager.CreateTestProject(testProject);
            string projectDirectory = Path.Combine(testAsset.TestRoot, testProject.Name);
            string runtimeIdentifier = RuntimeInformation.RuntimeIdentifier;

            new DotnetRestoreCommand(Log, "-r", runtimeIdentifier)
                .WithWorkingDirectory(projectDirectory)
                .Execute()
                .Should()
                .Pass();

            new DotnetBuildCommand(testAsset, "-c", "Release", PublishSingleFile)
                .Execute()
                .Should()
                .Pass();

            var intermediateDirectory = new BuildCommand(testAsset).GetIntermediateDirectory(
                ToolsetInfo.CurrentTargetFramework, "Release", runtimeIdentifier);

            new DotnetPublishCommand(Log, "--no-build", "--no-restore", "-r", runtimeIdentifier, "-c", "Release", PublishSingleFile)
                .WithWorkingDirectory(projectDirectory)
                .Execute()
                .Should()
                .ExitWith(1)
                .And.HaveStdOutContaining(GetPublishInputFileNotFoundPrefix(intermediateDirectory))
                .And.NotHaveStdOutContaining("MSB4018");
        }

        [TestMethod]
        public void It_reports_missing_inputs_on_no_build_publish_with_configuration_not_used_by_build()
        {
            var testProject = new TestProject()
            {
                Name = "SingleFileTest",
                TargetFrameworks = ToolsetInfo.CurrentTargetFramework,
                RuntimeIdentifier = RuntimeInformation.RuntimeIdentifier,
                IsExe = true,
            };
            testProject.AdditionalProperties.Add("SelfContained", "true");
            var testAsset = TestAssetsManager.CreateTestProject(testProject);
            string projectDirectory = Path.Combine(testAsset.TestRoot, testProject.Name);

            new DotnetBuildCommand(testAsset, "-c", "Release", PublishSingleFile)
                .Execute()
                .Should()
                .Pass();

            var intermediateDirectory = new BuildCommand(testAsset).GetIntermediateDirectory(
                ToolsetInfo.CurrentTargetFramework, "Debug", RuntimeInformation.RuntimeIdentifier);

            new DotnetPublishCommand(Log, "--no-build", "-c", "Debug", PublishSingleFile)
                .WithWorkingDirectory(projectDirectory)
                .Execute()
                .Should()
                .ExitWith(1)
                .And.HaveStdOutContaining(GetPublishInputFileNotFoundPrefix(intermediateDirectory))
                .And.NotHaveStdOutContaining("MSB4018");
        }

        // The first missing bundle input can be the single-file host or the assembly, so only require
        // that it is reported from the intermediate directory of the requested configuration and RID.
        private static string GetPublishInputFileNotFoundPrefix(DirectoryInfo intermediateDirectory)
        {
            string message = Strings.PublishInputFileNotFound;
            return message.Substring(0, message.IndexOf("{0}", StringComparison.Ordinal))
                + Path.TrimEndingDirectorySeparator(intermediateDirectory.FullName)
                + Path.DirectorySeparatorChar;
        }

        [TestMethod]
        [RequiresMSBuildVersion("16.8.0")]
        public void It_rewrites_the_apphost_for_single_file_publish()
        {
            var publishCommand = GetPublishCommand();
            var appHostPath = Path.Combine(GetPublishDirectory(publishCommand).FullName, SingleFile);
            var singleFilePath = appHostPath;

            publishCommand
                .Execute(RuntimeIdentifier, FrameworkDependent)
                .Should()
                .Pass();
            var appHostSize = new FileInfo(appHostPath).Length;

            WaitForUtcNowToAdvance();

            publishCommand
                .Execute(PublishSingleFile, RuntimeIdentifier, FrameworkDependent)
                .Should()
                .Pass();
            var singleFileSize = new FileInfo(singleFilePath).Length;

            singleFileSize.Should().BeGreaterThan(appHostSize);
        }

        [TestMethod]
        [RequiresMSBuildVersion("16.8.0")]
        public void It_rewrites_the_apphost_for_non_single_file_publish()
        {
            var publishCommand = GetPublishCommand();
            var appHostPath = Path.Combine(GetPublishDirectory(publishCommand).FullName, SingleFile);
            var singleFilePath = appHostPath;

            publishCommand
                .Execute(PublishSingleFile, RuntimeIdentifier, FrameworkDependent)
                .Should()
                .Pass();
            var singleFileSize = new FileInfo(singleFilePath).Length;

            WaitForUtcNowToAdvance();

            publishCommand
                .Execute(RuntimeIdentifier, FrameworkDependent)
                .Should()
                .Pass();
            var appHostSize = new FileInfo(appHostPath).Length;

            appHostSize.Should().BeLessThan(singleFileSize);
        }

        [TestMethod]
        [RequiresMSBuildVersion("17.0.0.32901")]
        [DataRow(ToolsetInfo.CurrentTargetFramework)]
        public void ILLink_analyzer_warnings_are_produced(string targetFramework)
        {
            var projectName = "ILLinkAnalyzerWarningsApp";
            var testProject = CreateTestProjectWithAnalyzerWarnings(targetFramework, projectName, true);
            testProject.AdditionalProperties["PublishSingleFile"] = "true";
            var testAsset = TestAssetsManager.CreateTestProject(testProject);

            var publishCommand = new PublishCommand(Log, Path.Combine(testAsset.TestRoot, testProject.Name));
            publishCommand
                .Execute(RuntimeIdentifier)
                .Should().Pass()
                .And.HaveStdOutContaining("(9,13): warning IL3000")
                .And.HaveStdOutContaining("(10,13): warning IL3001");
        }

        [TestMethod]
        [RequiresMSBuildVersion("17.0.0.32901")]
        [DataRow(ToolsetInfo.CurrentTargetFramework)]
        public void ILLink_linker_analyzer_warnings_are_not_produced(string targetFramework)
        {
            var projectName = "ILLinkAnalyzerWarningsApp";
            var testProject = CreateTestProjectWithAnalyzerWarnings(targetFramework, projectName, true);
            // Inactive linker settings should have no effect on the linker analyzer,
            // unless PublishTrimmed is also set.
            testProject.AdditionalProperties["PublishSingleFile"] = "true";
            testProject.AdditionalProperties["SuppressTrimAnalysisWarnings"] = "false";
            var testAsset = TestAssetsManager.CreateTestProject(testProject);

            var publishCommand = new PublishCommand(Log, Path.Combine(testAsset.TestRoot, testProject.Name));
            publishCommand
                .Execute(RuntimeIdentifier)
                .Should().Pass()
                .And.NotHaveStdOutContaining("IL2026");
        }

        [TestMethod]
        [RequiresMSBuildVersion("17.0.0.32901")]
        [DataRow(ToolsetInfo.CurrentTargetFramework)]
        public void ILLink_analyzer_warnings_are_produced_using_EnableSingleFileAnalyzer(string targetFramework)
        {
            var projectName = "ILLinkAnalyzerWarningsApp";
            var testProject = CreateTestProjectWithAnalyzerWarnings(targetFramework, projectName, true);
            testProject.AdditionalProperties["EnableSingleFileAnalyzer"] = "true";
            var testAsset = TestAssetsManager.CreateTestProject(testProject);

            var publishCommand = new PublishCommand(Log, Path.Combine(testAsset.TestRoot, testProject.Name));
            publishCommand
                .Execute(RuntimeIdentifier)
                .Should().Pass()
                .And.HaveStdOutContaining("(9,13): warning IL3000")
                .And.HaveStdOutContaining("(10,13): warning IL3001");
        }


        //  https://github.com/dotnet/sdk/issues/49665
        [TestMethod]
        [OSCondition(ConditionMode.Exclude, OperatingSystems.OSX)]
        [DataRow("netcoreapp2.1", true)]
        [DataRow("netcoreapp3.0", false)]
        [DataRow("netcoreapp3.1", false)]
        [DataRow("net5.0", false)]
        [DataRow("net6.0", false)]
        [DataRow("net7.0", false)]
        public void PublishSingleFile_fails_for_unsupported_target_framework(string targetFramework, bool shouldFail)
        {
            var testProject = new TestProject()
            {
                Name = "HelloWorld",
                IsExe = true,
                TargetFrameworks = targetFramework
            };
            testProject.AdditionalProperties["PublishSingleFile"] = "true";
            testProject.AdditionalProperties["SelfContained"] = "true";
            testProject.AdditionalProperties["NoWarn"] = "NETSDK1138";  // Silence warning about targeting EOL TFMs
            var testAsset = TestAssetsManager.CreateTestProject(testProject, identifier: targetFramework);

            var publishCommand = new PublishCommand(testAsset);
            var result = publishCommand.Execute(RuntimeIdentifier);
            if (shouldFail)
            {
                result.Should().Fail()
                    .And.HaveStdOutContaining(Strings.PublishSingleFileRequiresVersion30);
            }
            else
            {
                result.Should().Pass()
                    .And.NotHaveStdOutContaining("warning");
            }
        }

        [TestMethod]
        [RequiresMSBuildVersion("17.8.0")]
        [DataRow("netstandard2.0", true)]
        [DataRow("net5.0", true)]
        [DataRow("net6.0", false)]
        [DataRow("netstandard2.0;net5.0", true)] // None of these TFMs are supported for single-file
        [DataRow("netstandard2.0;net6.0", false)] // Net6.0 is the min TFM supported for single-file and targeting.
        [DataRow("netstandard2.0;net8.0", false)] // Net8.0 is supported for single-file
        [DataRow("netstandard2.0;net9.0", true)] // Net9.0 is supported for single-file, but leaves a "gap" for the supported net6./net7.0 TFMs.
        [DataRow("alias-ns2", true)]
        [DataRow("alias-n6", false)]
        [DataRow("alias-n6;alias-n8", false)] // If all TFMs are supported, there's no warning even though the project uses aliases.
        [DataRow("alias-ns2;alias-n6", true)] // This is correctly multi-targeted, but the logic can't detect this due to the alias so it still warns.
        public void EnableSingleFile_warns_when_expected_for_not_correctly_multitargeted_libraries(string targetFrameworks, bool shouldWarn)
        {
            var testProject = new TestProject()
            {
                Name = "ClassLibTest",
                TargetFrameworks = targetFrameworks
            };
            testProject.AdditionalProperties["EnableSingleFileAnalyzer"] = "true";
            testProject.AdditionalProperties["CheckEolTargetFramework"] = "false"; // Silence warning about targeting EOL TFMs
            var testAsset = TestAssetsManager.CreateTestProject(testProject, identifier: targetFrameworks)
                .WithProjectChanges(AddTargetFrameworkAliases);

            var buildCommand = new BuildCommand(testAsset);
            var resultAssertion = buildCommand.Execute("/p:CheckEolTargetFramework=false")
                .Should().Pass();
            if (shouldWarn)
            {
                // Note: can't check for Strings.EnableSingleFileAnalyzerUnsupported because each line of
                // the message gets prefixed with a file path by MSBuild.
                resultAssertion
                    .And.HaveStdOutContaining($"warning NETSDK1211")
                    .And.HaveStdOutContaining($"<EnableSingleFileAnalyzer Condition=\"$([MSBuild]::IsTargetFrameworkCompatible('$(TargetFramework)', 'net8.0'))\">true</EnableSingleFileAnalyzer>");
            }
            else
            {
                resultAssertion.And.NotHaveStdOutContaining($"warning");
            }
        }

        private TestProject CreateTestProjectWithAnalyzerWarnings(string targetFramework, string projectName, bool isExecutable)
        {
            var testProject = new TestProject()
            {
                Name = projectName,
                TargetFrameworks = targetFramework,
                IsExe = isExecutable
            };

            testProject.SourceFiles[$"{projectName}.cs"] = @"
using System.Reflection;
using System.Diagnostics.CodeAnalysis;
class C
{
    static void Main()
    {
        var a = Assembly.LoadFrom(""/some/path/not/in/bundle"");
        _ = a.Location;
        _ = a.GetFiles();
        ProduceLinkerAnalysisWarning();
    }

    [RequiresUnreferencedCode(""Linker analysis warning"")]
    static void ProduceLinkerAnalysisWarning()
    {
    }
}";

            return testProject;
        }

        [TestMethod]
        [RequiresMSBuildVersion("16.8.0")]
        [DataRow("net6.0", false, IncludeDefault)]
        [DataRow("net6.0", false, IncludeNative)]
        [DataRow("net6.0", false, IncludeAllContent)]
        [DataRow("net6.0", true, IncludeDefault)]
        [DataRow("net6.0", true, IncludeNative)]
        [DataRow("net6.0", true, IncludeAllContent)]
        [DataRow(ToolsetInfo.CurrentTargetFramework, false, IncludeDefault)]
        [DataRow(ToolsetInfo.CurrentTargetFramework, false, IncludeNative)]
        [DataRow(ToolsetInfo.CurrentTargetFramework, false, IncludeAllContent)]
        [DataRow(ToolsetInfo.CurrentTargetFramework, true, IncludeDefault)]
        [DataRow(ToolsetInfo.CurrentTargetFramework, true, IncludeNative)]
        [DataRow(ToolsetInfo.CurrentTargetFramework, true, IncludeAllContent)]
        public void It_runs_single_file_apps(string targetFramework, bool selfContained, string bundleOption)
        {
            if (!EnvironmentInfo.SupportsTargetFramework(targetFramework))
            {
                return;
            }

            var testProject = new TestProject()
            {
                Name = "SingleFileTest",
                TargetFrameworks = targetFramework,
                IsExe = true,
            };
            testProject.AdditionalProperties.Add("SelfContained", $"{selfContained}");

            var testAsset = TestAssetsManager.CreateTestProject(
                testProject,
                identifier: targetFramework + "_" + selfContained + "_" + bundleOption);
            var publishCommand = new PublishCommand(testAsset);

            publishCommand.Execute(PublishSingleFile, RuntimeIdentifier, bundleOption)
                .Should()
                .Pass();

            var publishDir = GetPublishDirectory(publishCommand, targetFramework).FullName;
            var singleFilePath = Path.Combine(publishDir, $"{testProject.Name}{Constants.ExeSuffix}");

            var command = new RunExeCommand(Log, singleFilePath);
            command.Execute()
                .Should()
                .Pass()
                .And
                .HaveStdOutContaining("Hello World");
        }

        [TestMethod]
        [DataRow(null)]
        [DataRow(true)]
        [DataRow(false)]
        public void It_can_disable_cetcompat(bool? cetCompat)
        {
            string rid = "win-x64"; // CET compat support is currently only on Windows x64
            var testProject = new TestProject()
            {
                Name = "CetCompat",
                TargetFrameworks = ToolsetInfo.CurrentTargetFramework,
                RuntimeIdentifier = rid,
                IsExe = true,
            };
            if (cetCompat.HasValue)
            {
                testProject.AdditionalProperties.Add("CetCompat", cetCompat.ToString());
            }

            var binlogDestPath = Environment.GetEnvironmentVariable("HELIX_WORKITEM_UPLOAD_ROOT") is { } ciOutputRoot && Environment.GetEnvironmentVariable("HELIX_WORKITEM_ID") is { } helixGuid ?
                Path.Combine(ciOutputRoot, "binlog", helixGuid, $"{nameof(It_can_disable_cetcompat)}_{cetCompat?.ToString() ?? "null"}.binlog") :
                "./msbuild.binlog";


            var testAsset = TestAssetsManager.CreateTestProject(testProject, identifier: cetCompat.HasValue ? cetCompat.Value.ToString() : "default");
            var publishCommand = new PublishCommand(testAsset).WithWorkingDirectory(testAsset.Path) as PublishCommand;
            publishCommand.Execute(PublishSingleFile, "/bl:" + binlogDestPath)
                .Should()
                .Pass();

            DirectoryInfo publishDir = publishCommand.GetOutputDirectory(
                targetFramework: testProject.TargetFrameworks,
                runtimeIdentifier: rid);
            string singleFilePath = Path.Combine(publishDir.FullName, $"{testProject.Name}.exe");
            bool isCetCompatible = PeReaderUtils.IsCetCompatible(singleFilePath);

            // CetCompat not set : enabled
            // CetCompat = true  : enabled
            // CetCompat = false : disabled
            isCetCompatible.Should().Be(!cetCompat.HasValue || cetCompat.Value);
        }

        [TestMethod]
        [RequiresMSBuildVersion("16.8.0")]
        [DataRow(false)]
        [DataRow(true)]
        public void It_errors_when_including_symbols_targeting_net5(bool selfContained)
        {
            var testProject = new TestProject()
            {
                Name = "SingleFileTest",
                TargetFrameworks = ToolsetInfo.CurrentTargetFramework,
                IsExe = true,
            };
            testProject.AdditionalProperties.Add("SelfContained", $"{selfContained}");

            var testAsset = TestAssetsManager.CreateTestProject(testProject, identifier: selfContained.ToString());
            var publishCommand = new PublishCommand(testAsset);

            publishCommand.Execute(PublishSingleFile, RuntimeIdentifier, IncludePdb)
                .Should()
                .Fail()
                .And
                .HaveStdOutContaining(Strings.CannotIncludeSymbolsInSingleFile);
        }

        //  https://github.com/dotnet/sdk/issues/49665
        [TestMethod]
        [OSCondition(ConditionMode.Exclude, OperatingSystems.OSX)]
        public void It_errors_when_enabling_compression_targeting_net5()
        {
            var testProject = new TestProject()
            {
                Name = "SingleFileTest",
                TargetFrameworks = "net5.0",
                IsExe = true,
            };

            testProject.AdditionalProperties.Add("EnableCompressionInSingleFile", "true");

            var testAsset = TestAssetsManager.CreateTestProject(testProject);
            var publishCommand = new PublishCommand(testAsset);

            publishCommand.Execute(PublishSingleFile, RuntimeIdentifier)
                .Should()
                .Fail()
                .And
                .HaveStdOutContaining(Strings.CompressionInSingleFileRequires60);
        }

        [TestMethod]
        [RequiresMSBuildVersion("17.0.0.32901")]
        public void It_errors_when_enabling_compression_without_selfcontained()
        {
            var testProject = new TestProject()
            {
                Name = "SingleFileTest",
                TargetFrameworks = ToolsetInfo.CurrentTargetFramework,
                IsExe = true,
            };

            // SingleFile implies self-contained so we need to explicitly disable it to test this case.
            testProject.AdditionalProperties.Add("SelfContained", "false");
            testProject.AdditionalProperties.Add("EnableCompressionInSingleFile", "true");

            var testAsset = TestAssetsManager.CreateTestProject(testProject);
            var publishCommand = new PublishCommand(testAsset);

            publishCommand.Execute(PublishSingleFile, RuntimeIdentifier)
                .Should()
                .Fail()
                .And
                .HaveStdOutContaining(Strings.CompressionInSingleFileRequiresSelfContained);
        }

        [TestMethod]
        [RequiresMSBuildVersion("17.0.0.32901")]
        public void It_compresses_single_file_as_directed()
        {
            var testProject = new TestProject()
            {
                Name = "SingleFileTest",
                TargetFrameworks = ToolsetInfo.CurrentTargetFramework,
                IsExe = true,
            };

            var testAsset = TestAssetsManager.CreateTestProject(testProject);
            var publishCommand = new PublishCommand(testAsset);
            var singleFilePath = Path.Combine(GetPublishDirectory(publishCommand, ToolsetInfo.CurrentTargetFramework).FullName, $"SingleFileTest{Constants.ExeSuffix}");

            publishCommand
                .Execute(PublishSingleFile, RuntimeIdentifier, IncludeNative, "/p:SelfContained=true", "/p:EnableCompressionInSingleFile=false")
                .Should()
                .Pass();
            var uncompressedSize = new FileInfo(singleFilePath).Length;

            WaitForUtcNowToAdvance();

            publishCommand
                .Execute(PublishSingleFile, RuntimeIdentifier, IncludeNative, "/p:SelfContained=true", "/p:EnableCompressionInSingleFile=true")
                .Should()
                .Pass();
            var compressedSize = new FileInfo(singleFilePath).Length;

            uncompressedSize.Should().BeGreaterThan(compressedSize);
        }

        [TestMethod]
        [RequiresMSBuildVersion("17.0.0.32901")]
        public void It_does_not_compress_single_file_by_default()
        {
            var testProject = new TestProject()
            {
                Name = "SingleFileTest",
                TargetFrameworks = ToolsetInfo.CurrentTargetFramework,
                IsExe = true,
            };

            var testAsset = TestAssetsManager.CreateTestProject(testProject);
            var publishCommand = new PublishCommand(testAsset);
            var singleFilePath = Path.Combine(GetPublishDirectory(publishCommand, ToolsetInfo.CurrentTargetFramework).FullName, $"SingleFileTest{Constants.ExeSuffix}");

            publishCommand
                .Execute(PublishSingleFile, RuntimeIdentifier, IncludeNative, "/p:EnableCompressionInSingleFile=false")
                .Should()
                .Pass();
            var uncompressedSize = new FileInfo(singleFilePath).Length;

            WaitForUtcNowToAdvance();

            publishCommand
                .Execute(PublishSingleFile, RuntimeIdentifier, IncludeNative)
                .Should()
                .Pass();
            var compressedSize = new FileInfo(singleFilePath).Length;

            uncompressedSize.Should().Be(compressedSize);
        }

        [TestMethod]
        [RequiresMSBuildVersion("17.0.0.32901")]
        public void User_can_get_bundle_info_before_bundling()
        {
            var testProject = new TestProject()
            {
                Name = "SingleFileTest",
                TargetFrameworks = ToolsetInfo.CurrentTargetFramework,
                IsExe = true,
            };
            testProject.AdditionalProperties.Add("SelfContained", "true");

            var testAsset = TestAssetsManager.CreateTestProject(testProject)
                .WithProjectChanges(project => VerifyPrepareForBundle(project));

            var publishCommand = new PublishCommand(testAsset);
            var singleFilePath = Path.Combine(GetPublishDirectory(publishCommand, ToolsetInfo.CurrentTargetFramework).FullName, $"SingleFileTest{Constants.ExeSuffix}");

            publishCommand
                .Execute(PublishSingleFile, RuntimeIdentifier)
                .Should()
                .Pass();

            var command = new RunExeCommand(Log, singleFilePath);
            command.Execute()
                .Should()
                .Pass()
                .And
                .HaveStdOutContaining("Hello World");

            static void VerifyPrepareForBundle(XDocument project)
            {
                var ns = project.Root.Name.Namespace;
                var targetName = "CheckPrepareForBundleData";

                var target = new XElement(ns + "Target",
                        new XAttribute("Name", targetName),
                        new XAttribute("BeforeTargets", "GenerateSingleFileBundle"),
                        new XAttribute("DependsOnTargets", "PrepareForBundle"));

                project.Root.Add(target);

                //     <Error Condition = "'@(FilesToBundle->AnyHaveMetadataValue('RelativePath', 'System.Private.CoreLib.dll'))' != 'true'" Text="System.Private.CoreLib.dll is not in FilesToBundle list">
                target.Add(
                    new XElement(ns + "Error",
                        new XAttribute("Condition", "'@(FilesToBundle->AnyHaveMetadataValue('RelativePath', 'System.Private.CoreLib.dll'))' != 'true'"),
                        new XAttribute("Text", "System.Private.CoreLib.dll is not in FilesToBundle list")));


                var host = $"SingleFileTest{Constants.ExeSuffix}";

                //     <Error Condition="'$(AppHostFile)' != 'SingleFileTest.exe'" Text="AppHostFile expected to be: 'SingleFileTest.exe' actually: '$(AppHostFile)'" />
                target.Add(
                    new XElement(ns + "Error",
                        new XAttribute("Condition", $"'$(AppHostFile)' != '{host}'"),
                        new XAttribute("Text", $"AppHostFile expected to be: '{host}' actually: '$(AppHostFile)'")));
            }
        }

        [TestMethod]
        [RequiresMSBuildVersion("17.0.0.32901")]
        public void User_can_move_file_before_bundling()
        {
            var testProject = new TestProject()
            {
                Name = "SingleFileTest",
                TargetFrameworks = ToolsetInfo.CurrentTargetFramework,
                IsExe = true,
            };
            testProject.AdditionalProperties.Add("SelfContained", "true");

            var testAsset = TestAssetsManager.CreateTestProject(testProject)
                .WithProjectChanges(project => VerifyPrepareForBundle(project));

            var publishCommand = new PublishCommand(testAsset);

            publishCommand
                .Execute(PublishSingleFile, RuntimeIdentifier)
                .Should()
                .Pass();

            static void VerifyPrepareForBundle(XDocument project)
            {
                var ns = project.Root.Name.Namespace;
                var targetName = "CheckPrepareForBundleData";

                var target = new XElement(ns + "Target",
                        new XAttribute("Name", targetName),
                        new XAttribute("BeforeTargets", "GenerateSingleFileBundle"),
                        new XAttribute("DependsOnTargets", "PrepareForBundle"));

                project.Root.Add(target);

                // Rename SingleFileTest.dll --> SingleFileTest.dll.renamed
                //
                //     <Move
                //         SourceFiles="@(FilesToBundle)"
                //         DestinationFiles="@(FilesToBundle->'%(FullPath).renamed')"
                //         Condition = "'%(FilesToBundle.RelativePath)' == 'SingleFileTest.dll'" />

                target.Add(
                    new XElement(ns + "Move",
                        new XAttribute("SourceFiles", "@(FilesToBundle)"),
                        new XAttribute("DestinationFiles", "@(FilesToBundle->'%(FullPath).renamed')"),
                        new XAttribute("Condition", "'%(FilesToBundle.RelativePath)' == 'SingleFileTest.dll'")));

                // Modify the FilesToBundle to not have SingleFileTest.dll, so that publish could pass.
                //
                //         <ItemGroup>
                //              <FilesToBundle Remove="@(FilesToBundle)"
                //              Condition="'%(FilesToBundle.RelativePath)' == 'SingleFileTest.dll'" />
                //         </ItemGroup >
                //

                target.Add(
                    new XElement(ns + "ItemGroup",
                        new XElement(ns + "FilesToBundle",
                            new XAttribute("Remove", "@(FilesToBundle)"),
                            new XAttribute("Condition", "'%(FilesToBundle.RelativePath)' == 'SingleFileTest.dll'"))));
            }
        }

        [TestMethod]
        public void Targets_before_PrepareForBundle_can_change_bundle_inputs()
        {
            var testProject = new TestProject()
            {
                Name = "SingleFileTest",
                TargetFrameworks = ToolsetInfo.CurrentTargetFramework,
                IsExe = true,
            };
            testProject.AdditionalProperties.Add("SelfContained", "true");

            var testAsset = TestAssetsManager.CreateTestProject(testProject)
                .WithProjectChanges(project =>
                {
                    var ns = project.Root.Name.Namespace;
                    project.Root.Add(
                        new XElement(ns + "Target",
                            new XAttribute("Name", "ChangeBundleInputs"),
                            new XAttribute("BeforeTargets", "PrepareForBundle"),
                            new XElement(ns + "Error",
                                new XAttribute("Condition", "'@(ResolvedFileToPublish->AnyHaveMetadataValue('RelativePath', 'SingleFileTest.dll'))' != 'true'"),
                                new XAttribute("Text", "SingleFileTest.dll is not in ResolvedFileToPublish")),
                            new XElement(ns + "ItemGroup",
                                new XElement(ns + "ResolvedFileToPublish",
                                    new XAttribute("Include", "$(MSBuildProjectDirectory)/native.dll"),
                                    new XElement(ns + "RelativePath", "native.dll")))));
                });

            string projectDir = Path.Combine(testAsset.Path, testProject.Name);
            File.Copy(SdkTestContext.Current.ToolsetUnderTest.DotNetHostPath, Path.Combine(projectDir, "native.dll"), overwrite: true);

            var publishCommand = new PublishCommand(testAsset);
            publishCommand
                .Execute(PublishSingleFile, RuntimeIdentifier)
                .Should()
                .Pass()
                .And
                .NotHaveStdOutContaining("NETSDK1236");

            var publishDir = GetPublishDirectory(publishCommand, ToolsetInfo.CurrentTargetFramework).FullName;
            File.Exists(Path.Combine(publishDir, "native.dll")).Should().BeTrue();
        }

        [TestMethod]
        public void It_publishes_the_native_input_replaced_by_a_signing_target()
        {
            var testProject = new TestProject()
            {
                Name = "SingleFileSigning",
                TargetFrameworks = ToolsetInfo.CurrentTargetFramework,
                IsExe = true,
            };
            testProject.AdditionalProperties.Add("SelfContained", "true");

            var testAsset = TestAssetsManager.CreateTestProject(testProject)
                .WithProjectChanges(project =>
                {
                    var ns = project.Root.Name.Namespace;
                    project.Root.Add(
                        new XElement(ns + "ItemGroup",
                            new XElement(ns + "None",
                                new XAttribute("Update", "native.dll"),
                                new XAttribute("CopyToPublishDirectory", "IfDifferent"))),
                        new XElement(ns + "Target",
                            new XAttribute("Name", "ReplaceWithSignedInput"),
                            new XAttribute("BeforeTargets", "GenerateSingleFileBundle"),
                            new XElement(ns + "ItemGroup",
                                new XElement(ns + "_UnsignedInput",
                                    new XAttribute("Include", "@(FilesToBundle)"),
                                    new XAttribute("Condition", "'%(FilesToBundle.RelativePath)' == 'native.dll'")),
                                new XElement(ns + "FilesToBundle", new XAttribute("Remove", "@(_UnsignedInput)")),
                                new XElement(ns + "FilesToBundle",
                                    new XAttribute("Include", "@(_UnsignedInput->'$(SignedInput)')"),
                                    new XAttribute("RelativePath", "$(SignedDestination)")))));
                });

            string projectDir = Path.Combine(testAsset.Path, testProject.Name);
            byte[] nativeBytes = File.ReadAllBytes(SdkTestContext.Current.ToolsetUnderTest.DotNetHostPath);
            File.WriteAllBytes(Path.Combine(projectDir, "native.dll"), nativeBytes);
            byte[] signedBytes = [.. nativeBytes, 1];
            byte[] olderSignedBytes = [.. nativeBytes, 2];
            File.WriteAllBytes(Path.Combine(projectDir, "signed.dll"), signedBytes);
            string olderSignedPath = Path.Combine(projectDir, "older-signed.dll");
            File.WriteAllBytes(olderSignedPath, olderSignedBytes);
            File.SetLastWriteTimeUtc(olderSignedPath, File.GetLastWriteTimeUtc(Path.Combine(projectDir, "signed.dll")).AddDays(-1));

            var publish = new PublishCommand(testAsset);
            string publishDir = GetPublishDirectory(publish).FullName;
            string bundlePath = Path.Combine(publishDir, $"{testProject.Name}{Constants.ExeSuffix}");
            string loosePath = Path.Combine(publishDir, "native.dll");

            void Publish(string input, string destination = "native.dll") =>
                publish.Execute(PublishSingleFile, RuntimeIdentifier, $"/p:SignedInput={input}", $"/p:SignedDestination={destination}")
                    .Should().Pass().And.NotHaveStdOutContaining("NETSDK1236");

            Publish("signed.dll");
            File.ReadAllBytes(loosePath).Should().Equal(signedBytes);

            DateTime bundleWriteTime = File.GetLastWriteTimeUtc(bundlePath);
            WaitForUtcNowToAdvance();
            Publish("signed.dll");
            File.GetLastWriteTimeUtc(bundlePath).Should().Be(bundleWriteTime);
            File.ReadAllBytes(loosePath).Should().Equal(signedBytes);

            Publish("older-signed.dll");
            File.GetLastWriteTimeUtc(bundlePath).Should().BeAfter(bundleWriteTime);
            File.ReadAllBytes(loosePath).Should().Equal(olderSignedBytes);

            bundleWriteTime = File.GetLastWriteTimeUtc(bundlePath);
            WaitForUtcNowToAdvance();
            Publish("older-signed.dll", "renamed.dll");
            File.GetLastWriteTimeUtc(bundlePath).Should().BeAfter(bundleWriteTime);
            File.Exists(loosePath).Should().BeFalse();
            File.ReadAllBytes(Path.Combine(publishDir, "renamed.dll")).Should().Equal(olderSignedBytes);
        }

        [TestMethod]
        public void It_preserves_native_dependencies_on_subsequent_publish()
        {
            // This test validates the fix for https://github.com/dotnet/sdk/issues/52151
            // Native DLLs should remain in the publish directory on subsequent runs even when
            // the single-file bundle is skipped due to incrementality
            var testProject = new TestProject()
            {
                Name = "SingleFileWithNative",
                TargetFrameworks = ToolsetInfo.CurrentTargetFramework,
                IsExe = true,
            };
            testProject.AdditionalProperties.Add("SelfContained", "true");
            // Add a package with a native dependency
            testProject.PackageReferences.Add(new TestPackageReference("Microsoft.Data.Sqlite", "9.0.8"));

            var testAsset = TestAssetsManager.CreateTestProject(testProject);
            var publishCommand = new PublishCommand(testAsset);

            // First publish
            publishCommand
                .Execute(PublishSingleFile, RuntimeIdentifier)
                .Should()
                .Pass();

            var publishDir = GetPublishDirectory(publishCommand, ToolsetInfo.CurrentTargetFramework).FullName;
            var singleFilePath = Path.Combine(publishDir, $"{testProject.Name}{Constants.ExeSuffix}");
            var nativeDll = GetNativeDll("e_sqlite3");
            var nativeDllPath = Path.Combine(publishDir, nativeDll);

            // Verify the native DLL exists after first publish
            File.Exists(nativeDllPath).Should().BeTrue($"Native DLL {nativeDll} should exist after first publish");

            WaitForUtcNowToAdvance();

            // Second publish (incremental - bundle should be skipped)
            publishCommand
                .Execute(PublishSingleFile, RuntimeIdentifier)
                .Should()
                .Pass();

            // Verify the native DLL still exists after second publish
            File.Exists(nativeDllPath).Should().BeTrue($"Native DLL {nativeDll} should still exist after second incremental publish");

            // Verify the single file bundle was not rebuilt (incrementality worked)
            var bundleWriteTime = File.GetLastWriteTimeUtc(singleFilePath);
            WaitForUtcNowToAdvance();

            // Third publish to confirm incrementality
            publishCommand
                .Execute(PublishSingleFile, RuntimeIdentifier)
                .Should()
                .Pass();

            var bundleWriteTime2 = File.GetLastWriteTimeUtc(singleFilePath);
            bundleWriteTime2.Should().Be(bundleWriteTime, "Bundle should not be rebuilt when inputs haven't changed");

            // And the native DLL should STILL be there
            File.Exists(nativeDllPath).Should().BeTrue($"Native DLL {nativeDll} should persist across multiple incremental publishes");
        }

        [TestMethod]
        [DataRow(false, false)]
        [DataRow(true, false)]
        [DataRow(true, true)]
        public void It_classifies_content_by_file_contents_for_single_file_publish(bool includeNative, bool includeAllContent)
        {
            var testProject = new TestProject()
            {
                Name = "SingleFileWithContent",
                TargetFrameworks = ToolsetInfo.CurrentTargetFramework,
                IsExe = true,
            };
            testProject.AdditionalProperties.Add("SelfContained", "true");
            testProject.PackageReferences.Add(new TestPackageReference("Microsoft.Data.Sqlite", "9.0.8"));

            var testAsset = TestAssetsManager.CreateTestProject(testProject, identifier: $"{includeNative}_{includeAllContent}");
            var publishCommand = new PublishCommand(testAsset);
            publishCommand.Execute(PublishSingleFile, RuntimeIdentifier).Should().Pass();

            string publishDir = GetPublishDirectory(publishCommand).FullName;
            string projectDir = Path.Combine(testAsset.Path, testProject.Name);
            string contentDir = Path.Combine(projectDir, "Redist");
            Directory.CreateDirectory(contentDir);
            byte[] nativeContents = File.ReadAllBytes(Path.Combine(publishDir, GetNativeDll("e_sqlite3")));
            File.WriteAllBytes(Path.Combine(contentDir, "native.dll"), nativeContents);
            File.WriteAllBytes(Path.Combine(contentDir, "explicit.dll"), nativeContents);
            const string textContent = "single-file content with a misleading extension";
            File.WriteAllText(Path.Combine(contentDir, "content.dll"), textContent);
            const string manifestContent = "native asset metadata on non-native content";
            File.WriteAllText(Path.Combine(contentDir, "native-asset.manifest"), manifestContent);

            testAsset.WithProjectChanges(project =>
            {
                var ns = project.Root.Name.Namespace;
                project.Root.Add(
                    new XElement(ns + "ItemGroup",
                        new XElement(ns + "None",
                            new XAttribute("Update", @"Redist\native.dll;Redist\content.dll;Redist\native-asset.manifest"),
                            new XAttribute("Condition", "'$(IncludeTestContent)' != 'false'"),
                            new XAttribute("CopyToPublishDirectory", "PreserveNewest")),
                        new XElement(ns + "None",
                            new XAttribute("Update", @"Redist\explicit.dll"),
                            new XAttribute("CopyToPublishDirectory", "PreserveNewest"),
                            new XAttribute("ExcludeFromSingleFile", "true"))),
                    new XElement(ns + "Target",
                        new XAttribute("Name", "MarkManifestAsNative"),
                        new XAttribute("AfterTargets", "ComputeResolvedFilesToPublishList"),
                        new XElement(ns + "ItemGroup",
                            new XElement(ns + "ResolvedFileToPublish",
                                new XAttribute("Update", "@(ResolvedFileToPublish)"),
                                new XAttribute("Condition", "'%(ResolvedFileToPublish.Filename)%(ResolvedFileToPublish.Extension)' == 'native-asset.manifest'"),
                                new XAttribute("AssetType", "native")))));
            });

            string[] args =
            [
                PublishSingleFile,
                RuntimeIdentifier,
                $"/p:IncludeNativeLibrariesForSelfExtract={includeNative}",
                $"/p:IncludeAllContentForSelfExtract={includeAllContent}",
                "/p:EnableCompressionInSingleFile=false"
            ];
            publishCommand.Execute(args).Should().Pass().And.NotHaveStdOutContaining("NETSDK1236");

            string nativePath = Path.Combine(publishDir, "Redist", "native.dll");
            string contentPath = Path.Combine(publishDir, "Redist", "content.dll");
            string manifestPath = Path.Combine(publishDir, "Redist", "native-asset.manifest");
            string explicitPath = Path.Combine(publishDir, "Redist", "explicit.dll");
            string bundlePath = Path.Combine(publishDir, $"{testProject.Name}{Constants.ExeSuffix}");

            File.Exists(nativePath).Should().Be(!includeNative);
            File.Exists(contentPath).Should().Be(!includeAllContent);
            File.Exists(manifestPath).Should().Be(!includeAllContent);
            File.ReadAllBytes(explicitPath).Should().Equal(nativeContents);
            if (!includeNative)
            {
                File.ReadAllBytes(nativePath).Should().Equal(nativeContents);
            }
            if (!includeAllContent)
            {
                File.ReadAllText(contentPath).Should().Be(textContent);
                File.ReadAllText(manifestPath).Should().Be(manifestContent);
            }

            byte[] bundle = File.ReadAllBytes(bundlePath);
            (bundle.AsSpan().IndexOf(nativeContents) >= 0).Should().Be(includeNative);
            (bundle.AsSpan().IndexOf(System.Text.Encoding.UTF8.GetBytes("Redist/native.dll")) >= 0).Should().Be(includeNative);
            (bundle.AsSpan().IndexOf(System.Text.Encoding.UTF8.GetBytes(textContent)) >= 0).Should().Be(includeAllContent);
            (bundle.AsSpan().IndexOf(System.Text.Encoding.UTF8.GetBytes(manifestContent)) >= 0).Should().Be(includeAllContent);
            new RunExeCommand(Log, bundlePath).Execute().Should().Pass().And.HaveStdOutContaining("Hello World");

            DateTime bundleWriteTime = File.GetLastWriteTimeUtc(bundlePath);
            WaitForUtcNowToAdvance();
            publishCommand.Execute(args).Should().Pass().And.NotHaveStdOutContaining("NETSDK1236");
            File.GetLastWriteTimeUtc(bundlePath).Should().Be(bundleWriteTime);
            File.Exists(nativePath).Should().Be(!includeNative);
            File.Exists(contentPath).Should().Be(!includeAllContent);
            File.Exists(manifestPath).Should().Be(!includeAllContent);
            File.ReadAllBytes(explicitPath).Should().Equal(nativeContents);

            if (!includeNative)
            {
                publishCommand.Execute(args.Concat(["/p:IncludeTestContent=false"]).ToArray())
                    .Should().Pass().And.NotHaveStdOutContaining("NETSDK1236");
                File.Exists(nativePath).Should().BeFalse();
                File.Exists(contentPath).Should().BeFalse();
                File.Exists(manifestPath).Should().BeFalse();
                File.Exists(explicitPath).Should().BeTrue();
            }
        }

        [TestMethod]
        [DataRow("osx-x64", true)]
        [DataRow("osx-arm64", true)]
        [DataRow("osx-x64", false)]
        [DataRow("osx-arm64", false)]
        [DataRow("osx-x64", null)]
        [DataRow("osx-arm64", null)]
        public void It_codesigns_an_app_targeting_osx(string rid, bool? enableMacOSCodeSign)
        {
            const bool CodesignsByDefault = true;
            var targetFramework = ToolsetInfo.CurrentTargetFramework;
            var testProject = new TestProject()
            {
                Name = "SingleFileTest",
                TargetFrameworks = targetFramework,
                IsExe = true,
            };
            testProject.AdditionalProperties.Add("SelfContained", "true");

            var testAsset = TestAssetsManager.CreateTestProject(
                testProject,
                identifier: $"{rid}_{enableMacOSCodeSign}");
            var publishCommand = new PublishCommand(testAsset).WithWorkingDirectory(testAsset.TestRoot) as PublishCommand;

            List<string> publishArgs = new List<string>(3)
            {
                PublishSingleFile,
                $"/p:RuntimeIdentifier={rid}",
                this.BinLogArgument([nameof(rid), rid, nameof(enableMacOSCodeSign), enableMacOSCodeSign?.ToString() ?? "null"])
            };
            if (enableMacOSCodeSign.HasValue)
            {
                publishArgs.Add($"/p:_EnableMacOSCodeSign={enableMacOSCodeSign.Value}");
            }

            publishCommand.Execute(publishArgs)
                .Should()
                .Pass();

            var publishDir = GetPublishDirectory(publishCommand, targetFramework, runtimeIdentifier: rid).FullName;
            var singleFilePath = Path.Combine(publishDir, testProject.Name);

            bool shouldBeSigned = enableMacOSCodeSign ?? CodesignsByDefault;

            MachOSignature.HasMachOSignatureLoadCommand(new FileInfo(singleFilePath))
                .Should()
                .Be(shouldBeSigned, $"The app host should {(shouldBeSigned ? "" : "not ")}have a Mach-O signature load command.");
            if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            {
                MachOSignature.HasValidMachOSignature(new FileInfo(singleFilePath), Log)
                    .Should()
                    .Be(shouldBeSigned, $"The app host should {(shouldBeSigned ? "" : "not ")}have a valid Mach-O signature for {rid}.");
            }
        }

        [TestMethod]
        public void It_succeeds_when_xml_docs_generated_but_not_copied_to_output()
        {
            // Regression test: PublishSingleFile fails when GenerateDocumentationFile=true and
            // CopyDocumentationFileToOutputDirectory=false because the doc file
            // never exists in the output dir (bin/), yet was being added to the
            // publish list using the bin/ path.
            var testProject = new TestProject()
            {
                Name = "SingleFileWithDocXml",
                TargetFrameworks = ToolsetInfo.CurrentTargetFramework,
                IsExe = true,
            };
            testProject.AdditionalProperties["GenerateDocumentationFile"] = "true";
            testProject.AdditionalProperties["CopyDocumentationFileToOutputDirectory"] = "false";

            var testAsset = TestAssetsManager.CreateTestProject(testProject);
            var publishCommand = new PublishCommand(testAsset);

            publishCommand
                .Execute(PublishSingleFile, RuntimeIdentifier)
                .Should()
                .Pass();

            // The XML doc file should NOT be in the publish output since
            // CopyDocumentationFileToOutputDirectory=false.
            GetPublishDirectory(publishCommand, ToolsetInfo.CurrentTargetFramework)
                .Should()
                .NotHaveFile($"{testProject.Name}.xml");
        }
    }
}
