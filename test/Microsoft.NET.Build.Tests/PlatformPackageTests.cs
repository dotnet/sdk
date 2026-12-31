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
    public void It_builds_android_library_without_workloads()
    {
        string tfm = $"{ToolsetInfo.CurrentTargetFramework}-android";
        TestProject testProject = new()
        {
            Name = "AndroidLib",
            TargetFrameworks = tfm,
        };
        testProject.PackageReferences.Add(new TestPackageReference("Microsoft.Android", MockAndroidVersion));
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

        TestAsset testAsset = TestAssetsManager.CreateTestProject(testProject);
        ConfigureOfflineMockAndroidFeed(testAsset);

        new BuildCommand(testAsset)
            .Execute("-nr:false")
            .Should()
            .Pass();

        Dictionary<string, string> properties = testProject.GetPropertyValues(testAsset.TestRoot, targetFramework: tfm);
        properties["TargetPlatformPackageId"].Should().Be("Microsoft.Android");
        properties["TargetPlatformVersion"].Should().Be(MockApiLevel);
        properties["EffectiveTargetPlatformVersion"].Should().Be(MockApiLevel);
        properties["MicrosoftAndroidSdkTargetsImported"].Should().Be("true");

        GetValuesCommand suggestedWorkloads = new(testAsset, "SuggestedWorkload", GetValuesCommand.ValueType.Item)
        {
            DependsOnTargets = "GetSuggestedWorkloads",
            ShouldRestore = false,
        };
        suggestedWorkloads
            .Execute("-nr:false")
            .Should()
            .Pass();
        suggestedWorkloads.GetValues().Should().BeEmpty();

        BuildCommand noResolverBuild = new(testAsset);
        noResolverBuild.WithEnvironmentVariable("MSBuildEnableWorkloadResolver", "false");
        noResolverBuild
            .ExecuteWithoutRestore("-nr:false", "/t:Rebuild")
            .Should()
            .Pass();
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
              <Target Name="DumpEvalProps" DependsOnTargets="ProcessFrameworkReferences">
                <PropertyGroup>
                  <_PackageReferences>@(PackageReference, ',')</_PackageReferences>
                  <_PackageDownloads>@(PackageDownload, ',')</_PackageDownloads>
                </PropertyGroup>
                <ItemGroup>
                  <_EvalLine Include="CustomAfterTfiEvaluated=$(CustomAfterTfiEvaluated)" />
                  <_EvalLine Include="TargetPlatformVersion=$(TargetPlatformVersion)" />
                  <_EvalLine Include="RuntimeIdentifiers=$([MSBuild]::Escape('$(RuntimeIdentifiers)'))" />
                  <_EvalLine Include="UseCurrentRuntimeIdentifier=$(UseCurrentRuntimeIdentifier)" />
                  <_EvalLine Include="UseDefaultPublishRuntimeIdentifier=$(UseDefaultPublishRuntimeIdentifier)" />
                  <_EvalLine Include="EnableSingleFileAnalyzer=$(EnableSingleFileAnalyzer)" />
                  <_EvalLine Include="PublishTrimmed=$(PublishTrimmed)" />
                  <_EvalLine Include="PublishReadyToRun=$(PublishReadyToRun)" />
                  <_EvalLine Include="_IsPublishing=$(_IsPublishing)" />
                  <_EvalLine Include="PublishAotUsingRuntimePack=$(PublishAotUsingRuntimePack)" />
                  <_EvalLine Include="PackageReferences=$(_PackageReferences)" />
                  <_EvalLine Include="PackageDownloads=$(_PackageDownloads)" />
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
        debugEval["PublishTrimmed"].Should().BeEmpty();
        debugEval["PublishReadyToRun"].Should().BeEmpty();
        debugEval["PackageReferences"].Split(',').Should().Contain("Microsoft.NET.ILLink.Tasks");
        debugEval["PackageDownloads"].Split(',').Should().Contain([
            "Microsoft.NETCore.App.Runtime.android-arm64",
            "Microsoft.NETCore.App.Runtime.android-x64",
        ]);

        Dictionary<string, string> debugSingleRidNoAnalyzer = Evaluate("/p:Configuration=Debug", "/p:RuntimeIdentifier=android-arm64", "/p:EnableSingleFileAnalyzer=false");
        debugSingleRidNoAnalyzer["PackageDownloads"].Split(',').Should().Contain("Microsoft.NETCore.App.Runtime.android-arm64");

        Dictionary<string, string> debugPublishAot = Evaluate("/p:Configuration=Debug", "/p:RuntimeIdentifier=android-arm64", "/p:PublishAot=true");
        debugPublishAot["_IsPublishing"].Should().BeEmpty();
        debugPublishAot["PublishAotUsingRuntimePack"].Should().Be("true");
        debugPublishAot["PackageDownloads"].Split(',').Should().Contain("Microsoft.NETCore.App.Runtime.android-arm64");

        // Even with EnableSingleFileAnalyzer=false, Release CoreCLR still trims and requests ILLink + Crossgen2.
        Dictionary<string, string> releaseEval = Evaluate("/p:Configuration=Release", "/p:EnableSingleFileAnalyzer=false");
        releaseEval["PublishTrimmed"].Should().Be("true");
        releaseEval["PublishReadyToRun"].Should().Be("true");
        releaseEval["_IsPublishing"].Should().BeEmpty();
        releaseEval["PackageReferences"].Split(',').Should().Contain("Microsoft.NET.ILLink.Tasks");
        string[] releaseDownloads = releaseEval["PackageDownloads"].Split(',');
        releaseDownloads.Should().Contain([
            "Microsoft.NETCore.App.Runtime.android-arm64",
            "Microsoft.NETCore.App.Runtime.android-x64",
        ]);
        releaseDownloads.Should().Contain(id => id.StartsWith("Microsoft.NETCore.App.Crossgen2.", StringComparison.Ordinal));

        Dictionary<string, string> nativeAotEval = Evaluate($"/p:TargetFramework={ToolsetInfo.CurrentTargetFramework}-android38.0", "/p:Configuration=Release", "/p:PublishAot=true");
        nativeAotEval["TargetPlatformVersion"].Should().Be("38.0");
        nativeAotEval["_IsPublishing"].Should().Be("true");
        nativeAotEval["PublishAotUsingRuntimePack"].Should().Be("true");
        nativeAotEval["PublishReadyToRun"].Should().BeEmpty();
        nativeAotEval["PackageReferences"].Split(',').Should().Contain(["Microsoft.NET.ILLink.Tasks", "Microsoft.DotNet.ILCompiler"]);
        string[] nativeAotDownloads = nativeAotEval["PackageDownloads"].Split(',');
        nativeAotDownloads.Should().Contain([
            "Microsoft.NETCore.App.Runtime.NativeAOT.android-arm64",
            "Microsoft.NETCore.App.Runtime.NativeAOT.android-x64",
        ]);
        nativeAotDownloads.Should().Contain(id => id.EndsWith(".Microsoft.DotNet.ILCompiler", StringComparison.Ordinal));
        nativeAotDownloads.Should().NotContain(id => id.StartsWith("Microsoft.NETCore.App.Crossgen2.", StringComparison.Ordinal));

        new RestoreCommand(testAsset)
            .Execute("/p:EnableRuntimePackDownload=false", "/p:EnableTargetingPackDownload=false", "/p:PublishTrimmed=false", "/p:IsTrimmable=false", "/p:EnableSingleFileAnalyzer=false")
            .Should()
            .Pass();

        Dictionary<string, string> postRestoreReleaseEval = Evaluate("/p:Configuration=Release");
        postRestoreReleaseEval["PublishTrimmed"].Should().BeEmpty();
        postRestoreReleaseEval["PublishReadyToRun"].Should().BeEmpty();
    }

    [TestMethod]
    [DataRow("android", "Microsoft.Android", true, false)]
    [DataRow("android", "Microsoft.Android", false, false)]
    [DataRow("ios", "Microsoft.iOS", true, false)]
    [DataRow("tvos", "Microsoft.tvOS", true, false)]
    [DataRow("maccatalyst", "Microsoft.MacCatalyst", true, false)]
    [DataRow("macos", "Microsoft.macOS", true, false)]
    [DataRow("ios", "Microsoft.iOS", false, false)]
    [DataRow("ios", "Microsoft.iOS", true, true)]
    public void It_fails_with_NETSDK1248_when_platform_package_is_missing(string platform, string packageId, bool enableWorkloadResolver, bool manifestSupportsPlatform)
    {
        string tfm = $"{ToolsetInfo.CurrentTargetFramework}-{platform}";
        string resolverValue = enableWorkloadResolver ? "true" : "false";
        TestProject testProject = new()
        {
            Name = "MissingPlatformPackage",
            TargetFrameworks = tfm,
        };

        if (manifestSupportsPlatform)
        {
            // Model an interim Apple manifest that already advertises platform support.
            testProject.AdditionalProperties["TargetPlatformSupported"] = "true";
        }

        TestAsset testAsset = TestAssetsManager.CreateTestProject(testProject, identifier: $"{platform}-{resolverValue}-{manifestSupportsPlatform}");

        BuildCommand missingPackageBuild = new(testAsset);
        missingPackageBuild.WithEnvironmentVariable("MSBuildEnableWorkloadResolver", resolverValue);
        missingPackageBuild
            .ExecuteWithoutRestore("-nr:false")
            .Should()
            .Fail()
            .And
            .HaveStdOutContaining(string.Format(Strings.MissingTargetPlatformPackageReference, packageId, tfm))
            .And
            .NotHaveStdOutContaining("NETSDK1139")
            .And
            .NotHaveStdOutContaining("NETSDK1147")
            .And
            .NotHaveStdOutContaining("NETSDK1208");
    }

    [TestMethod]
    [DataRow("iOS", false, false, "27.3", "iossimulator-arm64", "ios-arm64", true, "")]
    [DataRow("ios", true, false, "27.3", "iossimulator-arm64", "", false, "iossimulator-arm64")]
    [DataRow("tvos", true, true, "27.3", "tvos-arm64", "tvos-arm64", true, "")]
    [DataRow("maccatalyst", false, false, "27.3", "", "", true, "")]
    [DataRow("macos27.1", true, false, "27.1", "", "", false, "")]
    public void It_computes_apple_restore_properties(
        string platform, bool isPublishing, bool isAppExtension, string expectedPlatformVersion,
        string expectedRid, string expectedPublishRid, bool expectedReadyToRun, string explicitAotRid)
    {
        TestProject testProject = new()
        {
            Name = "ApplePlatform",
            TargetFrameworks = $"{ToolsetInfo.CurrentTargetFramework}-{platform}",
            IsExe = platform != "tvos",
        };
        testProject.AdditionalProperties["IsAppExtension"] = isAppExtension.ToString();
        if (platform == "iOS")
        {
            testProject.AdditionalProperties["TargetPlatformIdentifier"] = platform;
        }
        if (explicitAotRid != "")
        {
            testProject.AdditionalProperties["RuntimeIdentifier"] = explicitAotRid;
            testProject.AdditionalProperties["PublishAot"] = "true";
        }
        if (platform.StartsWith("maccatalyst", StringComparison.Ordinal) || platform.StartsWith("macos", StringComparison.Ordinal))
        {
            testProject.AdditionalProperties["SupportedOSPlatformVersion"] = "26.0";
        }

        TestAsset testAsset = TestAssetsManager.CreateTestProject(testProject, identifier: $"{platform}-{explicitAotRid}");
        var result = new MSBuildCommand(testAsset, target: string.Empty)
            .ExecuteWithoutRestore("-nr:false", "/p:Configuration=Release", $"/p:_IsPublishing={isPublishing}",
                "-t:ProcessFrameworkReferences",
                "-getProperty:TargetPlatformVersion,RuntimeIdentifier,RuntimeIdentifiers,PublishRuntimeIdentifier,PublishReadyToRun,PublishAotUsingRuntimePack,UseAppHost,SelfContained,UsingMobileWorkload",
                "-getItem:PackageReference,PackageDownload");
        result.Should().Pass();

        using JsonDocument json = JsonDocument.Parse(result.StdOut!);
        JsonElement props = json.RootElement.GetProperty("Properties");
        props.GetProperty("TargetPlatformVersion").GetString().Should().Be(expectedPlatformVersion);
        props.GetProperty("RuntimeIdentifier").GetString().Should().Be(expectedRid);
        props.GetProperty("PublishRuntimeIdentifier").GetString().Should().Be(expectedPublishRid);
        props.GetProperty("PublishReadyToRun").GetString().Should().Be(expectedReadyToRun ? "true" : "");
        props.GetProperty("UseAppHost").GetString().Should().Be("false");
        props.GetProperty("UsingMobileWorkload").GetString().Should().BeEmpty();

        JsonElement items = json.RootElement.GetProperty("Items");
        string[] references = items.GetProperty("PackageReference").EnumerateArray()
            .Select(item => item.GetProperty("Identity").GetString()!).ToArray();
        string[] downloads = items.GetProperty("PackageDownload").EnumerateArray()
            .Select(item => item.GetProperty("Identity").GetString()!).ToArray();
        IEnumerable<string> runtimes = downloads.Where(id => id.StartsWith("Microsoft.NETCore.App.Runtime.", StringComparison.Ordinal));
        references.Should().Contain("Microsoft.NET.ILLink.Tasks");

        if (explicitAotRid != "")
        {
            props.GetProperty("PublishAotUsingRuntimePack").GetString().Should().Be("true");
            references.Should().Contain("Microsoft.DotNet.ILCompiler");
            runtimes.Should().BeEquivalentTo($"Microsoft.NETCore.App.Runtime.NativeAOT.{expectedRid}");
            downloads.Should().Contain(id => id.EndsWith(".Microsoft.DotNet.ILCompiler", StringComparison.Ordinal));
        }

        if (expectedRid != "")
        {
            props.GetProperty("SelfContained").GetString().Should().Be("true");
            if (explicitAotRid == "")
            {
                runtimes.Should().BeEquivalentTo($"Microsoft.NETCore.App.Runtime.{expectedRid}");
            }
        }
        else
        {
            string ridPlatform = platform == "maccatalyst" ? platform : "osx";
            props.GetProperty("RuntimeIdentifiers").GetString().Should().Be($"{ridPlatform}-x64;{ridPlatform}-arm64");
            runtimes.Should().BeEquivalentTo($"Microsoft.NETCore.App.Runtime.{ridPlatform}-x64", $"Microsoft.NETCore.App.Runtime.{ridPlatform}-arm64");
        }
    }

    [TestMethod]
    [DataRow("", "27.3", true)]
    [DataRow("", "27.4", false)]
    [DataRow("27.4", "27.4", true)]
    public void It_loads_the_apple_sdk_from_a_compatible_platform_package(
        string explicitPlatformVersion, string packagePlatformVersion, bool shouldBuild)
    {
        const string packageId = "Microsoft.iOS";
        const string sdkPackageId = "Microsoft.iOS.Sdk.Mock";
        const string packageVersion = "1.0.0";
        string tfm = $"{ToolsetInfo.CurrentTargetFramework}-ios{explicitPlatformVersion}";
        TestProject testProject = new()
        {
            Name = "AppleLib",
            TargetFrameworks = tfm,
        };
        testProject.PackageReferences.Add(new TestPackageReference(packageId, packageVersion));
        testProject.PropertiesToRecord.Add("UsingApplePackageSdk");
        testProject.AdditionalProperties["_RequiresILLinkPack"] = "false";
        testProject.AdditionalProperties["PublishReadyToRun"] = "false";
        if (!shouldBuild)
        {
            // An interim Apple manifest can mark the restore default as a supported version.
            testProject.AdditionalProperties["TargetPlatformVersionSupported"] = "true";
        }

        TestAsset testAsset = TestAssetsManager.CreateTestProject(testProject,
            identifier: $"{explicitPlatformVersion}-{packagePlatformVersion}");
        string feedDir = ConfigureOfflineMockFeed(testAsset);
        WriteNupkg(feedDir, packageId, packageVersion, $"""
            <group targetFramework="{ToolsetInfo.CurrentTargetFramework}-ios{packagePlatformVersion}">
              <dependency id="{sdkPackageId}" version="[{packageVersion}]" />
            </group>
            """);
        WriteNupkg(feedDir, sdkPackageId, packageVersion, dependenciesXml: string.Empty,
            ($"buildTransitive/{sdkPackageId}.props", $"""
                <Project>
                  <PropertyGroup>
                    <UsingApplePackageSdk>true</UsingApplePackageSdk>
                    <TargetPlatformSupported>true</TargetPlatformSupported>
                    <TargetPlatformVersion Condition="'$(TargetPlatformVersion)' == ''">{packagePlatformVersion}</TargetPlatformVersion>
                  </PropertyGroup>
                  <ItemGroup>
                    <SdkSupportedTargetPlatformVersion Include="{packagePlatformVersion}" />
                  </ItemGroup>
                </Project>
                """));

        RestoreCommand restore = new(testAsset);
        restore.WithEnvironmentVariable("NUGET_PACKAGES", Path.Combine(testAsset.TestRoot, "packages"));
        restore.Execute("-nr:false").Should().Pass();
        var build = new BuildCommand(testAsset).ExecuteWithoutRestore("-nr:false").Should();
        if (shouldBuild)
        {
            build.Pass();
            testProject.GetPropertyValues(testAsset.TestRoot, targetFramework: tfm)["UsingApplePackageSdk"]
                .Should().Be("true");
        }
        else
        {
            build.Fail()
                .And
                .HaveStdOutContaining(string.Format(Strings.ApplePlatformPackageSdkNotImported, packageId, "27.3"))
                .And
                .NotHaveStdOutContaining("NETSDK1140");
        }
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

        BuildCommand net12OnlyBuild = new(testAsset);
        net12OnlyBuild.WithEnvironmentVariable("DOTNETSDK_WORKLOAD_MANIFEST_ROOTS", manifestRoot);
        net12OnlyBuild
            .Execute("-nr:false", $"/p:TargetFramework={net12AndroidTfm}")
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

        BuildCommand fullBuild = new(testAsset);
        fullBuild.WithEnvironmentVariable("DOTNETSDK_WORKLOAD_MANIFEST_ROOTS", manifestRoot);
        fullBuild.WithEnvironmentVariable("DOTNETSDK_WORKLOAD_PACK_ROOTS", packRoot);
        fullBuild
            .Execute("-nr:false")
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
            .ExecuteWithoutRestore("-nr:false", "/p:WarningsAsErrors=CS0618")
            .Should()
            .Fail()
            .And
            .HaveStdOutContaining("error NETSDK1202:")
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
        string feedDir = ConfigureOfflineMockFeed(testAsset);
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
    }

    private static string ConfigureOfflineMockFeed(TestAsset testAsset)
    {
        string feedDir = Path.Combine(testAsset.TestRoot, "mock-feed");
        string packagesDir = Path.Combine(testAsset.TestRoot, "packages");
        Directory.CreateDirectory(feedDir);
        Directory.CreateDirectory(packagesDir);
        File.WriteAllText(Path.Combine(testAsset.TestRoot, "NuGet.config"), $"""
            <?xml version="1.0" encoding="utf-8"?>
            <configuration>
              <config>
                <add key="globalPackagesFolder" value="{packagesDir}" />
              </config>
              <packageSources>
                <clear />
                <add key="mock" value="{feedDir}" />
              </packageSources>
            </configuration>
            """);
        return feedDir;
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
