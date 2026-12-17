// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#nullable disable

namespace Microsoft.NET.Build.Tests
{
    [TestClass]
    public class KnownRuntimePackTests : SdkTest
    {

        //  https://github.com/dotnet/sdk/issues/49665
        //  error NETSDK1084: There is no application host available for the specified RuntimeIdentifier 'osx-arm64'.
        [TestMethod]
        [OSCondition(ConditionMode.Exclude, OperatingSystems.OSX)]
        public void BuildSucceedsWithRuntimePackWithDifferentLabel()
        {
            var testProject = new TestProject()
            {
                TargetFrameworks = "net5.0",
                IsExe = true,
                RuntimeIdentifier = EnvironmentInfo.GetCompatibleRid()
            };

            var testAsset = TestAssetsManager.CreateTestProject(testProject);

            var knownRuntimePack = CreateTestKnownRuntimePack();

            AddItem(testAsset, knownRuntimePack);

            var buildCommand = new BuildCommand(testAsset);

            buildCommand
                .Execute()
                .Should()
                .Pass();
        }

        [TestMethod]
        public void DuplicateRuntimePackCausesFailure()
        {
            var testProject = new TestProject()
            {
                TargetFrameworks = "net5.0",
                IsExe = true,
                RuntimeIdentifier = EnvironmentInfo.GetCompatibleRid()
            };

            var testAsset = TestAssetsManager.CreateTestProject(testProject);

            var knownRuntimePack = CreateTestKnownRuntimePack();
            knownRuntimePack.Attribute("RuntimePackLabels").Value = "";

            AddItem(testAsset, knownRuntimePack);

            var buildCommand = new BuildCommand(testAsset);

            buildCommand
                .Execute()
                .Should()
                .Fail()
                .And
                .HaveStdOutContaining("NETSDK1133");
        }

        //  https://github.com/dotnet/sdk/issues/49665
        //  error NETSDK1084: There is no application host available for the specified RuntimeIdentifier 'osx-arm64'.
        [TestMethod]
        [OSCondition(ConditionMode.Exclude, OperatingSystems.OSX)]
        public void RuntimePackWithLabelIsSelected()
        {
            var testProject = new TestProject()
            {
                TargetFrameworks = "net5.0",
                IsExe = true,
                RuntimeIdentifier = EnvironmentInfo.GetCompatibleRid()
            };

            var testAsset = TestAssetsManager.CreateTestProject(testProject);

            var knownRuntimePack = CreateTestKnownRuntimePack();

            AddItem(testAsset, knownRuntimePack);

            var frameworkReferenceUpdate = new XElement("FrameworkReference",
                new XAttribute("Update", "Microsoft.NETCore.App"),
                new XAttribute("RuntimePackLabels", "Mono"));

            AddItem(testAsset, frameworkReferenceUpdate);

            var getValuesCommand = new GetValuesCommand(testAsset, "RuntimePack", GetValuesCommand.ValueType.Item)
            {
                DependsOnTargets = "ProcessFrameworkReferences",
                ShouldRestore = false
            };

            getValuesCommand
                .Execute()
                .Should()
                .Pass();

            //  StartsWith instead of exact match because current RID is likely to be more specific than the runtime pack RID
            getValuesCommand.GetValues().Should().Contain(rp => rp.StartsWith("Microsoft.NETCore.App.Runtime.Mono."));

        }

        [TestMethod]
        public void AspNetRuntimePackIsNotRestoredForAndroid()
        {
            var testProject = new TestProject()
            {
                TargetFrameworks = ToolsetInfo.CurrentTargetFramework,
                IsExe = true
            };
            testProject.AdditionalProperties["RuntimeIdentifiers"] = "android-arm;android-arm64;android-x86;android-x64";

            var testAsset = TestAssetsManager.CreateTestProject(testProject);

            var knownFrameworkReferenceUpdate = new XElement("KnownFrameworkReference",
                new XAttribute("Update", "Microsoft.AspNetCore.App"),
                new XAttribute("RuntimePackExcludedRuntimeIdentifiers", "android"));

            AddItem(testAsset, knownFrameworkReferenceUpdate);

            var getValuesCommand = new GetValuesCommand(testAsset, "PackageDownload", GetValuesCommand.ValueType.Item)
            {
                DependsOnTargets = "ProcessFrameworkReferences",
                ShouldRestore = false
            };

            getValuesCommand
                .Execute()
                .Should()
                .Pass();

            var packageDownloads = getValuesCommand.GetValues();

            packageDownloads.Should().NotContain(packageDownload => packageDownload.StartsWith("Microsoft.AspNetCore.App.Runtime."));
        }

        private XElement CreateTestKnownRuntimePack()
        {
            var knownRuntimePack = new XElement("KnownRuntimePack",
                        new XAttribute("Include", "Microsoft.NETCore.App"),
                        new XAttribute("TargetFramework", "net5.0"),
                        new XAttribute("RuntimeFrameworkName", "Microsoft.NETCore.App"),
                        new XAttribute("DefaultRuntimeFrameworkVersion", "5.0.0-preview1"),
                        new XAttribute("LatestRuntimeFrameworkVersion", "5.0.0-preview1.1"),
                        new XAttribute("RuntimePackNamePatterns", "Microsoft.NETCore.App.Runtime.Mono.**RID**"),
                        new XAttribute("RuntimePackRuntimeIdentifiers", "linux-arm;linux-arm64;linux-musl-arm64;linux-musl-x64;linux-x64;osx-x64;rhel.6-x64;tizen.4.0.0-armel;tizen.5.0.0-armel;win-arm;win-arm64;win-x64;win-x86;ios-arm64;ios-arm;iossimulator-x64;iossimulator-arm64;iossimulator-x86;tvos-arm64;tvossimulator-x64;tvossimulator-arm64;android-arm64;android-arm;android-x64;android-x86;browser-wasm;maccatalyst-x64;maccatalyst-arm64"),
                        new XAttribute("IsTrimmable", "true"),
                        new XAttribute("RuntimePackLabels", "Mono"));

            return knownRuntimePack;
        }

        [TestMethod]
        [DataRow("net11.0", null, null, false)]
        [DataRow("net11.0", "win-x64", null, false)]
        [DataRow("net11.0", "android-arm64", null, false)]
        [DataRow("net11.0", null, "browser-wasm;win-x64", false)]
        [DataRow("net11.0-android", "android-arm64", null, false)]
        [DataRow("net11.0-android", "android-arm64", null, true)]
        [DataRow("net11.0-ios", "ios-arm64", null, true)]
        [DataRow("net11.0-maccatalyst", "maccatalyst-arm64", null, false)]
        [DataRow("net11.0-tvos", "tvos-arm64", null, false)]
        [DataRow("net11.0-macos", "osx-arm64", null, false)]
        [DataRow(ToolsetInfo.CurrentTargetFramework, "browser-wasm", null, false)]
        [DataRow(ToolsetInfo.CurrentTargetFramework, "wasi-wasm", null, false)]
        public void MonoRuntime_FailsWithNETSDK1242_ForUnsupportedTargets(
            string targetFramework,
            string runtimeIdentifier,
            string runtimeIdentifiers,
            bool disableMobileCheck)
        {
            var testProject = new TestProject
            {
                Name = "MonoUnsupportedTest",
                TargetFrameworks = targetFramework,
                RuntimeIdentifier = runtimeIdentifier
            };
            testProject.AdditionalProperties["UseMonoRuntime"] = "true";
            if (runtimeIdentifiers != null)
            {
                testProject.AdditionalProperties["RuntimeIdentifiers"] = runtimeIdentifiers;
            }
            if (disableMobileCheck)
            {
                testProject.AdditionalProperties["_DisableCheckForUnsupportedMonoMobileRuntime"] = "true";
            }
            if (targetFramework.Contains('-'))
            {
                testProject.AdditionalProperties["TargetPlatformSupported"] = "true";
                testProject.AdditionalProperties["TargetPlatformVersion"] = "1.0";
            }

            var identifier = $"{targetFramework}_{runtimeIdentifier ?? "norid"}_{runtimeIdentifiers ?? "norids"}_{disableMobileCheck}";
            var testAsset = TestAssetsManager.CreateTestProject(testProject, identifier: identifier);

            new MSBuildCommand(testAsset, "ProcessFrameworkReferences")
                .Execute()
                .Should()
                .Fail()
                .And
                .HaveStdOutContaining("NETSDK1242")
                .And
                .HaveStdOutContaining(targetFramework);
        }

        [TestMethod]
        [DataRow("net11.0", "browser-wasm", null, "Microsoft.NETCore.App.Runtime.Mono.browser-wasm")]
        [DataRow("net11.0", "wasi-wasm", null, "Microsoft.NETCore.App.Runtime.Mono.wasi-wasm")]
        [DataRow("net11.0", null, "browser-wasm;wasi-wasm", "Microsoft.NETCore.App.Runtime.Mono.browser-wasm;Microsoft.NETCore.App.Runtime.Mono.wasi-wasm")]
        [DataRow("net10.0", "win-x64", null, "Microsoft.NETCore.App.Runtime.Mono.win-x64")]
        public void MonoRuntime_ResolvesMonoRuntimePack_ForSupportedTargets(
            string targetFramework,
            string runtimeIdentifier,
            string runtimeIdentifiers,
            string expectedPacks)
        {
            var testProject = new TestProject
            {
                Name = "MonoSupportedTest",
                TargetFrameworks = targetFramework,
                IsExe = true,
                SelfContained = runtimeIdentifier != null ? "true" : string.Empty,
                RuntimeIdentifier = runtimeIdentifier
            };
            testProject.AdditionalProperties["UseMonoRuntime"] = "true";
            testProject.AdditionalProperties["NetCoreTargetingPackRoot"] = "$(MSBuildProjectDirectory)/empty-packs";
            testProject.AdditionalProperties["AllowMissingPrunePackageData"] = "true";
            if (runtimeIdentifiers != null)
            {
                testProject.AdditionalProperties["RuntimeIdentifiers"] = runtimeIdentifiers;
            }

            var identifier = $"{targetFramework}_{runtimeIdentifier ?? "norid"}_{runtimeIdentifiers ?? "norids"}";
            var testAsset = TestAssetsManager.CreateTestProject(testProject, identifier: identifier);

            var getValuesCommand = new GetValuesCommand(testAsset, "_PackageToDownload", GetValuesCommand.ValueType.Item)
            {
                DependsOnTargets = "ProcessFrameworkReferences",
                ShouldRestore = false
            };

            getValuesCommand
                .Execute()
                .Should()
                .Pass();

            getValuesCommand.GetValues()
                .Should()
                .Contain(expectedPacks.Split(';'));
        }

        [TestMethod]
        public void MonoRuntime_AllowsNet11BrowserLibraryWithoutRid()
        {
            var testProject = new TestProject
            {
                Name = "Net11BrowserLib",
                TargetFrameworks = "net11.0-browser"
            };
            testProject.AdditionalProperties["UseMonoRuntime"] = "true";

            var testAsset = TestAssetsManager.CreateTestProject(testProject);

            new MSBuildCommand(testAsset, "ProcessFrameworkReferences")
                .Execute()
                .Should()
                .Pass();
        }

        [TestMethod]
        [DataRow("android-arm64")]
        [DataRow("iossimulator-x64")]
        public void Net11MobileNativeLibrary_RequiresNativeAotAndUsesRuntimePack(string runtimeIdentifier)
        {
            var nonAotProject = new TestProject
            {
                Name = "Net11MobileLibNoAot",
                TargetFrameworks = "net11.0",
                RuntimeIdentifier = runtimeIdentifier
            };
            nonAotProject.AdditionalProperties["NativeLib"] = "Shared";

            var nonAotAsset = TestAssetsManager.CreateTestProject(nonAotProject, identifier: $"noaot_{runtimeIdentifier}");

            new MSBuildCommand(nonAotAsset, "ProcessFrameworkReferences")
                .Execute()
                .Should()
                .Fail()
                .And
                .HaveStdOutContaining("Building mobile native libraries requires NativeAOT. Set PublishAot=true.");

            var aotProject = new TestProject
            {
                Name = "Net11MobileLibAot",
                TargetFrameworks = "net11.0",
                RuntimeIdentifier = runtimeIdentifier
            };
            aotProject.AdditionalProperties["NativeLib"] = "Shared";
            aotProject.AdditionalProperties["PublishAot"] = "true";
            aotProject.AdditionalProperties["_IsPublishing"] = "true";
            aotProject.AdditionalProperties["NetCoreTargetingPackRoot"] = "$(MSBuildProjectDirectory)/empty-packs";
            aotProject.AdditionalProperties["AllowMissingPrunePackageData"] = "true";

            var aotAsset = TestAssetsManager.CreateTestProject(aotProject, identifier: $"aot_{runtimeIdentifier}");

            var getValuesCommand = new GetValuesCommand(aotAsset, "_PackageToDownload", GetValuesCommand.ValueType.Item)
            {
                DependsOnTargets = "ProcessFrameworkReferences",
                ShouldRestore = false
            };

            getValuesCommand
                .Execute()
                .Should()
                .Pass();

            getValuesCommand.GetValues()
                .Should()
                .Contain($"Microsoft.NETCore.App.Runtime.NativeAOT.{runtimeIdentifier}");
        }

        private void AddItem(TestAsset testAsset, XElement item)
        {
            testAsset.WithProjectChanges(project =>
            {
                var ns = project.Root.Name.Namespace;

                var itemGroup = new XElement(ns + "ItemGroup");
                project.Root.Add(itemGroup);
                itemGroup.Add(item);
            });
        }
    }
}
