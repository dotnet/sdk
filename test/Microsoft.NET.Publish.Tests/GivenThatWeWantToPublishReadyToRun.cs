// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#nullable disable

using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.CompilerServices;
using Microsoft.NET.Build.Tasks;
using NuGet.Frameworks;

namespace Microsoft.NET.Publish.Tests
{
    [TestClass]
    public class GivenThatWeWantToPublishReadyToRun : SdkTest
    {
        [TestMethod]
        [RequiresMSBuildVersion("17.0.0.32901")]
        [DataRow("netcoreapp3.0")]
        [DataRow("net5.0")]
        [DataRow(ToolsetInfo.CurrentTargetFramework)]
        public void It_only_runs_readytorun_compiler_when_switch_is_enabled(string targetFramework)
        {
            if (targetFramework != ToolsetInfo.CurrentTargetFramework &&
                RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            {
                //  https://github.com/dotnet/sdk/issues/49665
                return;
            }

            var projectName = "CrossgenTest1";

            var testProject = CreateTestProjectForR2RTesting(
                targetFramework,
                projectName,
                "ClassLib");

            var testProjectInstance = TestAssetsManager.CreateTestProject(testProject, identifier: targetFramework);

            var publishCommand = new PublishCommand(testProjectInstance);
            publishCommand.Execute().Should().Pass();

            DirectoryInfo publishDirectory = publishCommand.GetOutputDirectory(
                targetFramework,
                "Debug",
                testProject.RuntimeIdentifier);

            DoesImageHaveR2RInfo(Path.Combine(publishDirectory.FullName, $"{projectName}.dll")).Should().BeFalse();
            DoesImageHaveR2RInfo(Path.Combine(publishDirectory.FullName, "ClassLib.dll")).Should().BeFalse();

            publishDirectory.Should().HaveFile("System.Private.CoreLib.dll"); // self-contained
        }

        [TestMethod]
        [RequiresMSBuildVersion("17.0.0.32901")]
        [DataRow(ToolsetInfo.CurrentTargetFramework)]
        public void It_creates_readytorun_images_for_all_assemblies_except_excluded_ones(string targetFramework)
        {
            var projectName = "CrossgenTest2";

            var testProject = CreateTestProjectForR2RTesting(
                targetFramework,
                projectName,
                "ClassLib");

            testProject.AdditionalProperties["PublishReadyToRun"] = "True";
            testProject.SelfContained = "True";
            testProject.AddItem("PublishReadyToRunExclude", "Include", "Classlib.dll");

            var testProjectInstance = TestAssetsManager.CreateTestProject(testProject, identifier: targetFramework);

            var publishCommand = new PublishCommand(testProjectInstance);
            publishCommand.Execute().Should().Pass();

            DirectoryInfo publishDirectory = publishCommand.GetOutputDirectory(
                targetFramework,
                "Debug",
                testProject.RuntimeIdentifier);

            var mainProjectDll = Path.Combine(publishDirectory.FullName, $"{projectName}.dll");
            var classLibDll = Path.Combine(publishDirectory.FullName, $"ClassLib.dll");

            if (!RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            {
                NuGetFramework framework = NuGetFramework.Parse(targetFramework);

                publishDirectory.Should().NotHaveFiles(new[] {
                    GetPDBFileName(mainProjectDll, framework, testProject.RuntimeIdentifier),
                    GetPDBFileName(classLibDll, framework, testProject.RuntimeIdentifier),
                });
            }

            DoesImageHaveR2RInfo(mainProjectDll).Should().BeTrue();
            DoesImageHaveR2RInfo(classLibDll).Should().BeFalse();

            publishDirectory.Should().HaveFile("System.Private.CoreLib.dll"); // self-contained
        }

        [TestMethod]
        [RequiresMSBuildVersion("17.0.0.32901")]
        [DataRow(ToolsetInfo.CurrentTargetFramework)]
        public void It_creates_readytorun_symbols_when_switch_is_used(string targetFramework)
        {
            TestProjectPublishing_Internal("CrossgenTest3", targetFramework, emitNativeSymbols: true, composite: false, identifier: targetFramework);
        }

        [TestMethod]
        [RequiresMSBuildVersion("17.0.0.32901")]
        [DataRow(ToolsetInfo.CurrentTargetFramework)]
        public void It_supports_framework_dependent_publishing(string targetFramework)
        {
            TestProjectPublishing_Internal("FrameworkDependent", targetFramework, isSelfContained: false, composite: false, emitNativeSymbols: true, identifier: targetFramework);
        }

        //  https://github.com/dotnet/sdk/issues/49665
        [TestMethod]
        [OSCondition(ConditionMode.Exclude, OperatingSystems.OSX)]
        [DataRow("netcoreapp3.0")]
        [DataRow("net5.0")]
        [DataRow(ToolsetInfo.CurrentTargetFramework)]
        public void It_does_not_support_cross_platform_readytorun_compilation(string targetFramework)
        {
            var ridToUse = EnvironmentInfo.GetCompatibleRid(targetFramework);
            int separator = ridToUse.LastIndexOf('-');

            string platform = ridToUse.Substring(0, separator).ToLowerInvariant();
            string architectureStr = ridToUse.Substring(separator + 1).ToLowerInvariant();

            var testProject = new TestProject()
            {
                Name = "FailingToCrossgen",
                TargetFrameworks = "netcoreapp3.0",
                IsExe = true,
            };

            if (platform.Contains("win"))
            {
                testProject.RuntimeIdentifier = $"linux-{architectureStr}";
            }
            else if ((platform.Contains("linux") || platform.Contains("freebsd") || platform.Contains("ubuntu")) && !platform.Contains("linux-musl"))
            {
                testProject.RuntimeIdentifier = $"linux-musl-{architectureStr}";
            }
            else if (platform.Contains("linux-musl") || platform.Contains("alpine"))
            {
                testProject.RuntimeIdentifier = $"linux-{architectureStr}";
            }
            else if (platform.Contains("osx"))
            {
                testProject.RuntimeIdentifier = $"win-{architectureStr}";
            }
            else if (platform.Contains("rhel.6"))
            {
                testProject.RuntimeIdentifier = $"linux-{architectureStr}";
            }
            else
            {
                return;
            }

            testProject.AdditionalProperties["PublishReadyToRun"] = "True";

            var testProjectInstance = TestAssetsManager.CreateTestProject(testProject, identifier: targetFramework);

            var publishCommand = new PublishCommand(testProjectInstance);

            publishCommand.Execute()
                .Should()
                .Fail()
                .And.HaveStdOutContainingIgnoreCase("NETSDK1095");
        }

        //  https://github.com/dotnet/sdk/issues/49665
        //   error : NETSDK1056: Project is targeting runtime 'osx-arm64' but did not resolve any runtime-specific packages. This runtime may not be supported by the target framework.
        [TestMethod]
        [OSCondition(ConditionMode.Exclude, OperatingSystems.OSX)]
        public void It_warns_when_targetting_netcoreapp_2_x_readytorun()
        {
            var testProject = new TestProject()
            {
                Name = "ConsoleApp",
                TargetFrameworks = "netcoreapp2.2",
                IsExe = true,
            };

            var testAsset = TestAssetsManager.CreateTestProject(testProject);

            var publishCommand = new PublishCommand(testAsset);

            publishCommand.Execute($"/p:PublishReadyToRun=true",
                                   $"/p:RuntimeIdentifier={RuntimeInformation.RuntimeIdentifier}")
                .Should()
                .Pass()
                .And
                .HaveStdOutContaining(Strings.PublishReadyToRunRequiresVersion30);
        }

        [TestMethod]
        [RequiresMSBuildVersion("17.0.0.32901")]
        [DataRow(ToolsetInfo.CurrentTargetFramework)]
        public void It_can_publish_readytorun_for_library_projects(string targetFramework)
        {
            TestProjectPublishing_Internal("LibraryProject1", targetFramework, isSelfContained: false, composite: false, makeExeProject: false, identifier: targetFramework);
        }

        [TestMethod]
        [RequiresMSBuildVersion("17.0.0.32901")]
        [DataRow(ToolsetInfo.CurrentTargetFramework)]
        public void It_can_publish_readytorun_for_selfcontained_library_projects(string targetFramework)
        {
            TestProjectPublishing_Internal("LibraryProject2", targetFramework, isSelfContained: true, composite: true, makeExeProject: false, identifier: targetFramework);
        }

        [TestMethod]
        [RequiresMSBuildVersion("17.0.0.32901")]
        [DataRow("net6.0")]
        [DataRow(ToolsetInfo.CurrentTargetFramework)]
        public void It_can_publish_readytorun_using_crossgen2(string targetFramework)
        {
            // In .NET 5 Crossgen2 supported Linux/Windows x64 only
            if (targetFramework == "net5.0" &&
                (RuntimeInformation.IsOSPlatform(OSPlatform.OSX) || RuntimeInformation.OSArchitecture != Architecture.X64))
                return;

            TestProjectPublishing_Internal("Crossgen2TestApp", targetFramework, isSelfContained: true, emitNativeSymbols: true, useCrossgen2: true, composite: false, identifier: targetFramework);
        }

        [TestMethod]
        [RequiresMSBuildVersion("17.0.0.32901")]
        [DataRow("net6.0")]
        [DataRow(ToolsetInfo.CurrentTargetFramework)]
        public void It_can_publish_readytorun_using_crossgen2_composite_mode(string targetFramework)
        {
            // In .NET 5 Crossgen2 supported Linux/Windows x64 only
            if (targetFramework == "net5.0" &&
                (RuntimeInformation.IsOSPlatform(OSPlatform.OSX) || RuntimeInformation.OSArchitecture != Architecture.X64))
                return;

            TestProjectPublishing_Internal("Crossgen2TestApp", targetFramework, isSelfContained: true, emitNativeSymbols: false, useCrossgen2: true, composite: true, identifier: targetFramework);
        }

        [TestMethod]
        [RequiresMSBuildVersion("17.0.0.32901")]
        [DataRow(ToolsetInfo.CurrentTargetFramework)]
        public void It_can_publish_readytorun_composite_with_subdirectory_relative_path(string targetFramework)
        {
            // When a target rewrites the RelativePath of the published assemblies to include a subdirectory,
            // composite ReadyToRun publishing used to fail because the SDK looked for the crossgen2 component
            // output under that subdirectory even though crossgen2 emits the components flat into the composite
            // output directory.
            var projectName = "Crossgen2SubdirApp";

            var testProject = CreateTestProjectForR2RTesting(
                targetFramework,
                projectName,
                "ClassLib");

            testProject.AdditionalProperties["PublishReadyToRun"] = "True";
            testProject.AdditionalProperties["PublishReadyToRunUseCrossgen2"] = "True";
            testProject.AdditionalProperties["PublishReadyToRunComposite"] = "True";
            testProject.SelfContained = "True";

            var testProjectInstance = TestAssetsManager.CreateTestProject(testProject, identifier: targetFramework)
                .WithProjectChanges(project =>
                {
                    var ns = project.Root.Name.Namespace;
                    var target = new XElement(ns + "Target",
                        new XAttribute("Name", "PublishAssembliesToSubdirectory"),
                        new XAttribute("BeforeTargets", "CreateReadyToRunImages"),
                        new XAttribute("AfterTargets", "ComputeResolvedFilesToPublishList"),
                        new XElement(ns + "ItemGroup",
                            new XElement(ns + "ResolvedFileToPublish",
                                new XAttribute("Update", "@(ResolvedFileToPublish)"),
                                new XAttribute("Condition", "'%(Extension)' == '.dll'"),
                                new XAttribute("RelativePath", "subdir/%(RelativePath)"))));
                    project.Root.Add(target);
                });

            var publishCommand = new PublishCommand(testProjectInstance);
            publishCommand.Execute().Should().Pass();

            DirectoryInfo publishDirectory = publishCommand.GetOutputDirectory(
                targetFramework,
                "Debug",
                testProject.RuntimeIdentifier);

            var subdirectory = new DirectoryInfo(Path.Combine(publishDirectory.FullName, "subdir"));
            subdirectory.Should().HaveFile($"{projectName}.dll");
            subdirectory.Should().HaveFile("ClassLib.dll");

            DoesImageHaveR2RInfo(Path.Combine(subdirectory.FullName, $"{projectName}.dll")).Should().BeTrue();
            DoesImageHaveR2RInfo(Path.Combine(subdirectory.FullName, "ClassLib.dll")).Should().BeTrue();
        }

        [TestMethod]
        [RequiresMSBuildVersion("17.0.0.32901")]
        [DataRow("net6.0")]
        [DataRow(ToolsetInfo.CurrentTargetFramework)]
        public void It_supports_libraries_when_using_crossgen2(string targetFramework)
        {
            // In .NET 5 Crossgen2 supported Linux/Windows x64 only
            if (targetFramework == "net5.0" &&
                (RuntimeInformation.IsOSPlatform(OSPlatform.OSX) || RuntimeInformation.OSArchitecture != Architecture.X64))
                return;

            var projectName = "FrameworkDependentUsingCrossgen2";

            var testProject = CreateTestProjectForR2RTesting(
                targetFramework,
                projectName,
                "ClassLib");

            testProject.AdditionalProperties["PublishReadyToRun"] = "True";
            testProject.AdditionalProperties["PublishReadyToRunUseCrossgen2"] = "True";
            testProject.SelfContained = "False";

            var testProjectInstance = TestAssetsManager.CreateTestProject(testProject, targetFramework);

            var publishCommand = new PublishCommand(Log, Path.Combine(testProjectInstance.Path, testProject.Name));
            publishCommand.Execute().Should().Pass();
        }

        [TestMethod]
        [RequiresMSBuildVersion("17.0.0.32901")]
        [DataRow(ToolsetInfo.CurrentTargetFramework, "linux-x64", "windows,linux,osx", "X64,Arm64", "_", "_")]
        [DataRow(ToolsetInfo.CurrentTargetFramework, "linux-x64", "windows,linux,osx", "X64,Arm64", "composite", "selfcontained")] // Composite in .NET 6.0 is only supported for self-contained builds
        // In .NET 6.0 building targeting Windows on linux or osx doesn't support emitting native symbols.
        [DataRow(ToolsetInfo.CurrentTargetFramework, "win-x64", "windows", "X64,Arm64", "composite", "selfcontained")] // Composite in .NET 6.0 is only supported for self-contained builds
        [DataRow(ToolsetInfo.CurrentTargetFramework, "osx-arm64", "windows,linux,osx", "X64,Arm64", "_", "_")]
        // In .NET 6.0 building targeting Windows on linux or osx doesn't support emitting native symbols.
        [DataRow(ToolsetInfo.CurrentTargetFramework, "win-x86", "windows", "X86,X64,Arm64,Arm", "_", "_")]
        public void It_supports_crossos_arch_compilation(string targetFramework, string runtimeIdentifier, string sdkSupportedOs, string sdkSupportedArch, string composite, string selfcontained)
        {
            var projectName = $"CrossArchOs{targetFramework}{runtimeIdentifier.Replace("-", ".")}{composite}{selfcontained}";
            string sdkOs = "NOTHING";
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
            {
                sdkOs = "linux";
            }
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                sdkOs = "windows";
            }
            if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            {
                sdkOs = "osx";
            }

            Assert.AreNotEqual("NOTHING", sdkOs); // We should know which OS we are running on
            Log.WriteLine($"sdkOs = {sdkOs}");
            if (!sdkSupportedOs.Contains(sdkOs))
            {
                Log.WriteLine("Running test on OS that doesn't support this cross platform build");
                return;
            }

            string sdkArch = RuntimeInformation.ProcessArchitecture.ToString();
            Log.WriteLine($"sdkArch = {sdkArch}");
            Assert.Contains(sdkArch, new string[] { "Arm", "Arm64", "X64", "X86" }); // Assert that the Architecture in use is a known architecture
            if (!sdkSupportedArch.Split(',').Contains(sdkArch))
            {
                Log.WriteLine("Running test on processor architecture that doesn't support this cross platform build");
                return;
            }

            TestProjectPublishing_Internal(projectName, targetFramework, isSelfContained: selfcontained == "selfcontained", emitNativeSymbols: true, useCrossgen2: true, composite: composite == "composite", identifier: targetFramework, runtimeIdentifier: runtimeIdentifier);
        }

        private enum TargetOSEnum
        {
            Windows,
            Linux,
            OsX
        }

        private static TargetOSEnum GetTargetOS(string runtimeIdentifier)
        {
            if (runtimeIdentifier.Contains("osx"))
            {
                return TargetOSEnum.OsX;
            }
            else if (runtimeIdentifier.Contains("win"))
            {
                return TargetOSEnum.Windows;
            }
            else if (runtimeIdentifier.Contains("linux") ||
                     runtimeIdentifier.Contains("ubuntu") ||
                     runtimeIdentifier.Contains("alpine") ||
                     runtimeIdentifier.Contains("android") ||
                     runtimeIdentifier.Contains("centos") ||
                     runtimeIdentifier.Contains("debian") ||
                     runtimeIdentifier.Contains("fedora") ||
                     runtimeIdentifier.Contains("gentoo") ||
                     runtimeIdentifier.Contains("suse") ||
                     runtimeIdentifier.Contains("rhel") ||
                     runtimeIdentifier.Contains("sles") ||
                     runtimeIdentifier.Contains("tizen"))
            {
                return TargetOSEnum.Linux;
            }

            Assert.Fail($"{runtimeIdentifier} could not be converted into a known OS type. Adjust the if statement above until this does not happen");
            return TargetOSEnum.Windows;
        }

        private static bool IsTargetOsOsX(string runtimeIdentifier)
        {
            return GetTargetOS(runtimeIdentifier) == TargetOSEnum.OsX;
        }

        private static bool IsTargetOsWindows(string runtimeIdentifier)
        {
            return GetTargetOS(runtimeIdentifier) == TargetOSEnum.Windows;
        }

        private void TestProjectPublishing_Internal(string projectName,
            string targetFramework,
            bool makeExeProject = true,
            bool isSelfContained = true,
            bool emitNativeSymbols = false,
            bool useCrossgen2 = false,
            bool composite = true,
            [CallerMemberName] string callingMethod = "",
            string identifier = null,
            string runtimeIdentifier = null)
        {
            var testProject = CreateTestProjectForR2RTesting(
                targetFramework,
                projectName,
                "ClassLib",
                isExeProject: makeExeProject,
                runtimeIdentifier: runtimeIdentifier);

            testProject.AdditionalProperties["PublishReadyToRun"] = "True";
            testProject.AdditionalProperties["PublishReadyToRunEmitSymbols"] = emitNativeSymbols ? "True" : "False";
            testProject.AdditionalProperties["PublishReadyToRunUseCrossgen2"] = useCrossgen2 ? "True" : "False";
            testProject.AdditionalProperties["PublishReadyToRunComposite"] = composite ? "True" : "False";
            testProject.SelfContained = isSelfContained ? "True" : "False";

            var testProjectInstance = TestAssetsManager.CreateTestProject(testProject, callingMethod, identifier);

            var publishCommand = new PublishCommand(testProjectInstance);
            publishCommand.Execute().Should().Pass();

            DirectoryInfo publishDirectory = publishCommand.GetOutputDirectory(
                targetFramework,
                "Debug",
                testProject.RuntimeIdentifier);

            var mainProjectDll = Path.Combine(publishDirectory.FullName, $"{projectName}.dll");
            var classLibDll = Path.Combine(publishDirectory.FullName, $"ClassLib.dll");

            DoesImageHaveR2RInfo(mainProjectDll).Should().BeTrue();
            DoesImageHaveR2RInfo(classLibDll).Should().BeTrue();

            if (isSelfContained)
                publishDirectory.Should().HaveFile("System.Private.CoreLib.dll");
            else
                publishDirectory.Should().NotHaveFile("System.Private.CoreLib.dll");

            NuGetFramework framework = NuGetFramework.Parse(targetFramework);
            if (emitNativeSymbols && (!IsTargetOsOsX(testProject.RuntimeIdentifier) || framework.Version.Major >= 6))
            {
                Log.WriteLine("Checking for symbol files");
                IEnumerable<string> pdbFiles;

                if (composite)
                {
                    pdbFiles = new[] { GetPDBFileName(Path.ChangeExtension(mainProjectDll, "r2r.dll"), framework, testProject.RuntimeIdentifier) };
                }
                else
                {
                    pdbFiles = new[] {
                        GetPDBFileName(mainProjectDll, framework, testProject.RuntimeIdentifier),
                        GetPDBFileName(classLibDll, framework, testProject.RuntimeIdentifier),
                    };
                }

                foreach (string s in pdbFiles)
                {
                    Log.WriteLine($"{publishDirectory.FullName} {s}");
                }

                publishDirectory.Should().HaveFiles(pdbFiles);
            }
        }

        private TestProject CreateTestProjectForR2RTesting(string targetFramework, string mainProjectName, string referenceProjectName, bool isExeProject = true, string runtimeIdentifier = null)
        {
            var referenceProject = new TestProject()
            {
                Name = referenceProjectName,
                TargetFrameworks = targetFramework,
            };
            referenceProject.SourceFiles[$"{referenceProjectName}.cs"] = @"
using System;
public class Classlib
{
    public string Func()
    {
        return ""Hello from a netcoreapp3.0.!"";
    }
}";

            var testProject = new TestProject()
            {
                Name = mainProjectName,
                TargetFrameworks = targetFramework,
                IsExe = isExeProject,
                RuntimeIdentifier = runtimeIdentifier ?? EnvironmentInfo.GetCompatibleRid(targetFramework),
                ReferencedProjects = { referenceProject },
                SelfContained = "true"
            };

            testProject.SourceFiles[$"{mainProjectName}.cs"] = @"
using System;
public class Program
{
    public static void Main()
    {
        Console.WriteLine(new Classlib().Func());
    }
}";

            return testProject;
        }

        public static string GetPDBFileName(string assemblyFile, NuGetFramework framework, string runtimeIdentifier)
        {
            if (IsTargetOsWindows(runtimeIdentifier))
            {
                return Path.GetFileName(Path.ChangeExtension(assemblyFile, "ni.pdb"));
            }
            else if (!IsTargetOsOsX(runtimeIdentifier) || framework.Version.Major >= 6)
            {
                if (framework.Version.Major >= 6)
                {
                    return Path.GetFileName(Path.ChangeExtension(assemblyFile, "ni.r2rmap"));
                }

                // Legacy perfmap file naming prior to .NET 6
                using (FileStream fs = new(assemblyFile, FileMode.Open, FileAccess.Read))
                {
                    PEReader pereader = new(fs);
                    MetadataReader mdReader = pereader.GetMetadataReader();
                    Guid mvid = mdReader.GetGuid(mdReader.GetModuleDefinition().Mvid);

                    return Path.GetFileName(Path.ChangeExtension(assemblyFile, "ni.{" + mvid + "}.map"));
                }
            }

            return null;
        }

        [TestMethod]
        [RequiresMSBuildVersion("17.0.0.32901")]
        [DataRow(ToolsetInfo.CurrentTargetFramework)]
        public void It_creates_partial_readytorun_images_for_specified_assemblies(string targetFramework)
        {
            var projectName = "CrossgenPartialTest";

            var testProject = CreateTestProjectForR2RTesting(
                targetFramework,
                projectName,
                "ClassLib");

            testProject.AdditionalProperties["PublishReadyToRun"] = "True";
            testProject.SelfContained = "True";
            testProject.AddItem("PublishReadyToRunPartialAssemblies", "Include", "ClassLib.dll");

            var testProjectInstance = TestAssetsManager.CreateTestProject(testProject, identifier: targetFramework);

            var publishCommand = new PublishCommand(testProjectInstance);
            publishCommand.Execute().Should().Pass();

            DirectoryInfo publishDirectory = publishCommand.GetOutputDirectory(
                targetFramework,
                "Debug",
                testProject.RuntimeIdentifier);

            var mainProjectDll = Path.Combine(publishDirectory.FullName, $"{projectName}.dll");
            var classLibDll = Path.Combine(publishDirectory.FullName, $"ClassLib.dll");

            DoesImageHaveR2RInfo(mainProjectDll).Should().BeTrue();
            // Partial compilation still produces an R2R image
            DoesImageHaveR2RInfo(classLibDll).Should().BeTrue();
        }

        [TestMethod]
        [RequiresMSBuildVersion("17.0.0.32901")]
        [DataRow(ToolsetInfo.CurrentTargetFramework)]
        public void It_compiles_partial_assemblies_separately_in_composite_mode(string targetFramework)
        {
            var projectName = "CrossgenCompositePartialTest";

            var testProject = CreateTestProjectForR2RTesting(
                targetFramework,
                projectName,
                "ClassLib");

            testProject.AdditionalProperties["PublishReadyToRun"] = "True";
            testProject.AdditionalProperties["PublishReadyToRunComposite"] = "True";
            testProject.SelfContained = "True";
            testProject.AddItem("PublishReadyToRunPartialAssemblies", "Include", "ClassLib.dll");

            var testProjectInstance = TestAssetsManager.CreateTestProject(testProject, identifier: targetFramework);

            var publishCommand = new PublishCommand(testProjectInstance);
            publishCommand.Execute().Should().Pass();

            DirectoryInfo publishDirectory = publishCommand.GetOutputDirectory(
                targetFramework,
                "Debug",
                testProject.RuntimeIdentifier);

            var mainProjectDll = Path.Combine(publishDirectory.FullName, $"{projectName}.dll");
            var classLibDll = Path.Combine(publishDirectory.FullName, $"ClassLib.dll");

            // Main project should be compiled (into the composite image)
            DoesImageHaveR2RInfo(mainProjectDll).Should().BeTrue();
            // Partial assembly should be excluded from composite and compiled separately
            DoesImageHaveR2RInfo(classLibDll).Should().BeTrue();
        }

        [TestMethod]
        [RequiresMSBuildVersion("17.0.0.32901")]
        [DataRow(ToolsetInfo.CurrentTargetFramework)]
        public void It_recompiles_readytorun_images_when_crossgen2_arguments_change(string targetFramework)
        {
            var projectName = "CrossgenArgsIncremental";

            var testProject = CreateTestProjectForR2RTesting(
                targetFramework,
                projectName,
                "ClassLib");

            testProject.AdditionalProperties["PublishReadyToRun"] = "True";
            testProject.SelfContained = "False";

            var testProjectInstance = TestAssetsManager.CreateTestProject(testProject, identifier: targetFramework);

            var publishCommand = new PublishCommand(testProjectInstance);
            var r2rImage = new FileInfo(Path.Combine(
                publishCommand.GetIntermediateDirectory(targetFramework, "Debug", testProject.RuntimeIdentifier).FullName,
                "R2R",
                $"{projectName}.dll"));

            DateTime Publish(string extraArgs)
            {
                new PublishCommand(testProjectInstance)
                    .Execute($"-p:PublishReadyToRunCrossgen2ExtraArgs={extraArgs}")
                    .Should().Pass();
                r2rImage.Refresh();
                return r2rImage.LastWriteTimeUtc;
            }

            DateTime initial = Publish("");
            Publish("").Should().Be(initial, "an unchanged publish should not recompile");

            DateTime changed = Publish("--Ot");
            changed.Should().NotBe(initial, "changing the crossgen2 arguments should recompile");

            Publish("").Should().NotBe(changed, "restoring the previous crossgen2 arguments should recompile");
        }

        [TestMethod]
        [RequiresMSBuildVersion("17.0.0.32901")]
        [DataRow(ToolsetInfo.CurrentTargetFramework)]
        public void It_recompiles_composite_image_when_a_component_output_is_missing(string targetFramework)
        {
            var projectName = "CrossgenCompositeIncremental";

            var testProject = CreateTestProjectForR2RTesting(
                targetFramework,
                projectName,
                "ClassLib");

            testProject.AdditionalProperties["PublishReadyToRun"] = "True";
            testProject.AdditionalProperties["PublishReadyToRunUseCrossgen2"] = "True";
            testProject.AdditionalProperties["PublishReadyToRunComposite"] = "True";
            testProject.SelfContained = "True";

            var testProjectInstance = TestAssetsManager.CreateTestProject(testProject, identifier: targetFramework);

            var publishCommand = new PublishCommand(testProjectInstance);
            string r2rDirectory = Path.Combine(
                publishCommand.GetIntermediateDirectory(targetFramework, "Debug", testProject.RuntimeIdentifier).FullName,
                "R2R");
            var compositeImage = new FileInfo(Path.Combine(r2rDirectory, $"{projectName}.r2r.dll"));
            var component = new FileInfo(Path.Combine(r2rDirectory, "ClassLib.dll"));

            DateTime Publish()
            {
                new PublishCommand(testProjectInstance).Execute().Should().Pass();
                compositeImage.Refresh();
                return compositeImage.LastWriteTimeUtc;
            }

            DateTime initial = Publish();
            Publish().Should().Be(initial, "an unchanged publish should not recompile");

            component.Delete();
            Publish().Should().NotBe(initial, "a missing component output should recompile the composite image");
            component.Refresh();
            component.Should().Exist();
            DoesImageHaveR2RInfo(component.FullName).Should().BeTrue();
        }

        [TestMethod]
        [RequiresMSBuildVersion("17.0.0.32901")]
        [DataRow(ToolsetInfo.CurrentTargetFramework)]
        public void It_passes_PublishReadyToRunInstructionSet_to_crossgen2(string targetFramework)
        {
            var testProject = CreateTestProjectForR2RTesting(
                targetFramework,
                "CrossgenInstructionSet",
                "ClassLib");

            testProject.AdditionalProperties["PublishReadyToRun"] = "True";
            testProject.SelfContained = "False";

            var testProjectInstance = TestAssetsManager.CreateTestProject(testProject, identifier: targetFramework);

            new PublishCommand(testProjectInstance)
                .Execute("-p:PublishReadyToRunCrossgen2ExtraArgs=--Ot")
                .Should().Pass();

            // An instruction set that is invalid on every architecture shows that the property reaches crossgen2,
            // including when the extra args are a global property, and that changing it reruns the compiler after
            // an up-to-date publish.
            new PublishCommand(testProjectInstance)
                .Execute("-p:PublishReadyToRunCrossgen2ExtraArgs=--Ot", "-p:PublishReadyToRunInstructionSet=not-an-instruction-set")
                .Should().Fail()
                .And.HaveStdOutContaining("not-an-instruction-set")
                .And.HaveStdOutMatching(@"NETSDK1096: [^\r\n]*\bCrossgenInstructionSet\.dll\b")
                .And.HaveStdOutMatching(@"NETSDK1096: [^\r\n]*\bClassLib\.dll\b");
        }

        [TestMethod]
        [RequiresMSBuildVersion("17.0.0.32901")]
        [DataRow(ToolsetInfo.CurrentTargetFramework)]
        public void It_names_only_the_readytorun_assembly_that_failed_compilation(string targetFramework)
        {
            var projectName = "CrossgenSpecificFailure";
            var testProject = CreateTestProjectForR2RTesting(targetFramework, projectName, "ClassLib");
            testProject.AdditionalProperties["PublishReadyToRun"] = "True";
            testProject.SelfContained = "False";

            var testProjectInstance = TestAssetsManager.CreateTestProject(testProject, identifier: targetFramework)
                .WithProjectChanges(project =>
                {
                    var ns = project.Root.Name.Namespace;
                    project.Root.Add(new XElement(ns + "Target",
                        new XAttribute("Name", "BlockClassLibReadyToRunOutput"),
                        new XAttribute("BeforeTargets", "_CreateR2RImages"),
                        new XAttribute("Condition", "'$(BlockReadyToRunOutput)' == 'true'"),
                        new XElement(ns + "PropertyGroup",
                            new XElement(ns + "_BlockedReadyToRunOutput", "$(IntermediateOutputPath)R2R/ClassLib.dll")),
                        new XElement(ns + "MakeDir",
                            new XAttribute("Directories", "$(_BlockedReadyToRunOutput)")),
                        new XElement(ns + "ItemGroup",
                            new XElement(ns + "_ReadyToRunCompileList",
                                new XAttribute("Update", "@(_ReadyToRunCompileList)"),
                                new XAttribute("Condition", "'%(Filename)' == 'ClassLib'"),
                                new XElement(ns + "OutputR2RImage", "$(_BlockedReadyToRunOutput)")))));
                });

            var publishCommand = new PublishCommand(testProjectInstance);
            publishCommand.Execute("-p:BlockReadyToRunOutput=true")
                .Should().Fail()
                .And.HaveStdOutMatching(@"NETSDK1096: [^\r\n]*\bClassLib\.dll\b")
                .And.NotHaveStdOutMatching(@"NETSDK1096: [^\r\n]*\bCrossgenSpecificFailure\.dll\b");

            string r2rOutputDirectory = Path.Combine(
                publishCommand.GetIntermediateDirectory(targetFramework, "Debug", testProject.RuntimeIdentifier).FullName,
                "R2R");
            DoesImageHaveR2RInfo(Path.Combine(r2rOutputDirectory, $"{projectName}.dll")).Should().BeTrue();
            string blockedOutput = Path.Combine(r2rOutputDirectory, "ClassLib.dll");
            Directory.Exists(blockedOutput).Should().BeTrue();
            Directory.Delete(blockedOutput);

            new PublishCommand(testProjectInstance)
                .Execute("-p:BlockReadyToRunOutput=false")
                .Should().Pass();

            DoesImageHaveR2RInfo(Path.Combine(r2rOutputDirectory, $"{projectName}.dll")).Should().BeTrue();
            DoesImageHaveR2RInfo(Path.Combine(r2rOutputDirectory, "ClassLib.dll")).Should().BeTrue();
        }

        [TestMethod]
        [RequiresMSBuildVersion("17.0.0.32901")]
        public void It_names_the_failed_readytorun_composite_image()
        {
            var testProject = CreateTestProjectForR2RTesting(
                ToolsetInfo.CurrentTargetFramework,
                "CrossgenCompositeFailure",
                "ClassLib");

            testProject.AdditionalProperties["PublishReadyToRun"] = "True";
            testProject.AdditionalProperties["PublishReadyToRunComposite"] = "True";
            testProject.SelfContained = "True";

            var testProjectInstance = TestAssetsManager.CreateTestProject(testProject);

            new PublishCommand(testProjectInstance)
                .Execute("-p:PublishReadyToRunInstructionSet=not-an-instruction-set")
                .Should().Fail()
                .And.HaveStdOutMatching(@"NETSDK1096: [^\r\n]*\bCrossgenCompositeFailure\.r2r\.dll\b");
        }

        public static bool DoesImageHaveR2RInfo(string path)
        {
            using (FileStream fs = new(path, FileMode.Open, FileAccess.Read))
            {
                using (var pereader = new PEReader(fs))
                {
                    return (pereader.PEHeaders.CorHeader.Flags & CorFlags.ILOnly) != CorFlags.ILOnly;
                }
            }
        }
    }
}
