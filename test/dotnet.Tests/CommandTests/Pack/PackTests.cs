// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.IO.Compression;
using Microsoft.Build.Logging.StructuredLogger;
using NuGet.Packaging;

namespace Microsoft.DotNet.Pack.Tests
{
    [TestClass]
    public class PackTests : SdkTest
    {
        public PackTests()
        {
        }

        [TestMethod]
        public void OutputsPackagesToConfigurationSubdirWhenOutputParameterIsNotPassed()
        {
            var testInstance = TestAssetsManager.CopyTestAsset("TestLibraryWithConfiguration")
                                         .WithSource();

            var packCommand = new DotnetPackCommand(Log)
                .WithWorkingDirectory(testInstance.Path);

            var result = packCommand.Execute("-c", "Test");

            result.Should().Pass();

            var outputDir = new DirectoryInfo(Path.Combine(testInstance.Path, "bin", "Test"));

            outputDir.Should().Exist()
                          .And.HaveFiles(new[]
                                            {
                                                "TestLibraryWithConfiguration.1.0.0.nupkg"
                                            });
        }

        [TestMethod]
        public void OutputsPackagesFlatIntoOutputDirWhenOutputParameterIsPassed()
        {
            var testInstance = TestAssetsManager.CopyTestAsset("TestLibraryWithConfiguration")
                .WithSource();

            var outputDir = new DirectoryInfo(Path.Combine(testInstance.Path, "bin2"));

            var packCommand = new DotnetPackCommand(Log)
                .WithWorkingDirectory(testInstance.Path)
                .Execute("-o", outputDir.FullName)
                .Should().Pass();

            outputDir.Should().Exist()
                          .And.HaveFiles(new[]
                                            {
                                                "TestLibraryWithConfiguration.1.0.0.nupkg"
                                            });
        }

        [TestMethod]
        public void SettingVersionSuffixFlag_ShouldStampAssemblyInfoInOutputAssemblyAndPackage()
        {
            var testInstance = TestAssetsManager.CopyTestAsset("TestLibraryWithConfiguration")
                .WithSource();

            new DotnetPackCommand(Log)
                .WithWorkingDirectory(testInstance.Path)
                .Execute("--version-suffix", "85", "-c", "Debug")
                .Should().Pass();

            var output = new FileInfo(Path.Combine(testInstance.Path,
                                     "bin", "Debug", "netstandard1.5",
                                     "TestLibraryWithConfiguration.dll"));

            var informationalVersion = PeReaderUtils.GetAssemblyAttributeValue(output.FullName, "AssemblyInformationalVersionAttribute");

            informationalVersion.Should().NotBeNull()
                                .And.StartWith("1.0.0-85"); // ensure that build metadata doesn't bork the test

            var outputPackage = new FileInfo(Path.Combine(testInstance.Path,
                                            "bin", "Debug",
                                            "TestLibraryWithConfiguration.1.0.0-85.nupkg"));

            outputPackage.Should().Exist();
        }

        [TestMethod]
        public void HasIncludedFiles()
        {
            var testInstance = TestAssetsManager.CopyTestAsset("EndToEndTestApp")
                .WithSource();

            new DotnetPackCommand(Log)
                .WithWorkingDirectory(testInstance.Path)
                .Execute("-c", "Debug")
                .Should().Pass();

            var outputPackage = new FileInfo(Path.Combine(testInstance.Path,
                                            "bin", "Debug",
                                            "EndToEndTestApp.1.0.0.nupkg"));

            outputPackage.Should().Exist();

            ZipFile.Open(outputPackage.FullName, ZipArchiveMode.Read)
                .Entries
                .Should().Contain(e => e.FullName == "newpath/pack1.txt")
                     .And.Contain(e => e.FullName == "anotherpath/pack2.txt");
        }

        [TestMethod]
        public void PackAddsCorrectFilesForProjectsWithOutputNameSpecified()
        {
            var testInstance = TestAssetsManager.CopyTestAsset("LibraryWithOutputAssemblyName")
                    .WithSource();

            new DotnetPackCommand(Log)
                .WithWorkingDirectory(testInstance.Path)
                .Execute("-c", "Debug", "-p:PackageID=LibraryWithOutputAssemblyName", "--include-symbols")
                .Should().Pass();


            var outputPackage = new FileInfo(Path.Combine(testInstance.Path,
                                            "bin", "Debug",
                                            "LibraryWithOutputAssemblyName.1.0.0.nupkg"));

            outputPackage.Should().Exist();

            ZipFile.Open(outputPackage.FullName, ZipArchiveMode.Read)
                .Entries
                .Should().Contain(e => e.FullName == "lib/netstandard1.5/MyLibrary.dll");

            var symbolsPackage = new FileInfo(Path.Combine(testInstance.Path,
                                             "bin", "Debug",
                                             "LibraryWithOutputAssemblyName.1.0.0.symbols.nupkg"));

            symbolsPackage.Should().Exist();

            ZipFile.Open(symbolsPackage.FullName, ZipArchiveMode.Read)
                .Entries
                .Should().Contain(e => e.FullName == "lib/netstandard1.5/MyLibrary.dll")
                     .And.Contain(e => e.FullName == "lib/netstandard1.5/MyLibrary.pdb");
        }

        [TestMethod]
        [DataRow("TestAppSimple")]
        [DataRow("FSharpTestAppSimple")]
        public void PackWorksWithLocalProject(string projectName)
        {
            var testInstance = TestAssetsManager.CopyTestAsset(projectName)
                .WithSource();

            new DotnetPackCommand(Log)
                .WithWorkingDirectory(testInstance.Path)
                .Execute()
                .Should().Pass();
        }

        [TestMethod]
        public void ItImplicitlyRestoresAProjectWhenPackaging()
        {
            var testInstance = TestAssetsManager.CopyTestAsset("TestAppSimple")
                .WithSource();

            new DotnetPackCommand(Log)
                .WithWorkingDirectory(testInstance.Path)
                .Execute()
                .Should().Pass();
        }

        [TestMethod]
        public void ItDoesNotImplicitlyBuildAProjectWhenPackagingWithTheNoBuildOption()
        {
            var testInstance = TestAssetsManager.CopyTestAsset("TestAppSimple")
                .WithSource();

            var result = new DotnetPackCommand(Log)
                .WithWorkingDirectory(testInstance.Path)
                .Execute("--no-build");

            result.Should().Fail();
            if (!SdkTestContext.IsLocalized())
            {
                result.Should().NotHaveStdOutContaining("Restore")
                    .And.HaveStdOutContaining("project.assets.json");
            }
        }

        [TestMethod]
        public void ItDoesNotImplicitlyRestoreAProjectWhenPackagingWithTheNoRestoreOption()
        {
            var testInstance = TestAssetsManager.CopyTestAsset("TestAppSimple")
                .WithSource();

            new DotnetPackCommand(Log)
                .WithWorkingDirectory(testInstance.Path)
                .Execute("--no-restore")
                .Should().Fail()
                .And.HaveStdOutContaining("project.assets.json");
        }

        [TestMethod]
        public void HasServiceableFlagWhenArgumentPassed()
        {
            var testInstance = TestAssetsManager.CopyTestAsset("TestLibraryWithConfiguration")
                .WithSource();

            var packCommand = new DotnetPackCommand(Log)
                .WithWorkingDirectory(testInstance.Path);

            var result = packCommand.Execute("-c", "Debug", "--serviceable");

            result.Should().Pass();

            var outputDir = new DirectoryInfo(Path.Combine(testInstance.Path, "bin", "Debug"));

            outputDir.Should().Exist()
                          .And.HaveFile("TestLibraryWithConfiguration.1.0.0.nupkg");

            var outputPackage = new FileInfo(Path.Combine(outputDir.FullName, "TestLibraryWithConfiguration.1.0.0.nupkg"));

            var zip = ZipFile.Open(outputPackage.FullName, ZipArchiveMode.Read);

            zip.Entries.Should().Contain(e => e.FullName == "TestLibraryWithConfiguration.nuspec");

            var manifestReader = new StreamReader(zip.Entries.First(e => e.FullName == "TestLibraryWithConfiguration.nuspec").Open());

            var nuspecXml = XDocument.Parse(manifestReader.ReadToEnd());

            var node = nuspecXml.Descendants().Single(e => e.Name.LocalName == "serviceable");

            Assert.AreEqual("true", node.Value);
        }

        [TestMethod]
        public void ItPacksAppWhenRestoringToSpecificPackageDirectory()
        {
            var rootPath = Path.Combine(TestAssetsManager.CreateTestDirectory().Path, "TestProject");
            Directory.CreateDirectory(rootPath);
            var rootDir = new DirectoryInfo(rootPath);

            string dir = "pkgs";

            new DotnetNewCommand(Log, "console", "-o", rootPath, "--no-restore")
                .WithVirtualHive()
                .WithWorkingDirectory(rootPath)
                .Execute()
                .Should()
                .Pass();

            new DotnetRestoreCommand(Log, rootPath)
                .Execute("--packages", dir)
                .Should()
                .Pass();

            new DotnetPackCommand(Log)
                .WithWorkingDirectory(rootPath)
                .Execute("--no-restore")
                .Should()
                .Pass();

            new DirectoryInfo(Path.Combine(rootPath, "bin"))
                .Should().HaveFilesMatching("*.nupkg", SearchOption.AllDirectories);
        }

        [TestMethod]
        public void DotnetPackDoesNotPrintCopyrightInfo()
        {
            var testInstance = TestAssetsManager.CopyTestAsset("MSBuildTestApp")
                .WithSource();

            var result = new DotnetPackCommand(Log)
                .WithWorkingDirectory(testInstance.Path)
                .Execute("--nologo");

            result.Should().Pass();

            if (!SdkTestContext.IsLocalized())
            {
                result.Should().NotHaveStdOutContaining("Copyright (C) Microsoft Corporation. All rights reserved.");
            }
        }

        [TestMethod]
        public void DotnetPackAcceptsRuntimeOption()
        {
            var testInstance = TestAssetsManager.CopyTestAsset("TestAppSimple")
                .WithSource();

            var result = new DotnetPackCommand(Log)
                .WithWorkingDirectory(testInstance.Path)
                .Execute("--runtime", "unknown");

            result.Should().Fail()
                .And.HaveStdOutContaining("NETSDK1083");
        }

        [TestMethod]
        public void DotnetPack_AcceptsVersionOption()
        {
            var testInstance = TestAssetsManager.CopyTestAsset("TestNuspecProject")
                .WithSource();
            string nuspecPath = Path.Combine(testInstance.Path, "PackNoCsproj.nuspec");
            var result = new DotnetPackCommand(Log)
                .WithWorkingDirectory(testInstance.Path)
                .Execute(nuspecPath, "--property", "id=PackNoCsproj",
                "--property", "authors=CustomAuthor", "--version", "1.2.3");

            result.Should().Pass();

            var outputDir = new DirectoryInfo(testInstance.Path);
            outputDir.Should().Exist()
                .And.HaveFile("PackNoCsproj.1.2.3.nupkg");

            var nupkgPath = Path.Combine(testInstance.Path, "PackNoCsproj.1.2.3.nupkg");
            File.Exists(nupkgPath).Should().BeTrue("The package should be created with the specified version.");

            using (var nupkgReader = new PackageArchiveReader(nupkgPath))
            {
                var nuspecReader = nupkgReader.NuspecReader;
                nuspecReader.Should().NotBeNull();

                nuspecReader.GetVersion().ToNormalizedString().Should().Be("1.2.3", "The package should contain the custom version");
            }
        }

        [TestMethod]
        public void DotnetPack_FailsWhenVersionOptionHasNoValue()
        {
            var testInstance = TestAssetsManager.CopyTestAsset("TestNuspecProject")
                .WithSource();
            string nuspecPath = Path.Combine(testInstance.Path, "PackNoCsproj.nuspec");
            var result = new DotnetPackCommand(Log)
                .WithWorkingDirectory(testInstance.Path)
                .Execute(nuspecPath, "--property", "id=PackNoCsproj","--property", "authors=author", "--version");

            result.Should().Fail();
            result.StdErr.Should().Contain("Required argument missing for option: '--version'.");
        }

        [TestMethod]
        public void DotnetPack_AcceptsCustomProperties()
        {
            var testInstance = TestAssetsManager.CopyTestAsset("TestNuspecProject")
                .WithSource();

            string nuspecPath = Path.Combine(testInstance.Path, "PackNoCsproj.nuspec");

            var result = new DotnetPackCommand(Log)
                .WithWorkingDirectory(testInstance.Path)
                .Execute(
                nuspecPath, "--property", "id=CustomID",
                "--property", "authors=CustomAuthor"
                );

            result.Should().Pass();

            var nupkgPath = Path.Combine(testInstance.Path, "CustomID.1.0.0.nupkg");
            File.Exists(nupkgPath).Should().BeTrue("The package should be created with the custom id.");

            using (var nupkgReader = new PackageArchiveReader(nupkgPath))
            {
                var nuspecReader = nupkgReader.NuspecReader;
                nuspecReader.Should().NotBeNull();

                nuspecReader.GetId().Should().Be("CustomID", "The nuspec file should contain the custom id");
                nuspecReader.GetAuthors().Should().Be("CustomAuthor", "The nuspec file should contain the custom author");
            }
        }

        [TestMethod]
        [DataRow("Debug")]
        [DataRow("Release")]
        public void DotnetPack_AcceptsConfigurationOption(string configuration)
        {
            var testInstance = TestAssetsManager.CopyTestAsset("TestNuspecWithConfigFiles")
                .WithSource();
            string nuspecPath = Path.Combine(testInstance.Path, "TestingPackWithConfig.nuspec");

            var configDir = Path.Combine(testInstance.Path, "bin", configuration);
            Directory.CreateDirectory(configDir);
            File.WriteAllText(Path.Combine(configDir, "libraryclass.cs"), "// dummy source file for test");

            var result = new DotnetPackCommand(Log)
                .WithWorkingDirectory(testInstance.Path)
                .Execute(nuspecPath, "--configuration", configuration);
            result.Should().Pass();

            var outputPackage = new FileInfo(Path.Combine(testInstance.Path, "TestPackWithConfig.1.0.0.nupkg"));
            outputPackage.Should().Exist();

            using (var stream = outputPackage.OpenRead())
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Read))
            {
                var expectedPdbPath = "lib/net40/libraryclass.cs";
                archive.Entries.Should().Contain(e => e.FullName == expectedPdbPath);
            }
        }

        [TestMethod]
        [DataRow("lowercase", "-p:configuration=Debug", false, "Release", "Debug")]
        [DataRow("alias", "/property:CONFIGURATION=Debug", false, "Release", "Debug")]
        [DataRow("grouped", "-p:Other=Value;Configuration=Debug", false, "Release", "Debug")]
        [DataRow("explicit", "-p:Configuration=Debug", true, "Release", "Explicit")]
        [DataRow("environment", "-p:Other=Value", false, "Release", "Release")]
        [DataRow("fallback", "-p:Other=Value", false, "", "Debug")]
        public void DotnetPack_NuspecConfigurationPrecedence(string identifier, string property, bool explicitConfiguration, string environmentConfiguration, string expectedConfiguration)
        {
            var testInstance = TestAssetsManager.CopyTestAsset("TestNuspecWithConfigFiles",
                identifier: identifier).WithSource();
            var configDir = Path.Combine(testInstance.Path, "bin", expectedConfiguration);
            Directory.CreateDirectory(configDir);
            File.WriteAllText(Path.Combine(configDir, "libraryclass.cs"), "// dummy source file for test");
            string[] arguments = explicitConfiguration ? [property, "-c", expectedConfiguration] : [property];

            new DotnetPackCommand(Log)
                .WithWorkingDirectory(testInstance.Path)
                .WithEnvironmentVariable("Configuration", environmentConfiguration)
                .Execute(["TestingPackWithConfig.nuspec", .. arguments])
                .Should().Pass();

            using var archive = ZipFile.OpenRead(Path.Combine(testInstance.Path, "TestPackWithConfig.1.0.0.nupkg"));
            archive.Entries.Should().Contain(e => e.FullName == "lib/net40/libraryclass.cs");
        }

        [TestMethod]
        public void DotnetPack_AcceptsOutputOption()
        {
            var testInstance = TestAssetsManager.CopyTestAsset("TestNuspecProject")
                .WithSource();
            string nuspecPath = Path.Combine(testInstance.Path, "PackNoCsproj.nuspec");
            string outputDirPath = Path.Combine(testInstance.Path, "output");

            var result = new DotnetPackCommand(Log)
                .WithWorkingDirectory(testInstance.Path)
                .Execute(nuspecPath, "--property", "id=PackNoCsproj",
                "--property", "authors=CustomAuthor", "--output", outputDirPath);
            result.Should().Pass();
            var outputDir = new DirectoryInfo(outputDirPath);
            outputDir.Should().Exist()
                .And.HaveFile("PackNoCsproj.1.0.0.nupkg");

            var nupkgPath = Path.Combine(outputDirPath, "PackNoCsproj.1.0.0.nupkg");
            File.Exists(nupkgPath).Should().BeTrue("The package should be created in the specified output directory.");
            using var zip = ZipFile.OpenRead(nupkgPath);
            var nuspecEntry = zip.Entries.FirstOrDefault(e => e.FullName.EndsWith(".nuspec"));
            nuspecEntry.Should().NotBeNull("The .nuspec file should exist in the package.");
        }

        [TestMethod]
        public void DotnetPack_FailsForNonExistentNuspec()
        {
            var testInstance = TestAssetsManager.CopyTestAsset("TestNuspecProject")
                .WithSource();
            string nuspecPath = Path.Combine(testInstance.Path, "NonExistent.nuspec");

            var result = new DotnetPackCommand(Log)
                .WithWorkingDirectory(testInstance.Path)
                .Execute(nuspecPath);

            result.Should().Fail();            
        }

        [TestMethod]
        public void DotnetPack_AppliesDefaultExcludesToNuspecByDefault()
        {
            var testInstance = TestAssetsManager.CopyTestAsset("TestNuspecWithDefaultExcludes")
                .WithSource();
            string nuspecPath = Path.Combine(testInstance.Path, "PackDefaultExcludes.nuspec");

            var result = new DotnetPackCommand(Log)
                .WithWorkingDirectory(testInstance.Path)
                .Execute(nuspecPath);

            result.Should().Pass();

            var nupkgPath = Path.Combine(testInstance.Path, "PackDefaultExcludes.1.0.0.nupkg");
            using var zip = ZipFile.OpenRead(nupkgPath);
            zip.Entries.Should().Contain(e => e.FullName == "content/one.txt");
            zip.Entries.Should().NotContain(e => e.FullName == "content/.dotfile");
        }

        [TestMethod]
        public void DotnetPack_AcceptsNoDefaultExcludesOption()
        {
            var testInstance = TestAssetsManager.CopyTestAsset("TestNuspecWithDefaultExcludes")
                .WithSource();
            string nuspecPath = Path.Combine(testInstance.Path, "PackDefaultExcludes.nuspec");

            var result = new DotnetPackCommand(Log)
                .WithWorkingDirectory(testInstance.Path)
                .Execute(nuspecPath, "--no-default-excludes");

            result.Should().Pass();

            var nupkgPath = Path.Combine(testInstance.Path, "PackDefaultExcludes.1.0.0.nupkg");
            using var zip = ZipFile.OpenRead(nupkgPath);
            zip.Entries.Should().Contain(e => e.FullName == "content/one.txt");
            zip.Entries.Should().Contain(e => e.FullName == "content/.dotfile");
        }
    }
}
