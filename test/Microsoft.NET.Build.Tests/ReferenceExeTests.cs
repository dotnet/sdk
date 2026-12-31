// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#nullable disable

using System.Runtime.CompilerServices;
using Microsoft.DotNet.Cli.Utils;

namespace Microsoft.NET.Build.Tests
{
    [TestClass]
    public class ReferenceExeTests : SdkTest
    {

        private string MainProjectTargetFrameworks = "";

        private string ReferenceProjectTargetFrameworks = "";

        private bool MainRuntimeIdentifier { get; set; }

        private bool MainSelfContained { get; set; }

        private bool ReferencedSelfContained { get; set; }

        private bool TestWithPublish { get; set; } = false;

        private bool PublishTrimmed = false;

        private bool ReferenceExeInCode = false;

        private TestProject MainProject { get; set; }

        private TestProject ReferencedProject { get; set; }

        private void CreateProjects()
        {
            MainProject = new TestProject()
            {
                Name = "MainProject",
                TargetFrameworks = MainProjectTargetFrameworks != "" ? MainProjectTargetFrameworks : ToolsetInfo.CurrentTargetFramework,
                IsSdkProject = true,
                IsExe = true
            };

            MainProject.PackageReferences.Add(new TestPackageReference("Humanizer", "2.8.26"));
            var mainProjectSrc = @"
using System;
using Humanizer;
Console.WriteLine(""MainProject"".Humanize());";

            if (PublishTrimmed)
            {
                MainProject.AdditionalProperties["PublishTrimmed"] = "true";

                // If we're fully trimming, unless the trimmed project contains an explicit reference in code
                // to the referenced project, it will get trimmed away
                if (ReferenceExeInCode)
                {
                    mainProjectSrc += @"
// Always false, but the trimmer doesn't know that
if (string.Empty.Length > 0)
{
    ReferencedExeProgram.Main();
}";

                }
            }


            MainProject.SourceFiles["Program.cs"] = mainProjectSrc;

            if (MainRuntimeIdentifier)
            {
                MainProject.RuntimeIdentifier = EnvironmentInfo.GetCompatibleRid();
            }

            if (MainSelfContained)
            {
                MainProject.RuntimeIdentifier = EnvironmentInfo.GetCompatibleRid();
                MainProject.SelfContained = "true";
            }

            ReferencedProject = new TestProject()
            {
                Name = "ReferencedProject",
                TargetFrameworks = ReferenceProjectTargetFrameworks != "" ? ReferenceProjectTargetFrameworks : ToolsetInfo.CurrentTargetFramework,
                IsSdkProject = true,
                IsExe = true,
            };

            if (ReferencedSelfContained)
            {
                ReferencedProject.RuntimeIdentifier = EnvironmentInfo.GetCompatibleRid();
                ReferencedProject.SelfContained = "true";
            }

            //  Use a lower version of a library in the referenced project
            ReferencedProject.PackageReferences.Add(new TestPackageReference("Humanizer", "2.7.9"));
            ReferencedProject.SourceFiles["Program.cs"] = @"
using Humanizer;
public class ReferencedExeProgram
{
    public static void Main()
    {
        System.Console.WriteLine(""ReferencedProject"".Humanize());
    }
}";

            MainProject.ReferencedProjects.Add(ReferencedProject);
        }

        private void RunTest(string buildFailureCode = null, [CallerMemberName] string callingMethod = null)
        {
            var testProjectInstance = TestAssetsManager.CreateTestProject(MainProject, callingMethod: callingMethod, identifier: MainSelfContained.ToString() + "_" + ReferencedSelfContained.ToString());

            string outputDirectory;

            TestCommand buildOrPublishCommand;

            if (TestWithPublish)
            {
                var publishCommand = new PublishCommand(testProjectInstance);

                outputDirectory = publishCommand.GetOutputDirectory(MainProject.TargetFrameworks, runtimeIdentifier: MainProject.RuntimeIdentifier).FullName;

                buildOrPublishCommand = publishCommand;
            }
            else
            {
                var buildCommand = new BuildCommand(testProjectInstance);

                outputDirectory = buildCommand.GetOutputDirectory(MainProject.TargetFrameworks, runtimeIdentifier: MainProject.RuntimeIdentifier).FullName;

                buildOrPublishCommand = buildCommand;
            }

            if (buildFailureCode == null)
            {
                buildOrPublishCommand.Execute()
                    .Should()
                    .Pass();

                var mainExePath = Path.Combine(outputDirectory, MainProject.Name + Constants.ExeSuffix);

                var referencedExePath = Path.Combine(outputDirectory, ReferencedProject.Name + Constants.ExeSuffix);

                new RunExeCommand(Log, mainExePath)
                    .Execute()
                    .Should()
                    .Pass()
                    .And
                    .HaveStdOut("Main project");


                var referencedExeResult = new RunExeCommand(Log, referencedExePath)
                    .Execute();

                // If we're trimming and didn't reference the exe in source we would expect it to be trimmed from the output
                if (PublishTrimmed && !ReferenceExeInCode)
                {
                    referencedExeResult
                        .Should()
                        .Fail()
                        .And
                        .HaveStdErrContaining("The application to execute does not exist");
                }
                else
                {
                    referencedExeResult
                        .Should()
                        .Pass()
                        .And
                        .HaveStdOut("Referenced project");
                }
            }
            else
            {
                //  Build should not succeed
                buildOrPublishCommand.Execute()
                    .Should()
                    .Fail()
                    .And
                    .HaveStdOutContaining(buildFailureCode);
            }
        }

        [TestMethod]
        [DataRow(false, false)]
        [DataRow(true, true)]
        public void ReferencedExeCanRun(bool mainSelfContained, bool referencedSelfContained)
        {
            MainSelfContained = mainSelfContained;
            ReferencedSelfContained = referencedSelfContained;

            CreateProjects();

            RunTest();
        }

        [TestMethod]
        public void ReferencedExeWithLowerTargetFrameworkCanRun()
        {
            if (!EnvironmentInfo.SupportsTargetFramework("netcoreapp3.1"))
            {
                return;
            }

            MainSelfContained = false;
            ReferencedSelfContained = false;

            CreateProjects();

            ReferencedProject.TargetFrameworks = ToolsetInfo.CurrentTargetFramework;
            ReferencedProject.AdditionalProperties["LangVersion"] = "9.0";

            RunTest();
        }

        //  Having a self-contained and a framework-dependent app in the same folder is not supported (due to the way the host works).
        //  The referenced app will fail to run.  See here for more details: https://github.com/dotnet/sdk/pull/14488#issuecomment-725406998
        [TestMethod]
        [DataRow(true, false, "NETSDK1150")]
        [DataRow(false, true, "NETSDK1151")]
        public void ReferencedExeFailsToBuildOnOlderTargetFrameworks(bool mainSelfContained, bool referencedSelfContained, string expectedFailureCode)
        {
            MainSelfContained = mainSelfContained;
            ReferencedSelfContained = referencedSelfContained;
            ReferenceProjectTargetFrameworks = "net7.0";
            // the main project tfm will be 8.0 or higher to make sure the error uses the tfm of the referenced project and not the main project.

            CreateProjects();

            RunTest(expectedFailureCode);
        }

        [TestMethod]
        public void ReferencedExeDoesNotFailToBuildWith8PlusTargetFrameworks()
        {
            MainSelfContained = false;
            MainRuntimeIdentifier = true;
            CreateProjects();

            RunTest();
        }

        [TestMethod]
        public void ReferencedExeCanRunWhenReferencesExeWithSelfContainedMismatchForDifferentTargetFramework()
        {
            MainSelfContained = true;
            ReferencedSelfContained = false;

            CreateProjects();

            //  Reference project which is self-contained for net5.0, not self-contained for net5.0-windows.
            ReferencedProject.TargetFrameworks = $"{ToolsetInfo.CurrentTargetFramework};{ToolsetInfo.CurrentTargetFramework}-windows";
            ReferencedProject.ProjectChanges.Add(project =>
            {
                var ns = project.Root.Name.Namespace;

                var propertyGroup = new XElement(ns + "PropertyGroup",
                    new XAttribute("Condition", $"'$(TargetFramework)' == '{ToolsetInfo.CurrentTargetFramework}'"));

                propertyGroup.Add(new XElement(ns + "RuntimeIdentifier", EnvironmentInfo.GetCompatibleRid()));
                propertyGroup.Add(new XElement(ns + "SelfContained", "true"));

                project.Root.Add(propertyGroup);
            });


            RunTest();
        }

        [TestMethod]
        public void ReferencedExeFailsToBuildWhenReferencesExeWithSelfContainedMismatchForSameTargetFramework()
        {
            MainSelfContained = true;
            ReferencedSelfContained = false;

            CreateProjects();

            //  Reference project which is self-contained for net5.0-windows, not self-contained for net5.0.
            ReferencedProject.TargetFrameworks = $"{ToolsetInfo.CurrentTargetFramework};{ToolsetInfo.CurrentTargetFramework}-windows";
            ReferencedProject.ProjectChanges.Add(project =>
            {
                var ns = project.Root.Name.Namespace;

                project.Root.Element(ns + "PropertyGroup")
                    .Add(XElement.Parse($@"<RuntimeIdentifier Condition=""'$(TargetFramework)' == '{ToolsetInfo.CurrentTargetFramework}-windows'"">" + EnvironmentInfo.GetCompatibleRid() + "</RuntimeIdentifier>"));
            });

            RunTest("NETSDK1150");
        }

        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void ReferencedExeCanRunWhenPublished(bool selfContained)
        {
            MainSelfContained = selfContained;
            ReferencedSelfContained = selfContained;

            TestWithPublish = true;

            CreateProjects();

            RunTest();
        }

        [TestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public void ReferencedExeCanRunWhenPublishedWithTrimming(bool referenceExeInCode)
        {
            MainSelfContained = true;
            ReferencedSelfContained = true;

            TestWithPublish = true;
            PublishTrimmed = true;
            ReferenceExeInCode = referenceExeInCode;

            CreateProjects();

            RunTest(callingMethod: System.Reflection.MethodBase.GetCurrentMethod().ToString()
                .Replace("Void ", "")
                .Replace("Boolean", referenceExeInCode.ToString()));
        }

        [TestMethod]
        [RequiresMSBuildVersion("17.0.0.32901")]
        [DataRow("nunit", false)]
        [DataRow("nunit", true)]
        [DataRow("mstest", false)]
        [DataRow("mstest", true)]
        public void TestProjectCanReferenceExe(
            // Note: xunit.v3 is always a "real" executable even with VSTest. So it's irrelevant here.
            string testTemplateName,
            bool setSelfContainedProperty)
        {
            var testConsoleProject = new TestProject("ConsoleApp")
            {
                IsExe = true,
                TargetFrameworks = ToolsetInfo.CurrentTargetFramework,
                RuntimeIdentifier = EnvironmentInfo.GetCompatibleRid()
            };

            if (setSelfContainedProperty)
            {
                testConsoleProject.SelfContained = "true";
            }

            var testAsset = TestAssetsManager.CreateTestProject(testConsoleProject, identifier: testTemplateName);

            var testProjectDirectory = Path.Combine(testAsset.TestRoot, "TestProject");
            Directory.CreateDirectory(testProjectDirectory);

            new DotnetNewCommand(Log, testTemplateName)
                .WithVirtualHive()
                .WithWorkingDirectory(testProjectDirectory)
                .Execute()
                .Should()
                .Pass();

            new DotnetCommand(Log, "add", "reference", ".." + Path.DirectorySeparatorChar + testConsoleProject.Name)
                .WithWorkingDirectory(testProjectDirectory)
                .Execute()
                .Should()
                .Pass();

            new BuildCommand(Log, testProjectDirectory)
                .Execute()
                .Should()
                .Pass();

        }

        [TestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public void SelfContainedExecutableCannotBeReferencedByNonSelfContainedMTPTestProject(bool setIsTestingPlatformApplicationEarly)
        {
            // The setup of this test is as follows:
            // ConsoleApp is a self-contained executable project.
            // MTPTestProject is an executable test project that references ConsoleApp.
            // Building MTPTestProject should fail because it references a self-contained executable project.
            // A self-contained executable cannot be referenced by a non self-contained executable.
            var testConsoleProjectSelfContained = new TestProject("ConsoleApp")
            {
                IsExe = true,
                TargetFrameworks = ToolsetInfo.CurrentTargetFramework,
                SelfContained = "true",
            };

            var mtpNotSelfContained = new TestProject("MTPTestProject")
            {
                TargetFrameworks = ToolsetInfo.CurrentTargetFramework,
                IsExe = true,
            };

            mtpNotSelfContained.AdditionalProperties["IsTestProject"] = "true";

            if (setIsTestingPlatformApplicationEarly)
            {
                mtpNotSelfContained.AdditionalProperties["IsTestingPlatformApplication"] = "true";
            }

            mtpNotSelfContained.ReferencedProjects.Add(testConsoleProjectSelfContained);

            var testAssetMTP = TestAssetsManager.CreateTestProject(mtpNotSelfContained);

            var mtpProjectDirectory = Path.Combine(testAssetMTP.Path, "MTPTestProject");
            
            if (!setIsTestingPlatformApplicationEarly)
            {
                File.WriteAllText(Path.Combine(mtpProjectDirectory, "Directory.Build.targets"), """
                    <Project>
                        <PropertyGroup>
                            <IsTestingPlatformApplication>true</IsTestingPlatformApplication>
                        </PropertyGroup>
                    </Project>
                    """);
            }

            var result = new BuildCommand(Log, mtpProjectDirectory).Execute();
            result.Should().Fail().And.HaveStdOutContaining("NETSDK1151");
        }

        [TestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public void MTPNonSelfContainedExecutableCannotBeReferencedBySelfContained(bool setIsTestingPlatformApplicationEarly)
        {
            // The setup of this test is as follows:
            // ConsoleApp is a self-contained executable project, which references a non-self-contained MTP executable test project.
            // Building ConsoleApp should fail because it references a non-self-contained MTP executable project.
            // A non self-contained executable cannot be referenced by a self-contained executable.
            var testConsoleProjectSelfContained = new TestProject("ConsoleApp")
            {
                IsExe = true,
                TargetFrameworks = ToolsetInfo.CurrentTargetFramework,
                SelfContained = "true",
            };

            var mtpNotSelfContained = new TestProject("MTPTestProject")
            {
                TargetFrameworks = ToolsetInfo.CurrentTargetFramework,
                IsExe = true,
            };

            mtpNotSelfContained.AdditionalProperties["IsTestProject"] = "true";

            if (setIsTestingPlatformApplicationEarly)
            {
                mtpNotSelfContained.AdditionalProperties["IsTestingPlatformApplication"] = "true";
            }

            testConsoleProjectSelfContained.ReferencedProjects.Add(mtpNotSelfContained);

            var testAssetSelfContained = TestAssetsManager.CreateTestProject(testConsoleProjectSelfContained);
            
            if (!setIsTestingPlatformApplicationEarly)
            {
                File.WriteAllText(Path.Combine(testAssetSelfContained.TestRoot, mtpNotSelfContained.Name, "Directory.Build.targets"), """
                    <Project>
                        <PropertyGroup>
                            <IsTestingPlatformApplication>true</IsTestingPlatformApplication>
                        </PropertyGroup>
                    </Project>
                    """);
            }

            var consoleAppDirectory = Path.Combine(testAssetSelfContained.Path, testConsoleProjectSelfContained.Name);

            var result = new BuildCommand(Log, consoleAppDirectory).Execute();
            result.Should().HaveStdOutContaining("NETSDK1150").And.ExitWith(1);
        }

        [TestMethod]
        [RequiresMSBuildVersion("17.0.0.32901")]
        [DataRow("nunit", false, false)]
        [DataRow("nunit", false, true)]
        [DataRow("nunit", true, false)]
        [DataRow("nunit", true, true)]
        [DataRow("mstest", false, false)]
        [DataRow("mstest", false, true)]
        [DataRow("mstest", true, false)]
        [DataRow("mstest", true, true)]
        public void ExeProjectCanReferenceTestProject(
            // Note: xunit.v3 is always a "real" executable even with VSTest. So it's irrelevant here.
            string testTemplateName,
            bool setSelfContainedProperty,
            bool buildWithSelfContainedFromCommandLine)
        {
            var testConsoleProject = new TestProject("ConsoleApp")
            {
                IsExe = true,
                TargetFrameworks = ToolsetInfo.CurrentTargetFramework,
                RuntimeIdentifier = EnvironmentInfo.GetCompatibleRid()
            };

            if (setSelfContainedProperty)
            {
                testConsoleProject.SelfContained = "true";
            }

            var testAsset = TestAssetsManager.CreateTestProject(testConsoleProject, identifier: testTemplateName);

            var testProjectDirectory = Path.Combine(testAsset.TestRoot, "TestProject");
            Directory.CreateDirectory(testProjectDirectory);

            new DotnetNewCommand(Log, testTemplateName)
                .WithVirtualHive()
                .WithWorkingDirectory(testProjectDirectory)
                .Execute()
                .Should()
                .Pass();

            string consoleProjectDirectory = Path.Combine(testAsset.Path, testConsoleProject.Name);

            new DotnetCommand(Log, "add", "reference", ".." + Path.DirectorySeparatorChar + "TestProject")
                .WithWorkingDirectory(consoleProjectDirectory)
                .Execute()
                .Should()
                .Pass();

            new BuildCommand(testAsset)
                .WithWorkingDirectory(consoleProjectDirectory)
                .Execute(buildWithSelfContainedFromCommandLine ? ["-p:SelfContained=true"] : Array.Empty<string>())
                .Should()
                .Pass();
        }

        //  With ReferenceOutputAssembly=false, the referenced Exe's assembly is not copied to the
        //  referencing project's output, so its deps.json / runtimeconfig.json files should not be
        //  copied either. See https://github.com/dotnet/sdk/issues/23420
        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void ReferencedExeDepsJsonAndRuntimeConfigAreNotCopiedWhenReferenceOutputAssemblyIsFalse(bool publish)
        {
            TestWithPublish = publish;

            CreateProjects();

            MainProject.ProjectChanges.Add(project =>
            {
                var ns = project.Root.Name.Namespace;

                project.Root.Descendants(ns + "ProjectReference").Single()
                    .SetElementValue(ns + "ReferenceOutputAssembly", "false");
            });

            var testProjectInstance = TestAssetsManager.CreateTestProject(MainProject, identifier: publish.ToString());

            string outputDirectory;
            TestCommand command;

            if (publish)
            {
                var publishCommand = new PublishCommand(testProjectInstance);
                outputDirectory = publishCommand.GetOutputDirectory(MainProject.TargetFrameworks, runtimeIdentifier: MainProject.RuntimeIdentifier).FullName;
                command = publishCommand;
            }
            else
            {
                var buildCommand = new BuildCommand(testProjectInstance);
                outputDirectory = buildCommand.GetOutputDirectory(MainProject.TargetFrameworks, runtimeIdentifier: MainProject.RuntimeIdentifier).FullName;
                command = buildCommand;
            }

            command.Execute().Should().Pass();

            File.Exists(Path.Combine(outputDirectory, ReferencedProject.Name + ".deps.json")).Should().BeFalse("the referenced Exe's deps.json should not be copied when ReferenceOutputAssembly is false");
            File.Exists(Path.Combine(outputDirectory, ReferencedProject.Name + ".runtimeconfig.json")).Should().BeFalse("the referenced Exe's runtimeconfig.json should not be copied when ReferenceOutputAssembly is false");
            if (!publish)
            {
                File.Exists(Path.Combine(outputDirectory, ReferencedProject.Name + ".runtimeconfig.dev.json")).Should().BeFalse("the referenced Exe's runtimeconfig.dev.json should not be copied when ReferenceOutputAssembly is false");
            }

            File.Exists(Path.Combine(outputDirectory, MainProject.Name + ".deps.json")).Should().BeTrue("the referencing project's own deps.json should still be copied");
            File.Exists(Path.Combine(outputDirectory, MainProject.Name + ".runtimeconfig.json")).Should().BeTrue("the referencing project's own runtimeconfig.json should still be copied");
        }

        //  OutputItemType=Content copies the referenced Exe's assembly even though it isn't referenced, so the
        //  deps.json / runtimeconfig.json files it needs to run should still be copied. MiddleProject covers the
        //  same reference one level down, where the files should also survive the outer ReferenceOutputAssembly=false.
        [TestMethod]
        [DataRow(false, false)]
        [DataRow(false, true)]
        [DataRow(true, false)]
        [DataRow(true, true)]
        public void ReferencedExeCanRunWhenCopiedWithOutputItemType(bool publish, bool throughMiddleProject)
        {
            var helper = CreateExeProject("Helper");
            var top = CreateExeProject("Top");

            if (throughMiddleProject)
            {
                var middle = CreateExeProject("Middle");
                AddProjectReference(middle, helper, ("ReferenceOutputAssembly", "false"), ("OutputItemType", "Content"), ("CopyToOutputDirectory", "PreserveNewest"));
                AddProjectReference(top, middle, ("ReferenceOutputAssembly", "false"));
            }
            else
            {
                AddProjectReference(top, helper, ("ReferenceOutputAssembly", "false"), ("OutputItemType", "Content"), ("CopyToOutputDirectory", "PreserveNewest"));
            }

            string outputDirectory = BuildOrPublish(top, publish, identifier: $"{publish}_{throughMiddleProject}");

            File.Exists(Path.Combine(outputDirectory, "Helper.deps.json")).Should().BeTrue();
            File.Exists(Path.Combine(outputDirectory, "Helper.runtimeconfig.json")).Should().BeTrue();

            new DotnetCommand(Log, Path.Combine(outputDirectory, "Helper.dll"))
                .Execute()
                .Should()
                .Pass()
                .And
                .HaveStdOutContaining("Hello from Helper");
        }

        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void TransitiveExeDepsJsonAndRuntimeConfigAreNotCopiedWhenReferenceOutputAssemblyIsFalse(bool publish)
        {
            var leaf = CreateExeProject("Leaf");
            var middle = CreateExeProject("Middle");
            var top = CreateExeProject("Top");
            AddProjectReference(middle, leaf, ("ReferenceOutputAssembly", "false"));
            AddProjectReference(top, middle);

            string outputDirectory = BuildOrPublish(top, publish, identifier: publish.ToString());

            File.Exists(Path.Combine(outputDirectory, "Middle.deps.json")).Should().BeTrue();
            File.Exists(Path.Combine(outputDirectory, "Middle.runtimeconfig.json")).Should().BeTrue();
            File.Exists(Path.Combine(outputDirectory, "Leaf.deps.json")).Should().BeFalse();
            File.Exists(Path.Combine(outputDirectory, "Leaf.runtimeconfig.json")).Should().BeFalse();
        }

        //  Publish only: each project checks its own reference, so Top drops everything that arrives through Middle.
        //  Build keeps the metadata of the innermost reference, so Leaf's files still reach Top there.
        [TestMethod]
        public void PublishDoesNotCopyTransitiveExeDepsJsonAndRuntimeConfigThroughNonReferencedProject()
        {
            var leaf = CreateExeProject("Leaf");
            var middle = CreateExeProject("Middle");
            var top = CreateExeProject("Top");
            AddProjectReference(middle, leaf);
            AddProjectReference(top, middle, ("ReferenceOutputAssembly", "false"));

            string outputDirectory = BuildOrPublish(top, publish: true, identifier: "");

            File.Exists(Path.Combine(outputDirectory, "Top.deps.json")).Should().BeTrue();
            File.Exists(Path.Combine(outputDirectory, "Top.runtimeconfig.json")).Should().BeTrue();
            foreach (string name in new[] { "Middle", "Leaf" })
            {
                File.Exists(Path.Combine(outputDirectory, $"{name}.deps.json")).Should().BeFalse();
                File.Exists(Path.Combine(outputDirectory, $"{name}.runtimeconfig.json")).Should().BeFalse();
            }
        }

        //  Leaf is referenced directly with ReferenceOutputAssembly=false, but also normally through Middle, so its
        //  assembly is copied and its deps.json / runtimeconfig.json files should be too.
        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void ExeDepsJsonAndRuntimeConfigAreCopiedWhenAlsoReferencedThroughAnotherProject(bool publish)
        {
            var leaf = CreateExeProject("Leaf");
            var middle = CreateExeProject("Middle");
            var top = CreateExeProject("Top");
            AddProjectReference(middle, leaf);
            AddProjectReference(top, middle);
            AddProjectReference(top, leaf, ("ReferenceOutputAssembly", "false"));

            string outputDirectory = BuildOrPublish(top, publish, identifier: publish.ToString());

            File.Exists(Path.Combine(outputDirectory, "Leaf.dll")).Should().BeTrue();
            File.Exists(Path.Combine(outputDirectory, "Leaf.deps.json")).Should().BeTrue();
            File.Exists(Path.Combine(outputDirectory, "Leaf.runtimeconfig.json")).Should().BeTrue();
        }

        private static TestProject CreateExeProject(string name)
        {
            var project = new TestProject(name)
            {
                TargetFrameworks = ToolsetInfo.CurrentTargetFramework,
                IsExe = true
            };
            project.SourceFiles["Program.cs"] = $"""System.Console.WriteLine("Hello from {name}");""";
            return project;
        }

        private static void AddProjectReference(TestProject from, TestProject to, params (string Name, string Value)[] metadata)
        {
            from.ReferencedProjects.Add(to);
            from.ProjectChanges.Add(project =>
            {
                var ns = project.Root.Name.Namespace;
                var reference = project.Root.Descendants(ns + "ProjectReference")
                    .Single(r => r.Attribute("Include").Value.EndsWith($"/{to.Name}.csproj", StringComparison.Ordinal));
                foreach (var (name, value) in metadata)
                {
                    reference.SetAttributeValue(name, value);
                }
            });
        }

        private string BuildOrPublish(TestProject project, bool publish, string identifier, [CallerMemberName] string callingMethod = null)
        {
            var testAsset = TestAssetsManager.CreateTestProject(project, callingMethod: callingMethod, identifier: identifier);

            if (publish)
            {
                var publishCommand = new PublishCommand(testAsset);
                publishCommand.Execute().Should().Pass();
                return publishCommand.GetOutputDirectory(project.TargetFrameworks).FullName;
            }

            var buildCommand = new BuildCommand(testAsset);
            buildCommand.Execute().Should().Pass();
            return buildCommand.GetOutputDirectory(project.TargetFrameworks).FullName;
        }

        [TestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public void MTPCanBeBuiltAsSelfContained(bool setIsTestingPlatformApplicationEarly)
        {
            var mtpSelfContained = new TestProject("MTPTestProject")
            {
                TargetFrameworks = ToolsetInfo.CurrentTargetFramework,
                IsExe = true,
                SelfContained = "true",
            };

            mtpSelfContained.AdditionalProperties["IsTestProject"] = "true";

            if (setIsTestingPlatformApplicationEarly)
            {
                mtpSelfContained.AdditionalProperties["IsTestingPlatformApplication"] = "true";
            }

            var testAssetMTP = TestAssetsManager.CreateTestProject(mtpSelfContained);

            var mtpProjectDirectory = Path.Combine(testAssetMTP.Path, mtpSelfContained.Name);

            if (!setIsTestingPlatformApplicationEarly)
            {
                File.WriteAllText(Path.Combine(mtpProjectDirectory, "Directory.Build.targets"), """
                    <Project>
                        <PropertyGroup>
                            <IsTestingPlatformApplication>true</IsTestingPlatformApplication>
                        </PropertyGroup>
                    </Project>
                    """);
            }

            new BuildCommand(Log, mtpProjectDirectory)
                .Execute()
                .Should()
                .Pass();
        }
    }
}
