// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Microsoft.NET.Build.Tasks;

namespace Microsoft.NET.Build.Tests;

[TestClass]
public class PlatformPackageTests : SdkTest
{
    private const string MockAndroidVersion = "37.2.0-mock";
    private const string MockApiLevel = "37.2";

    [TestMethod]
    [DataRow(true, false)]
    [DataRow(false, true)]
    public void It_builds_and_packs_android_library_without_workloads(bool enableWorkloadResolver, bool privateAssetsAll)
    {
        string tfm = $"{ToolsetInfo.CurrentTargetFramework}-android";
        TestProject testProject = new()
        {
            Name = "AndroidLib",
            TargetFrameworks = tfm,
        };
        testProject.PackageReferences.Add(new TestPackageReference(
            "Microsoft.Android",
            MockAndroidVersion,
            privateAssets: privateAssetsAll ? "all" : null));
        testProject.PropertiesToRecord.AddRange([
            "TargetPlatformPackageId",
            "TargetPlatformVersion",
            "EffectiveTargetPlatformVersion",
            "MicrosoftAndroidSdkTargetsImported",
        ]);
        testProject.SourceFiles["AndroidCheck.cs"] = """
            #if !ANDROID || !ANDROID37_2 || !ANDROID36_0_OR_GREATER || !ANDROID37_2_OR_GREATER
            #error Expected Android implicit platform defines were not set.
            #endif
            public class AndroidCheck { }
            """;

        TestAsset testAsset = TestAssetsManager.CreateTestProject(testProject, identifier: $"{enableWorkloadResolver}_{privateAssetsAll}");
        ConfigureOfflineMockAndroidFeed(testAsset);

        string resolverValue = enableWorkloadResolver ? "true" : "false";

        new RestoreCommand(testAsset)
            .WithEnvironmentVariable("MSBuildEnableWorkloadResolver", resolverValue)
            .Execute("-nr:false")
            .Should()
            .Pass();

        BuildCommand buildCommand = new(testAsset);
        buildCommand.WithEnvironmentVariable("MSBuildEnableWorkloadResolver", resolverValue);
        buildCommand
            .ExecuteWithoutRestore("-nr:false")
            .Should()
            .Pass();

        Dictionary<string, string> properties = testProject.GetPropertyValues(testAsset.TestRoot, targetFramework: tfm);
        properties["TargetPlatformPackageId"].Should().Be("Microsoft.Android");
        properties["TargetPlatformVersion"].Should().Be(MockApiLevel);
        properties["EffectiveTargetPlatformVersion"].Should().Be(MockApiLevel);
        properties["MicrosoftAndroidSdkTargetsImported"].Should().Be("true");

        PackCommand packCommand = new(testAsset);
        packCommand
            .WithEnvironmentVariable("MSBuildEnableWorkloadResolver", resolverValue)
            .Execute("-nr:false", "/p:NoBuild=true", "/p:PackRelease=false")
            .Should()
            .Pass();

        if (enableWorkloadResolver)
        {
            GetValuesCommand suggestedWorkloads = new(testAsset, "SuggestedWorkload", GetValuesCommand.ValueType.Item)
            {
                DependsOnTargets = "GetSuggestedWorkloads",
                ShouldRestore = false,
            };
            suggestedWorkloads
                .WithEnvironmentVariable("MSBuildEnableWorkloadResolver", resolverValue)
                .Execute("-nr:false")
                .Should()
                .Pass();
            suggestedWorkloads.GetValues().Should().BeEmpty();
        }

        using ZipArchive nupkg = ZipFile.OpenRead(packCommand.GetNuGetPackage("AndroidLib", configuration: "Debug"));
        ZipArchiveEntry? nuspecEntry = nupkg.GetEntry("AndroidLib.nuspec");
        Assert.IsNotNull(nuspecEntry);
        using StreamReader reader = new(nuspecEntry.Open(), Encoding.UTF8);
        string nuspecXml = reader.ReadToEnd();

        if (privateAssetsAll)
        {
            nuspecXml.Should().NotContain("id=\"Microsoft.Android\"");
        }
        else
        {
            nuspecXml.Should().Contain("id=\"Microsoft.Android\"");
        }
    }

    [TestMethod]
    public void It_computes_restore_and_build_properties_for_android_application()
    {
        TestProject testProject = new()
        {
            Name = "AndroidApp",
            TargetFrameworks = $"{ToolsetInfo.CurrentTargetFramework}-android",
            IsExe = true,
        };
        testProject.PackageReferences.Add(new TestPackageReference("Microsoft.Android", MockAndroidVersion));

        TestAsset testAsset = TestAssetsManager.CreateTestProject(testProject);
        ConfigureOfflineMockAndroidFeed(testAsset);

        string customTargetsPath = Path.Combine(testAsset.TestRoot, "CustomAfterTfi.targets");
        File.WriteAllText(customTargetsPath, """
            <Project>
              <PropertyGroup>
                <CustomAfterTfiEvaluated>true</CustomAfterTfiEvaluated>
              </PropertyGroup>
            </Project>
            """);
        File.WriteAllText(Path.Combine(testAsset.TestRoot, "Directory.Build.props"), $"""
            <Project>
              <PropertyGroup>
                <AfterTargetFrameworkInferenceTargets>$(AfterTargetFrameworkInferenceTargets);{customTargetsPath}</AfterTargetFrameworkInferenceTargets>
              </PropertyGroup>
            </Project>
            """);
        File.WriteAllText(Path.Combine(testAsset.TestRoot, "Directory.Build.targets"), """
            <Project>
              <Target Name="DumpEvalProps">
                <ItemGroup>
                  <_EvalLine Include="CustomAfterTfiEvaluated=$(CustomAfterTfiEvaluated)" />
                  <_EvalLine Include="TargetPlatformVersion=$(TargetPlatformVersion)" />
                  <_EvalLine Include="RuntimeIdentifiers=$([MSBuild]::Escape('$(RuntimeIdentifiers)'))" />
                  <_EvalLine Include="UseCurrentRuntimeIdentifier=$(UseCurrentRuntimeIdentifier)" />
                  <_EvalLine Include="UseDefaultPublishRuntimeIdentifier=$(UseDefaultPublishRuntimeIdentifier)" />
                  <_EvalLine Include="EnableSingleFileAnalyzer=$(EnableSingleFileAnalyzer)" />
                  <_EvalLine Include="PublishReadyToRun=$(PublishReadyToRun)" />
                  <_EvalLine Include="_IsPublishing=$(_IsPublishing)" />
                  <_EvalLine Include="PublishAotUsingRuntimePack=$(PublishAotUsingRuntimePack)" />
                </ItemGroup>
                <WriteLinesToFile File="$(EvalOutputFile)" Lines="@(_EvalLine)" Overwrite="true" />
              </Target>
            </Project>
            """);

        Dictionary<string, string> Evaluate(params string[] extraArgs)
        {
            string propsFile = Path.Combine(testAsset.TestRoot, $"eval-{Guid.NewGuid():N}.txt");
            new MSBuildCommand(testAsset, "DumpEvalProps")
                .ExecuteWithoutRestore([$"/p:EvalOutputFile={propsFile}", .. extraArgs])
                .Should()
                .Pass();

            return File.ReadAllLines(propsFile)
                .Select(line => line.Split('=', 2))
                .ToDictionary(parts => parts[0], parts => Uri.UnescapeDataString(parts[1]));
        }

        Dictionary<string, string> debugEval = Evaluate("/p:Configuration=Debug");
        debugEval["CustomAfterTfiEvaluated"].Should().Be("true");
        debugEval["TargetPlatformVersion"].Should().Be(MockApiLevel);
        debugEval["RuntimeIdentifiers"].Should().Be("android-arm64;android-x64");
        debugEval["UseCurrentRuntimeIdentifier"].Should().Be("false");
        debugEval["UseDefaultPublishRuntimeIdentifier"].Should().Be("false");
        debugEval["EnableSingleFileAnalyzer"].Should().Be("true");
        debugEval["PublishReadyToRun"].Should().BeEmpty();
        debugEval["_IsPublishing"].Should().BeEmpty();

        Dictionary<string, string> releaseEval = Evaluate("/p:Configuration=Release");
        releaseEval["EnableSingleFileAnalyzer"].Should().Be("true");
        releaseEval["PublishReadyToRun"].Should().Be("true");
        releaseEval["_IsPublishing"].Should().BeEmpty();

        Dictionary<string, string> nativeAotEval = Evaluate("/p:Configuration=Release", "/p:PublishAot=true");
        nativeAotEval["EnableSingleFileAnalyzer"].Should().Be("true");
        nativeAotEval["_IsPublishing"].Should().Be("true");
        nativeAotEval["PublishAotUsingRuntimePack"].Should().Be("true");
        nativeAotEval["PublishReadyToRun"].Should().BeEmpty();

        Dictionary<string, string> explicitTfmVersionEval = Evaluate($"/p:TargetFramework={ToolsetInfo.CurrentTargetFramework}-android38.0");
        explicitTfmVersionEval["TargetPlatformVersion"].Should().Be("38.0");

        new RestoreCommand(testAsset)
            .Execute("/p:EnableRuntimePackDownload=false", "/p:EnableTargetingPackDownload=false", "/p:IsTrimmable=false", "/p:EnableSingleFileAnalyzer=false")
            .Should()
            .Pass();

        Dictionary<string, string> postRestoreReleaseEval = Evaluate("/p:Configuration=Release");
        postRestoreReleaseEval["PublishReadyToRun"].Should().BeEmpty();
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void It_fails_with_NETSDK1248_when_platform_package_is_missing(bool enableWorkloadResolver)
    {
        string tfm = $"{ToolsetInfo.CurrentTargetFramework}-android";
        string resolverValue = enableWorkloadResolver ? "true" : "false";
        TestProject testProject = new()
        {
            Name = "MissingAndroidPackage",
            TargetFrameworks = tfm,
        };

        TestAsset testAsset = TestAssetsManager.CreateTestProject(testProject, identifier: resolverValue);

        BuildCommand missingPackageBuild = new(testAsset);
        missingPackageBuild.WithEnvironmentVariable("MSBuildEnableWorkloadResolver", resolverValue);
        missingPackageBuild
            .ExecuteWithoutRestore("-nr:false")
            .Should()
            .Fail()
            .And
            .HaveStdOutContaining("NETSDK1248")
            .And
            .HaveStdOutContaining(string.Format(Strings.MissingTargetPlatformPackageReference, "Microsoft.Android", tfm))
            .And
            .NotHaveStdOutContaining("NETSDK1139")
            .And
            .NotHaveStdOutContaining("NETSDK1147")
            .And
            .NotHaveStdOutContaining("NETSDK1208");
    }

    [TestMethod]
    public void It_fails_with_NETSDK1140_for_invalid_android_platform_version()
    {
        TestProject testProject = new()
        {
            Name = "InvalidAndroidVersion",
            TargetFrameworks = $"{ToolsetInfo.CurrentTargetFramework}-android",
        };
        testProject.PackageReferences.Add(new TestPackageReference("Microsoft.Android", MockAndroidVersion));

        TestAsset testAsset = TestAssetsManager.CreateTestProject(testProject);
        ConfigureOfflineMockAndroidFeed(testAsset);

        new RestoreCommand(testAsset)
            .Execute()
            .Should()
            .Pass();

        new BuildCommand(testAsset)
            .ExecuteWithoutRestore("/p:TargetPlatformVersion=99.0")
            .Should()
            .Fail()
            .And
            .HaveStdOutContaining("NETSDK1140")
            .And
            .HaveStdOutContaining(MockApiLevel);
    }

    [TestMethod]
    public void It_supports_net11_android_via_interim_workload_alongside_workload_free_net12()
    {
        string net12AndroidTfm = $"{ToolsetInfo.CurrentTargetFramework}-android";
        TestProject testProject = new()
        {
            Name = "MultiTargetedAndroidLib",
            TargetFrameworks = $"net11.0-android;{net12AndroidTfm}",
        };
        testProject.ProjectChanges.Add(project =>
        {
            XNamespace ns = project.Root!.Name.Namespace;
            project.Root.Add(new XElement(ns + "ItemGroup",
                new XElement(ns + "PackageReference",
                    new XAttribute("Include", "Microsoft.Android"),
                    new XAttribute("Version", MockAndroidVersion),
                    new XAttribute("Condition", "'$(TargetFramework)' != '' and $([MSBuild]::VersionGreaterThanOrEquals($([MSBuild]::GetTargetFrameworkVersion('$(TargetFramework)')), 12.0))"))));
        });

        TestAsset testAsset = TestAssetsManager.CreateTestProject(testProject);
        ConfigureOfflineMockAndroidFeed(testAsset);
        (string manifestRoot, string packRoot) = CreateMockInterimNet12AndroidWorkload(testAsset.TestRoot);

        new RestoreCommand(testAsset)
            .WithEnvironmentVariable("DOTNETSDK_WORKLOAD_MANIFEST_ROOTS", manifestRoot)
            .Execute("-nr:false", $"/p:TargetFramework={net12AndroidTfm}")
            .Should()
            .Pass();

        BuildCommand net12OnlyBuild = new(testAsset);
        net12OnlyBuild.WithEnvironmentVariable("DOTNETSDK_WORKLOAD_MANIFEST_ROOTS", manifestRoot);
        net12OnlyBuild
            .ExecuteWithoutRestore("-nr:false", $"/p:TargetFramework={net12AndroidTfm}")
            .Should()
            .Pass();

        BuildCommand net11MissingWorkloadBuild = new(testAsset);
        net11MissingWorkloadBuild.WithEnvironmentVariable("DOTNETSDK_WORKLOAD_MANIFEST_ROOTS", manifestRoot);
        net11MissingWorkloadBuild
            .ExecuteWithoutRestore("-nr:false", "/p:TargetFramework=net11.0-android")
            .Should()
            .Fail()
            .And
            .HaveStdOutContaining("NETSDK1147")
            .And
            .HaveStdOutContaining("android");

        new RestoreCommand(testAsset)
            .WithEnvironmentVariable("DOTNETSDK_WORKLOAD_MANIFEST_ROOTS", manifestRoot)
            .WithEnvironmentVariable("DOTNETSDK_WORKLOAD_PACK_ROOTS", packRoot)
            .Execute("-nr:false")
            .Should()
            .Pass();

        BuildCommand fullBuild = new(testAsset);
        fullBuild.WithEnvironmentVariable("DOTNETSDK_WORKLOAD_MANIFEST_ROOTS", manifestRoot);
        fullBuild.WithEnvironmentVariable("DOTNETSDK_WORKLOAD_PACK_ROOTS", packRoot);
        fullBuild
            .ExecuteWithoutRestore("-nr:false")
            .Should()
            .Pass();

        // Run GetValuesCommand last because it edits the project file on disk.
        GetValuesCommand requiredWorkloads = new(testAsset, "_ResolvedSuggestedWorkload", GetValuesCommand.ValueType.Item)
        {
            DependsOnTargets = "_GetRequiredWorkloads",
            ShouldRestore = false,
        };
        requiredWorkloads
            .WithEnvironmentVariable("DOTNETSDK_WORKLOAD_MANIFEST_ROOTS", manifestRoot)
            .Execute("-nr:false", "/p:SkipResolvePackageAssets=true")
            .Should()
            .Pass();
        requiredWorkloads.GetValues().Should().BeEquivalentTo("android");
    }

    [TestMethod]
    [DataRow("net10.0-android", true)]
    [DataRow("net9.0-android35.0", false)]
    public void It_fails_with_NETSDK1202_for_eol_android_target_frameworks(string tfm, bool enableWorkloadResolver)
    {
        string expectedWorkloadName = tfm.Split('-')[0] + "-android";
        string resolverValue = enableWorkloadResolver ? "true" : "false";
        TestProject testProject = new()
        {
            Name = "EolAndroid",
            TargetFrameworks = tfm,
        };

        TestAsset testAsset = TestAssetsManager.CreateTestProject(testProject, identifier: $"{tfm}_{enableWorkloadResolver}");

        BuildCommand eolBuild = new(testAsset);
        eolBuild.WithEnvironmentVariable("MSBuildEnableWorkloadResolver", resolverValue);
        eolBuild
            .ExecuteWithoutRestore("-nr:false")
            .Should()
            .Fail()
            .And
            .HaveStdOutContaining("NETSDK1202")
            .And
            .HaveStdOutContaining(expectedWorkloadName)
            .And
            .HaveStdOutContaining("https://aka.ms/maui-support-policy")
            .And
            .NotHaveStdOutContaining("NETSDK1139")
            .And
            .NotHaveStdOutContaining("NETSDK1140")
            .And
            .NotHaveStdOutContaining("NETSDK1147");

        // Disabling CheckEolWorkloads restores normal missing-workload / unsupported-platform checks.
        MSBuildCommand checkDisabled = new(testAsset, "_CheckForInvalidConfigurationAndPlatform");
        checkDisabled.WithEnvironmentVariable("MSBuildEnableWorkloadResolver", resolverValue);
        var checkDisabledResult = checkDisabled.ExecuteWithoutRestore("-nr:false", "/p:CheckEolWorkloads=false");
        checkDisabledResult
            .Should()
            .Fail()
            .And
            .NotHaveStdOutContaining("NETSDK1202");

        if (enableWorkloadResolver)
        {
            (checkDisabledResult.StdOut!.Contains("NETSDK1139", StringComparison.Ordinal) ||
             checkDisabledResult.StdOut!.Contains("NETSDK1147", StringComparison.Ordinal))
                .Should().BeTrue();
        }
        else
        {
            checkDisabledResult.Should().HaveStdOutContaining("NETSDK1208");
        }
    }

    private static void ConfigureOfflineMockAndroidFeed(TestAsset testAsset)
    {
        string feedDir = Path.Combine(testAsset.TestRoot, "mock-feed");
        string packagesDir = Path.Combine(testAsset.TestRoot, "packages");
        Directory.CreateDirectory(feedDir);
        Directory.CreateDirectory(packagesDir);

        string tfm = ToolsetInfo.CurrentTargetFramework;
        string sdkPackageId = $"Microsoft.Android.{tfm}";
        string refPackageId = $"{sdkPackageId}.Ref.{MockApiLevel}";

        string dependenciesXml = $"""
            <group targetFramework="{tfm}-android{MockApiLevel}">
              <dependency id="{sdkPackageId}" version="[{MockAndroidVersion}]" />
              <dependency id="{refPackageId}" version="[{MockAndroidVersion}]" />
            </group>
            """;

        WriteNupkg(feedDir, "Microsoft.Android", MockAndroidVersion, dependenciesXml);

        WriteNupkg(
            feedDir,
            sdkPackageId,
            MockAndroidVersion,
            dependenciesXml: string.Empty,
            ($"buildTransitive/{sdkPackageId}.props", """
                <Project>
                  <PropertyGroup>
                    <AfterTargetFrameworkInferenceTargets>$(AfterTargetFrameworkInferenceTargets);$(MSBuildThisFileDirectory)..\Sdk\Sdk.targets</AfterTargetFrameworkInferenceTargets>
                  </PropertyGroup>
                </Project>
                """),
            ("Sdk/Sdk.targets", $"""
                <Project>
                  <PropertyGroup>
                    <MicrosoftAndroidSdkTargetsImported>true</MicrosoftAndroidSdkTargetsImported>
                    <TargetPlatformIdentifier>Android</TargetPlatformIdentifier>
                    <TargetPlatformSupported>true</TargetPlatformSupported>
                    <TargetPlatformVersion Condition="'$(TargetPlatformVersion)' == ''">{MockApiLevel}</TargetPlatformVersion>
                    <SupportedOSPlatformVersion Condition="'$(SupportedOSPlatformVersion)' == ''">21.0</SupportedOSPlatformVersion>
                  </PropertyGroup>
                  <ItemGroup>
                    <SdkSupportedTargetPlatformVersion Include="36.0" DefineConstantsOnly="true" />
                    <SdkSupportedTargetPlatformVersion Include="{MockApiLevel}" />
                  </ItemGroup>
                </Project>
                """));

        WriteNupkg(
            feedDir,
            refPackageId,
            MockAndroidVersion,
            dependenciesXml: string.Empty,
            ($"ref/{tfm}-android{MockApiLevel}/_._", string.Empty));

        File.WriteAllText(Path.Combine(testAsset.TestRoot, "NuGet.config"), $"""
            <?xml version="1.0" encoding="utf-8"?>
            <configuration>
              <config>
                <add key="globalPackagesFolder" value="{packagesDir}" />
              </config>
              <packageSources>
                <clear />
                <add key="mock-android" value="{feedDir}" />
              </packageSources>
            </configuration>
            """);
    }

    private static (string ManifestRoot, string PackRoot) CreateMockInterimNet12AndroidWorkload(string rootDir)
    {
        string dotnetRoot = Path.GetDirectoryName(SdkTestContext.Current.ToolsetUnderTest.DotNetHostPath)!;
        string sdkManifestsDir = Path.Combine(dotnetRoot, "sdk-manifests");

        // Stage under the active SDK feature band folder (matching PublishTestWorkloads).
        string testWorkloadManifestDir = Directory.EnumerateDirectories(sdkManifestsDir, "Microsoft.NET.Sdk.TestWorkload", SearchOption.AllDirectories).Single();
        string featureBand = Directory.GetParent(testWorkloadManifestDir)!.Name;

        string monoNet11ManifestPath = Directory.EnumerateFiles(sdkManifestsDir, "WorkloadManifest.json", SearchOption.AllDirectories)
            .First(path => path.Contains($"{Path.DirectorySeparatorChar}microsoft.net.workload.mono.toolchain.net11{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase));
        using JsonDocument monoManifestDoc = JsonDocument.Parse(File.ReadAllText(monoNet11ManifestPath));
        string monoTargetsNet11Version = monoManifestDoc.RootElement
            .GetProperty("packs")
            .GetProperty("Microsoft.NET.Runtime.MonoTargets.Sdk.net11")
            .GetProperty("version")
            .GetString()!;

        string manifestRoot = Path.Combine(rootDir, "mock-sdk-manifests");
        string androidManifestDir = Path.Combine(manifestRoot, featureBand, "microsoft.net.sdk.android", MockAndroidVersion);
        Directory.CreateDirectory(androidManifestDir);

        File.WriteAllText(Path.Combine(androidManifestDir, "WorkloadManifest.json"), $$"""
            {
              "version": "{{MockAndroidVersion}}",
              "workloads": {
                "android": {
                  "description": "Interim .NET 12 workload for .NET 11 Android",
                  "packs": [ "Microsoft.Android.Sdk.net11" ],
                  "extends": [ "microsoft-net-runtime-mono-tooling-net11" ]
                }
              },
              "packs": {
                "Microsoft.Android.Sdk.net11": {
                  "kind": "sdk",
                  "version": "36.0.0-mock"
                }
              }
            }
            """);

        File.WriteAllText(Path.Combine(androidManifestDir, "WorkloadManifest.targets"), """
            <Project>
              <Import Project="Sdk.targets" Sdk="Microsoft.Android.Sdk.net11"
                      Condition="'$(TargetPlatformIdentifier)' == 'android' and $([MSBuild]::VersionEquals($(TargetFrameworkVersion), '11.0'))" />
              <ItemGroup Condition="'$(TargetFrameworkIdentifier)' == '.NETCoreApp' and $([MSBuild]::VersionEquals($(TargetFrameworkVersion), '11.0'))">
                <SdkSupportedTargetPlatformIdentifier Include="android" DisplayName="Android" />
              </ItemGroup>
            </Project>
            """);

        string packRoot = Path.Combine(rootDir, "mock-workload-packs");
        string androidNet11SdkDir = Path.Combine(packRoot, "packs", "Microsoft.Android.Sdk.net11", "36.0.0-mock", "Sdk");
        Directory.CreateDirectory(androidNet11SdkDir);
        File.WriteAllText(Path.Combine(androidNet11SdkDir, "Sdk.targets"), """
            <Project>
              <PropertyGroup>
                <TargetPlatformIdentifier>Android</TargetPlatformIdentifier>
                <TargetPlatformSupported>true</TargetPlatformSupported>
                <TargetPlatformVersion Condition="'$(TargetPlatformVersion)' == ''">36.0</TargetPlatformVersion>
              </PropertyGroup>
              <ItemGroup>
                <SdkSupportedTargetPlatformVersion Include="36.0" />
              </ItemGroup>
              <!-- Use the offline net11.0 targeting pack overlaid in the test host. -->
              <Target Name="_AlignMockNet11TargetingPackVersion" BeforeTargets="ProcessFrameworkReferences">
                <ItemGroup>
                  <KnownFrameworkReference Update="Microsoft.NETCore.App">
                    <TargetingPackVersion Condition="'%(KnownFrameworkReference.TargetFramework)' == 'net11.0'">%(KnownFrameworkReference.DefaultRuntimeFrameworkVersion)</TargetingPackVersion>
                  </KnownFrameworkReference>
                </ItemGroup>
              </Target>
            </Project>
            """);

        string monoTargetsNet11SdkDir = Path.Combine(packRoot, "packs", "Microsoft.NET.Runtime.MonoTargets.Sdk", monoTargetsNet11Version, "Sdk");
        Directory.CreateDirectory(monoTargetsNet11SdkDir);
        File.WriteAllText(Path.Combine(monoTargetsNet11SdkDir, "Sdk.props"), "<Project />");
        File.WriteAllText(Path.Combine(monoTargetsNet11SdkDir, "Sdk.targets"), "<Project />");

        return (manifestRoot, packRoot);
    }

    private static void WriteNupkg(string feedDir, string id, string version, string dependenciesXml, params (string EntryPath, string Content)[] files)
    {
        string dependenciesElement = string.IsNullOrEmpty(dependenciesXml)
            ? string.Empty
            : $"<dependencies>\n{dependenciesXml}\n</dependencies>";

        string nuspec = $"""
            <?xml version="1.0" encoding="utf-8"?>
            <package xmlns="http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd">
              <metadata>
                <id>{id}</id>
                <version>{version}</version>
                <authors>Microsoft</authors>
                <description>Mock {id}</description>
                {dependenciesElement}
              </metadata>
            </package>
            """;

        using FileStream stream = File.Create(Path.Combine(feedDir, $"{id}.{version}.nupkg"));
        using ZipArchive zip = new(stream, ZipArchiveMode.Create);
        UTF8Encoding utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

        foreach ((string entryPath, string content) in new[] { ($"{id}.nuspec", nuspec) }.Concat(files))
        {
            ZipArchiveEntry entry = zip.CreateEntry(entryPath);
            using StreamWriter writer = new(entry.Open(), utf8NoBom);
            writer.Write(content);
        }
    }
}
