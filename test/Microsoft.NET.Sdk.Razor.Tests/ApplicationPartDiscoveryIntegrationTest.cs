// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#nullable disable

using Microsoft.NET.TestFramework.Utilities;

namespace Microsoft.NET.Sdk.Razor.Tests
{
    [TestClass]
    public class ApplicationPartDiscoveryIntegrationTest : AspNetSdkTest
    {
        private const string ApplicationPartAttribute = "ApplicationPartAttribute";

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

            // C# projects use a source generator rather than writing a file to obj.
            new FileInfo(Path.Combine(intermediateOutputPath, "AppWithP2PReference.MvcApplicationPartsAssemblyInfo.cs")).Should().NotExist();
            PeReaderUtils.GetAssemblyAttributeValue(Path.Combine(outputPath, "AppWithP2PReference.dll"), ApplicationPartAttribute).Should().Be("ClassLibrary");
        }

        [TestMethod]
        public void Build_ProjectWithDependencyThatReferencesMvc_UsesTarget_WhenSourceGeneratorIsDisabled()
        {
            var testAsset = "RazorAppWithP2PReference";
            var projectDirectory = CreateAspNetSdkTestAsset(testAsset);

            var build = new BuildCommand(projectDirectory, "AppWithP2PReference");
            build.Execute("/p:UseMvcApplicationPartsSourceGenerator=false").Should().Pass();

            var intermediateOutputPath = build.GetIntermediateDirectory(DefaultTfm, "Debug").ToString();
            var outputPath = build.GetOutputDirectory(DefaultTfm, "Debug").ToString();

            new FileInfo(Path.Combine(intermediateOutputPath, "AppWithP2PReference.MvcApplicationPartsAssemblyInfo.cs")).Should().Contain("[assembly: Microsoft.AspNetCore.Mvc.ApplicationParts.ApplicationPartAttribute(\"ClassLibrary\")]");
            PeReaderUtils.GetAssemblyAttributeValue(Path.Combine(outputPath, "AppWithP2PReference.dll"), ApplicationPartAttribute).Should().Be("ClassLibrary");
        }

        [TestMethod]
        public void Build_FSharpProjectWithDependencyThatReferencesMvc_UsesTarget()
        {
            var testAsset = "RazorAppWithP2PReference";
            var projectDirectory = CreateAspNetSdkTestAsset(testAsset);

            // F# has no source generators, so the target must keep generating the attributes.
            string appDirectory = Path.Combine(projectDirectory.TestRoot, "FSharpApp");
            Directory.CreateDirectory(appDirectory);
            File.WriteAllText(Path.Combine(appDirectory, "FSharpApp.fsproj"), $"""
                <Project Sdk="Microsoft.NET.Sdk.Web">
                  <PropertyGroup>
                    <TargetFramework>{DefaultTfm}</TargetFramework>
                    <UseRazorBuildServer>false</UseRazorBuildServer>
                  </PropertyGroup>
                  <ItemGroup>
                    <Compile Include="Program.fs" />
                  </ItemGroup>
                  <ItemGroup>
                    <ProjectReference Include="..\ClassLibrary\ClassLibrary.csproj" />
                  </ItemGroup>
                </Project>
                """);
            File.WriteAllText(Path.Combine(appDirectory, "Program.fs"), """
                [<EntryPoint>]
                let main _ = 0
                """);

            var build = new BuildCommand(projectDirectory, "FSharpApp");
            build.Execute().Should().Pass();

            var intermediateOutputPath = build.GetIntermediateDirectory(DefaultTfm, "Debug").ToString();
            var outputPath = build.GetOutputDirectory(DefaultTfm, "Debug").ToString();

            new FileInfo(Path.Combine(intermediateOutputPath, "FSharpApp.MvcApplicationPartsAssemblyInfo.fs")).Should().Contain("ApplicationPartAttribute(\"ClassLibrary\")");
            PeReaderUtils.GetAssemblyAttributeValue(Path.Combine(outputPath, "FSharpApp.dll"), ApplicationPartAttribute).Should().Be("ClassLibrary");
        }

        [TestMethod]
        public void Build_ProjectWithoutMvcReferencingDependencies_DoesNotGenerateAttribute()
        {
            var testAsset = "RazorSimpleMvc";
            var projectDirectory = CreateAspNetSdkTestAsset(testAsset);

            var build = new BuildCommand(projectDirectory);
            build.Execute().Should().Pass();

            var outputPath = build.GetOutputDirectory(DefaultTfm, "Debug").ToString();

            PeReaderUtils.GetAssemblyAttributeValue(Path.Combine(outputPath, "SimpleMvc.dll"), ApplicationPartAttribute).Should().BeNull();
        }

        [TestMethod]
        public void DesignTimeBuild_IncludesSourceGenerator()
        {
            var testAsset = "RazorAppWithP2PReference";
            var projectDirectory = CreateAspNetSdkTestAsset(testAsset);

            var command = new GetValuesCommand(Log, Path.Combine(projectDirectory.TestRoot, "AppWithP2PReference"), DefaultTfm, "Analyzer", GetValuesCommand.ValueType.Item)
            {
                ShouldCompile = false,
                Properties = { ["DesignTimeBuild"] = "true" },
            };
            command.Execute().Should().Pass();

            command.GetValues().Should().Contain(analyzer => Path.GetFileName(analyzer) == "Microsoft.NET.Sdk.Razor.ApplicationPartsGenerator.dll");
        }

        // Regression test for https://github.com/dotnet/aspnetcore/issues/11315
        [TestMethod]
        public void BuildIncrementalism_CausingRecompilation_WhenApplicationPartAttributeIsGenerated()
        {
            var testAsset = "RazorAppWithP2PReference";
            var projectDirectory = CreateAspNetSdkTestAsset(testAsset);

            var build = new BuildCommand(projectDirectory, "AppWithP2PReference");
            build.Execute().Should().Pass();

            string outputPath = build.GetOutputDirectory(DefaultTfm, "Debug").ToString();
            string assemblyPath = Path.Combine(outputPath, "AppWithP2PReference.dll");

            PeReaderUtils.GetAssemblyAttributeValue(assemblyPath, ApplicationPartAttribute).Should().Be("ClassLibrary");

            // Touch a file in the main app, which should cause recompilation.
            File.AppendAllText(Path.Combine(build.ProjectRootPath, "Program.cs"), " ");

            build = new BuildCommand(projectDirectory, "AppWithP2PReference");
            build.ExecuteWithoutRestore().Should().Pass();

            PeReaderUtils.GetAssemblyAttributeValue(assemblyPath, ApplicationPartAttribute).Should().Be("ClassLibrary");
        }
    }
}