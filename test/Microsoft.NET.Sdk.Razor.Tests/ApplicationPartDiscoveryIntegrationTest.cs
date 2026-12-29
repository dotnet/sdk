// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#nullable disable

namespace Microsoft.NET.Sdk.Razor.Tests
{
    [TestClass]
    public class ApplicationPartDiscoveryIntegrationTest : AspNetSdkTest
    {
        [TestMethod]
        [CoreMSBuildOnly]
        public void Build_ProjectWithDependencyThatReferencesMvc_AddsAttribute_WhenBuildingUsingDotnetMsbuild()
            => Build_ProjectWithDependencyThatReferencesMvc_AddsAttribute();

        private void Build_ProjectWithDependencyThatReferencesMvc_AddsAttribute()
        {
            var testAsset = "RazorAppWithP2PReference";
            var projectDirectory = CreateAspNetSdkTestAsset(testAsset);

            var build = new BuildCommand(projectDirectory, "AppWithP2PReference");
            build.Execute().Should().Pass();

            var intermediateOutputPath = build.GetIntermediateDirectory(DefaultTfm, "Debug").ToString();
            var outputPath = build.GetOutputDirectory(DefaultTfm, "Debug").ToString();

            new FileInfo(Path.Combine(intermediateOutputPath, "AppWithP2PReference.MvcApplicationPartsAssemblyInfo.cs")).Should().Exist();
            new FileInfo(Path.Combine(intermediateOutputPath, "AppWithP2PReference.MvcApplicationPartsAssemblyInfo.cs")).Should().Contain("[assembly: Microsoft.AspNetCore.Mvc.ApplicationParts.ApplicationPartAttribute(\"ClassLibrary\")]");
            new FileInfo(Path.Combine(outputPath, "AppWithP2PReference.dll")).AssemblyShould().HaveAttribute("Microsoft.AspNetCore.Mvc.ApplicationParts.ApplicationPartAttribute");
        }

        [TestMethod]
        public void Build_ProjectWithoutMvcReferencingDependencies_DoesNotGenerateAttribute()
        {
            var testAsset = "RazorSimpleMvc";
            var projectDirectory = CreateAspNetSdkTestAsset(testAsset);

            var build = new BuildCommand(projectDirectory);
            build.Execute().Should().Pass();

            string intermediateOutputPath = Path.Combine(build.GetBaseIntermediateDirectory().FullName, "Debug", DefaultTfm);

            File.Exists(Path.Combine(intermediateOutputPath, "SimpleMvc.MvcApplicationPartsAssemblyInfo.cs")).Should().BeFalse(); ;

            // We should produced a cache file for build incrementalism
            File.Exists(Path.Combine(intermediateOutputPath, "SimpleMvc.MvcApplicationPartsAssemblyInfo.cache")).Should().BeTrue();
        }

        // Regression test for https://github.com/dotnet/aspnetcore/issues/11315
        [TestMethod]
        public void BuildIncrementalism_CausingRecompilation_WhenApplicationPartAttributeIsGenerated()
        {
            var testAsset = "RazorAppWithP2PReference";
            var projectDirectory = CreateAspNetSdkTestAsset(testAsset);

            var build = new BuildCommand(projectDirectory, "AppWithP2PReference");
            build.Execute().Should().Pass();

            string intermediateOutputPath = build.GetIntermediateDirectory(DefaultTfm, "Debug").ToString();
            string outputPath = build.GetOutputDirectory(DefaultTfm, "Debug").ToString();

            var generatedAttributeFile = Path.Combine(intermediateOutputPath, "AppWithP2PReference.MvcApplicationPartsAssemblyInfo.cs");
            File.Exists(generatedAttributeFile).Should().BeTrue();
            new FileInfo(generatedAttributeFile).Should().Contain("[assembly: Microsoft.AspNetCore.Mvc.ApplicationParts.ApplicationPartAttribute(\"ClassLibrary\")]");

            var thumbPrint = FileThumbPrint.Create(generatedAttributeFile);

            // Touch a file in the main app which should call recompilation, but not the Mvc discovery tasks to re-run.
            File.AppendAllText(Path.Combine(build.ProjectRootPath, "Program.cs"), " ");

            build = new BuildCommand(projectDirectory, "AppWithP2PReference");
            build.ExecuteWithoutRestore().Should().Pass();

            File.Exists(generatedAttributeFile).Should().BeTrue();
            Assert.AreEqual(thumbPrint, FileThumbPrint.Create(generatedAttributeFile));
            new FileInfo(Path.Combine(outputPath, "AppWithP2PReference.dll")).AssemblyShould().HaveAttribute("Microsoft.AspNetCore.Mvc.ApplicationParts.ApplicationPartAttribute");
        }

        [TestMethod]
        public void DesignTimeBuild_AfterBuild_IncludesGeneratedApplicationPartsFileInCompile()
        {
            var testAsset = "RazorAppWithP2PReference";
            var projectDirectory = CreateAspNetSdkTestAsset(testAsset);

            var build = new BuildCommand(projectDirectory, "AppWithP2PReference");
            build.Execute().Should().Pass();

            string intermediateOutputPath = build.GetIntermediateDirectory(DefaultTfm, "Debug").ToString();
            string generatedAttributeFile = Path.Combine(intermediateOutputPath, "AppWithP2PReference.MvcApplicationPartsAssemblyInfo.cs");
            string cacheFile = Path.Combine(intermediateOutputPath, "AppWithP2PReference.MvcApplicationPartsAssemblyInfo.cache");
            FileThumbPrint generatedAttributeThumbPrint = FileThumbPrint.Create(generatedAttributeFile);
            FileThumbPrint cacheThumbPrint = FileThumbPrint.Create(cacheFile);

            var designTimeBuild = new GetValuesCommand(Log, Path.Combine(projectDirectory.Path, "AppWithP2PReference"), DefaultTfm, "Compile", GetValuesCommand.ValueType.Item);
            designTimeBuild.ExecuteWithoutRestore(GetDesignTimeBuildArguments()).Should().Pass();

            designTimeBuild.GetValues().Should().Contain(value => value.EndsWith("AppWithP2PReference.MvcApplicationPartsAssemblyInfo.cs", StringComparison.OrdinalIgnoreCase));

            // A design-time build must not regenerate the attributes or update the up-to-date marker.
            Assert.AreEqual(generatedAttributeThumbPrint, FileThumbPrint.Create(generatedAttributeFile));
            Assert.AreEqual(cacheThumbPrint, FileThumbPrint.Create(cacheFile));
        }

        [TestMethod]
        public void DesignTimeBuild_BeforeBuild_DoesNotPreventApplicationPartDiscoveryInBuild()
        {
            var testAsset = "RazorAppWithP2PReference";
            var projectDirectory = CreateAspNetSdkTestAsset(testAsset);

            var designTimeBuild = new GetValuesCommand(Log, Path.Combine(projectDirectory.Path, "AppWithP2PReference"), DefaultTfm, "Compile", GetValuesCommand.ValueType.Item);
            designTimeBuild.Execute(GetDesignTimeBuildArguments()).Should().Pass();

            designTimeBuild.GetValues().Should().NotContain(value => value.EndsWith("AppWithP2PReference.MvcApplicationPartsAssemblyInfo.cs", StringComparison.OrdinalIgnoreCase));

            // The IDE must rerun design-time builds once a build creates the file.
            var designTimeBuildInputs = new GetValuesCommand(Log, Path.Combine(projectDirectory.Path, "AppWithP2PReference"), DefaultTfm, "AdditionalDesignTimeBuildInput", GetValuesCommand.ValueType.Item)
            {
                ShouldCompile = false,
            };
            designTimeBuildInputs.ExecuteWithoutRestore(GetDesignTimeBuildArguments()).Should().Pass();
            designTimeBuildInputs.GetValues().Should().Contain(value => value.EndsWith("AppWithP2PReference.MvcApplicationPartsAssemblyInfo.cs", StringComparison.OrdinalIgnoreCase));

            var build = new BuildCommand(projectDirectory, "AppWithP2PReference");
            string intermediateOutputPath = build.GetIntermediateDirectory(DefaultTfm, "Debug").ToString();
            File.Exists(Path.Combine(intermediateOutputPath, "AppWithP2PReference.MvcApplicationPartsAssemblyInfo.cs")).Should().BeFalse();
            File.Exists(Path.Combine(intermediateOutputPath, "AppWithP2PReference.MvcApplicationPartsAssemblyInfo.cache")).Should().BeFalse();

            build.ExecuteWithoutRestore().Should().Pass();

            string outputPath = build.GetOutputDirectory(DefaultTfm, "Debug").ToString();
            new FileInfo(Path.Combine(intermediateOutputPath, "AppWithP2PReference.MvcApplicationPartsAssemblyInfo.cs")).Should().Contain("[assembly: Microsoft.AspNetCore.Mvc.ApplicationParts.ApplicationPartAttribute(\"ClassLibrary\")]");
            new FileInfo(Path.Combine(outputPath, "AppWithP2PReference.dll")).AssemblyShould().HaveAttribute("Microsoft.AspNetCore.Mvc.ApplicationParts.ApplicationPartAttribute");
        }

        private static string[] GetDesignTimeBuildArguments() =>
        [
            "/p:DesignTimeBuild=true",
            "/p:SkipCompilerExecution=true",
            "/p:ProvideCommandLineArgs=true",
            "/p:BuildProjectReferences=false",
        ];
    }
}
