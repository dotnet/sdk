// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#nullable disable

using System.Collections.Generic;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.NET.Sdk.BlazorWebAssembly.Tests
{
    [TestClass]
    public class VanillaWasmTests : BlazorWasmBaselineTests
    {
        [TestMethod]
        [CoreMSBuildOnly]
        [DataRow("browser-wasm", "true")]
        [DataRow("browser-threads-wasm", "false")]
        public void ProcessFrameworkReferences_SelectsBrowserRuntimePack(string runtimeIdentifier, string legacyEnableThreads)
        {
            var testInstance = CreateAspNetSdkTestAsset("VanillaWasm", identifier: runtimeIdentifier);
            // Supply the companion runtime graph entries independently of the SDK's runtime dependency version.
            // Bundled-graph restore and native relink coverage: https://github.com/dotnet/sdk/issues/57776
            var runtimeGraphPath = Path.Combine(testInstance.Path, "testRuntimeGraph.json");
            File.WriteAllText(runtimeGraphPath, """
                {
                  "runtimes": {
                    "any": {},
                    "browser": { "#import": ["any"] },
                    "browser-wasm": { "#import": ["browser"] },
                    "browser-threads-wasm": { "#import": ["browser"] }
                  }
                }
                """);

            var command = new MSBuildCommand(testInstance, "ProcessFrameworkReferences");
            command.WithWorkingDirectory(testInstance.TestRoot);
            var result = ExecuteCommandWithoutRestore(command,
                $"-p:RuntimeIdentifier={runtimeIdentifier}",
                $"-p:RuntimeIdentifierGraphPath={runtimeGraphPath}",
                $"-p:WasmEnableThreads={legacyEnableThreads}",
                "-p:WasmBuildNative=false",
                "-p:PublishReadyToRun=false",
                "-getProperty:UsingMicrosoftNETSdkStaticWebAssets",
                "-getItem:RuntimePack");
            result.Should().Pass();

            using var output = JsonDocument.Parse(result.StdOut);
            output.RootElement.GetProperty("Properties").GetProperty("UsingMicrosoftNETSdkStaticWebAssets")
                .GetString().Should().Be("true");
            output.RootElement.GetProperty("Items").GetProperty("RuntimePack").EnumerateArray()
                .Select(pack => pack.GetProperty("Identity").GetString()).Should()
                .Equal($"Microsoft.NETCore.App.Runtime.{runtimeIdentifier}");
        }

        [TestMethod]
        [CoreMSBuildOnly]
        [DataRow("browser-wasm", "NativeFileReference", false)]
        [DataRow("browser-threads-wasm", "NativeFileReference", false)]
        [DataRow("browser-threads-wasm", "NativeLibrary", false)]
        [DataRow("browser-threads-wasm", "DirectPInvoke", false)]
        [DataRow("browser-threads-wasm", "DirectPInvokeList", false)]
        [DataRow("browser-threads-wasm", null, false)]
        [DataRow("browser-threads-wasm", "NativeFileReference", true)]
        public void NativeItemsFromLateImport_RequireBrowserWorkload(string runtimeIdentifier, string nativeItem, bool workloadAvailable)
        {
            var testInstance = CreateAspNetSdkTestAsset("VanillaWasm", identifier: $"{runtimeIdentifier}_{nativeItem}_{workloadAvailable}");
            var lateTargetsPath = Path.Combine(testInstance.Path, "NativeItems.targets");
            var lateTargets = new XElement("Project");
            if (nativeItem is not null)
            {
                lateTargets.Add(new XElement("ItemGroup", new XElement(nativeItem, new XAttribute("Include", "native-input"))));
            }
            lateTargets.Save(lateTargetsPath);

            string rid = $"-p:RuntimeIdentifier={runtimeIdentifier}";
            // The test workload exercises acquisition without importing real Emscripten tools.
            string[] properties = [rid, workloadAvailable ? "-p:CurrentEmsdkTarget=99.0" : "-p:UsingBrowserRuntimeWorkload=false"];
            string packRoot = null;
            if (workloadAvailable)
            {
                var getPackVersion = new MSBuildCommand(testInstance, "GetSuggestedWorkloads");
                var versionResult = ExecuteCommandWithoutRestore(getPackVersion,
                    rid, "-p:UsingBrowserRuntimeWorkload=false", "-getProperty:_RuntimePackInWorkloadVersionCurrent");
                versionResult.Should().Pass();

                packRoot = Path.Combine(testInstance.Path, "workload");
                var sdk = Directory.CreateDirectory(Path.Combine(packRoot, "packs",
                    "Microsoft.NET.Runtime.WebAssembly.Sdk", versionResult.StdOut.Trim(), "Sdk"));
                File.WriteAllText(Path.Combine(sdk.FullName, "AutoImport.props"), """
                    <Project>
                      <PropertyGroup>
                        <WasmNativeWorkload12>true</WasmNativeWorkload12>
                      </PropertyGroup>
                    </Project>
                    """);
                File.WriteAllText(Path.Combine(sdk.FullName, "Sdk.props"), "<Project />");
                File.WriteAllText(Path.Combine(sdk.FullName, "Sdk.targets"), "<Project />");
            }

            var result = ExecuteCommandWithoutRestore(CreateCommand("GetSuggestedWorkloads"),
                [.. properties, "-getProperty:UsingBrowserRuntimeWorkload", "-getItem:SuggestedWorkload"]);
            result.Should().Pass();

            bool expectMissingWorkload = nativeItem is not null && !workloadAvailable;
            using var output = JsonDocument.Parse(result.StdOut);
            output.RootElement.GetProperty("Properties").GetProperty("UsingBrowserRuntimeWorkload")
                .GetString().Should().Be(workloadAvailable ? "true" : "false");
            var suggestions = output.RootElement.GetProperty("Items").GetProperty("SuggestedWorkload").EnumerateArray()
                .Select(workload => workload.GetProperty("Identity").GetString());
            if (expectMissingWorkload)
            {
                suggestions.Should().Equal("wasm-tools");
            }
            else
            {
                suggestions.Should().BeEmpty();
            }

            result = ExecuteCommandWithoutRestore(CreateCommand("_CheckForMissingWorkload"), properties);
            if (expectMissingWorkload)
            {
                result.Should().Fail()
                    .And.HaveStdOutContaining("NETSDK1147")
                    .And.HaveStdOutContaining("wasm-tools");
            }
            else
            {
                result.Should().Pass();
            }

            MSBuildCommand CreateCommand(string target)
            {
                var command = new MSBuildCommand(testInstance, target);
                command.WithEnvironmentVariable("CustomAfterMicrosoftCommonTargets", lateTargetsPath);
                if (packRoot is not null)
                {
                    command.WithEnvironmentVariable("DOTNETSDK_WORKLOAD_PACK_ROOTS", packRoot);
                }

                return command;
            }
        }

        [TestMethod]
        [CoreMSBuildOnly]
        [DataRow("browser-wasm", "")]
        [DataRow("browser-threads-wasm", "")]
        [DataRow("wasi-wasm", "true")]
        public void PublishWorkloadTelemetry_DistinguishesBrowserFromMobileSdkOnly(string runtimeIdentifier, string expectedMobileSdkOnly)
        {
            var testInstance = CreateAspNetSdkTestAsset("VanillaWasm", identifier: runtimeIdentifier);
            var command = new MSBuildCommand(testInstance, "_WorkloadTelemetry");
            var result = ExecuteCommandWithoutRestore(command,
                $"-p:RuntimeIdentifier={runtimeIdentifier}",
                "-p:UsingBrowserRuntimeWorkload=false",
                "-p:UsingWasiRuntimeWorkload=false",
                "-getItem:WorkloadPublishProperties");
            result.Should().Pass();

            using var output = JsonDocument.Parse(result.StdOut);
            var properties = output.RootElement.GetProperty("Items").GetProperty("WorkloadPublishProperties").EnumerateArray()
                .ToDictionary(item => item.GetProperty("Identity").GetString(), item => item.GetProperty("Value").GetString());
            properties["RuntimeIdentifier"].Should().Be(runtimeIdentifier);
            properties["UsesMobileSDKOnly"].Should().Be(expectedMobileSdkOnly);
        }

        [TestMethod]
        [CoreMSBuildOnly]
        [DataRow("browser-wasm", null, true)]
        [DataRow("browser-wasm", "true", true)]
        [DataRow("browser-wasm", "false", false)]
        [DataRow("wasi-wasm", null, true)]
        [DataRow("wasi-wasm", "true", true)]
        [DataRow("wasi-wasm", "false", false)]
        public void Restore_DownloadsCrossgen2ForWasmDefault(string runtimeIdentifier, string readyToRun, bool expectCrossgen2)
        {
            var testInstance = CreateAspNetSdkTestAsset("VanillaWasm", identifier: $"{runtimeIdentifier}_{readyToRun ?? "default"}")
                .WithProjectChanges((project, doc) =>
                {
                    var properties = new XElement("PropertyGroup",
                        new XElement("RuntimeIdentifier", runtimeIdentifier),
                        // Native relinking independently requests crossgen2; isolate the ReadyToRun default.
                        new XElement("WasmBuildNative", "false"),
                        new XElement("PrunePackageTargetingPackRoots", "$(NetCoreTargetingPackRoot)"),
                        new XElement("NetCoreTargetingPackRoot", "$(MSBuildProjectDirectory)/empty-packs"));
                    if (readyToRun is not null)
                        properties.Add(new XElement("PublishReadyToRun", readyToRun));
                    doc.Root.Add(properties);
                });

            var restore = CreateRestoreCommand(testInstance);
            restore.WithEnvironmentVariable("DOTNETSDK_WORKLOAD_PACK_ROOTS", string.Empty);
            ExecuteCommand(restore).Should().Pass();

            using var assets = JsonDocument.Parse(File.ReadAllText(Path.Combine(testInstance.Path, "obj", "project.assets.json")));
            var downloadsCrossgen2 = assets.RootElement.GetProperty("project").GetProperty("frameworks").EnumerateObject()
                .Where(framework => framework.Value.TryGetProperty("downloadDependencies", out _))
                .SelectMany(framework => framework.Value.GetProperty("downloadDependencies").EnumerateArray())
                .Any(dependency => dependency.GetProperty("name").GetString().StartsWith("Microsoft.NETCore.App.Crossgen2.", StringComparison.Ordinal));
            downloadsCrossgen2.Should().Be(expectCrossgen2);
        }

        [TestMethod]
        [CoreMSBuildOnly]
        public void Crossgen2PackDefault_DoesNotApplyToOlderTargetFramework()
        {
            var testInstance = CreateAspNetSdkTestAsset("VanillaWasm")
                .WithProjectChanges((project, doc) => doc.Root.Add(
                    new XElement("PropertyGroup",
                        new XElement("TargetFramework", "net11.0"))));

            var command = new MSBuildCommand(testInstance, string.Empty);
            command.WithWorkingDirectory(testInstance.TestRoot);
            var result = ExecuteCommandWithoutRestore(command, "-getProperty:RequiresCrossgen2Pack");
            result.Should().Pass();
            result.StdOut.Trim().Should().BeEmpty();
        }

        [TestMethod]
        [CoreMSBuildOnly]
        public void Build_Works()
        {
            var testAsset = "VanillaWasm";
            var targetFramework = ToolsetInfo.CurrentTargetFramework;
            var testInstance = CreateAspNetSdkTestAsset(testAsset)
                .WithProjectChanges((p, doc) =>
                {
                    var itemGroup = new XElement("PropertyGroup");
                    var fingerprintAssets = new XElement("WasmFingerprintAssets", false);
                    itemGroup.Add(fingerprintAssets);
                    doc.Root.Add(itemGroup);
                });

            var build = CreateBuildCommand(testInstance);
            ExecuteCommand(build)
                .Should()
                .Pass();

            var buildOutputDirectory = Path.Combine(testInstance.Path, "bin", "Debug", targetFramework);

            new FileInfo(Path.Combine(buildOutputDirectory, "wwwroot", "_framework", "dotnet.js")).Should().Exist();
            new FileInfo(Path.Combine(buildOutputDirectory, "wwwroot", "_framework", WasmBootConfigFileName)).Should().Exist();
            new FileInfo(Path.Combine(buildOutputDirectory, "wwwroot", "_framework", "blazor.webassembly.js")).Should().NotExist();
            // Framework assets are no longer copied to bin/_framework/ during build (dotnet/runtime#126407)
            new FileInfo(Path.Combine(buildOutputDirectory, "wwwroot", "_framework", "dotnet.native.wasm")).Should().NotExist();
        }

        [TestMethod]
        [CoreMSBuildOnly]
        public void Build_TestApplicationBuilds()
        {
            var testInstance = CreateAspNetSdkTestAsset("BlazorWasmTestApp");

            ExecuteCommand(CreateBuildCommand(testInstance))
                .Should()
                .Pass();

            var buildOutputDirectory = Path.Combine(testInstance.Path, "bin", "Debug", ToolsetInfo.CurrentTargetFramework);
            new FileInfo(Path.Combine(buildOutputDirectory, "BlazorWasmTestApp.dll")).Should().Exist();
            new FileInfo(Path.Combine(buildOutputDirectory, "BlazorWasmTestApp.staticwebassets.endpoints.json")).Should().Exist();
        }

        [TestMethod]
        [CoreMSBuildOnly]
        [DataRow("net12.0", "false", "false")]
        [DataRow("net11.0", "true", "true")]
        public void EnableDiagnostics_RequiresWasmToolsOnlyForMono(string targetFramework, string useMonoRuntime, string requiresWorkload)
        {
            var testInstance = CreateAspNetSdkTestAsset("VanillaWasm", identifier: targetFramework);
            var result = new DotnetCommand(Log, "msbuild")
                .WithWorkingDirectory(testInstance.TestRoot)
                .Execute($"-p:TargetFramework={targetFramework}", "-p:EnableDiagnostics=true",
                    "-p:WasmNativeWorkload12=false", "-p:WasmNativeWorkload11=false",
                    "-p:WasmBuildNative=false", "-p:RunAOTCompilation=false", "-p:WasmRunWasmOpt=false",
                    "-getProperty:UseMonoRuntime,WasmNativeWorkloadAvailable,UsingBrowserRuntimeWorkload");
            result.Should().Pass();

            using var document = JsonDocument.Parse(result.StdOut!);
            var properties = document.RootElement.GetProperty("Properties");
            properties.GetProperty("UseMonoRuntime").GetString().Should().BeEquivalentTo(useMonoRuntime);
            properties.GetProperty("WasmNativeWorkloadAvailable").GetString().Should().Be("false");
            properties.GetProperty("UsingBrowserRuntimeWorkload").GetString().Should().Be(requiresWorkload);
        }

        [TestMethod]
        [CoreMSBuildOnly]
        [DataRow("browser-wasm", "true", null, "true", "true")]
        [DataRow("browser-wasm", "false", null, "false", "")]
        [DataRow("browser-wasm", "true", "false", "false", "true")]
        [DataRow("browser-threads-wasm", "true", null, "true", null)]
        [DataRow("browser-threads-wasm", "false", null, "false", null)]
        [DataRow("browser-threads-wasm", "true", "false", "false", null)]
        public void PlainSdk_ResolvesLegacyDiagnosticsAlias(string runtimeIdentifier, string enableDiagnostics, string eventSourceSupport,
            string expectedEventSourceSupport, string expectedWorkloadNeeded)
        {
            var project = new TestProject
            {
                Name = "PlainBrowser",
                TargetFrameworks = "net12.0",
                RuntimeIdentifier = runtimeIdentifier,
                IsExe = true,
            };
            project.AdditionalProperties["EnableDiagnostics"] = enableDiagnostics;
            if (eventSourceSupport is not null)
            {
                project.AdditionalProperties["EventSourceSupport"] = eventSourceSupport;
            }

            var testInstance = TestAssetsManager.CreateTestProject(project, identifier: $"{runtimeIdentifier}_{enableDiagnostics}_{eventSourceSupport}");
            var result = new DotnetCommand(Log, "msbuild")
                .WithWorkingDirectory(Path.Combine(testInstance.Path, project.Name))
                .Execute("-p:UsingBrowserRuntimeWorkload=false", "-p:WasmBuildNative=false", "-p:WasmRunWasmOpt=false",
                    "-getProperty:UsingMicrosoftNETSdkWebAssembly,EventSourceSupport,_WasmNativeWorkloadNeeded");
            result.Should().Pass();

            using var document = JsonDocument.Parse(result.StdOut!);
            var properties = document.RootElement.GetProperty("Properties");
            properties.GetProperty("UsingMicrosoftNETSdkWebAssembly").GetString().Should().BeEmpty();
            properties.GetProperty("EventSourceSupport").GetString().Should().Be(expectedEventSourceSupport);
            if (expectedWorkloadNeeded is not null)
            {
                properties.GetProperty("_WasmNativeWorkloadNeeded").GetString().Should().Be(expectedWorkloadNeeded);
            }
        }

        [TestMethod]
        [CoreMSBuildOnly]
        [DataRow("", "", "true", "true")]
        [DataRow("false", "", "false", "")]
        [DataRow("true", "false", "false", "")]
        public void ThreadedBrowser_ResolvesEventSourceSupport(string enableDiagnostics, string eventSourceSupport,
            string expectedEventSourceSupport, string expectedIsDefault)
        {
            var testInstance = CreateAspNetSdkTestAsset("VanillaWasm", identifier: $"{enableDiagnostics}_{eventSourceSupport}")
                .WithProjectChanges(project => project.Root.Add(
                    new XElement("PropertyGroup", new XElement("RuntimeIdentifier", "browser-threads-wasm"))));
            var arguments = new List<string>
            {
                "-p:TargetFramework=net12.0",
                $"-p:EnableDiagnostics={enableDiagnostics}",
                "-getProperty:EventSourceSupport,_WasmEventSourceSupportIsDefault"
            };
            if (eventSourceSupport != "")
            {
                arguments.Add($"-p:EventSourceSupport={eventSourceSupport}");
            }

            var result = new DotnetCommand(Log, "msbuild")
                .WithWorkingDirectory(testInstance.TestRoot)
                .Execute(arguments.ToArray());
            result.Should().Pass();

            using var document = JsonDocument.Parse(result.StdOut!);
            var properties = document.RootElement.GetProperty("Properties");
            properties.GetProperty("EventSourceSupport").GetString().Should().Be(expectedEventSourceSupport);
            properties.GetProperty("_WasmEventSourceSupportIsDefault").GetString().Should().Be(expectedIsDefault);
        }

        [TestMethod]
        [CoreMSBuildOnly]
        [DataRow(null, false, "true", "true")]
        [DataRow("false", false, "false", "false")]
        // Setting the property from the project body must take effect (dotnet/sdk#55489): the defaults are
        // evaluated at Sdk.targets time so a value set in the .csproj is honored, not just a global property.
        [DataRow("false", true, "false", "false")]
        [DataRow("true", true, "true", "true")]
        public void Build_ResolvesBlazorDiagnosticsFeatureSwitches(string diagnosticsEnabled, bool setInProjectFile, string expectedDiagnosticsEnabled, string expectedFeatureValue)
        {
            var testInstance = CreateAspNetSdkTestAsset("BlazorWasmMinimal");

            if (setInProjectFile && diagnosticsEnabled is not null)
            {
                testInstance.WithProjectChanges((project, doc) =>
                {
                    var propertyGroup = new XElement("PropertyGroup");
                    propertyGroup.Add(new XElement("BlazorWebAssemblyDiagnosticsEnabled", diagnosticsEnabled));
                    doc.Root.Add(propertyGroup);
                });
            }

            var build = CreateBuildCommand(testInstance);

            var arguments = new List<string>
            {
                "-getProperty:BlazorWebAssemblyDiagnosticsEnabled",
                "-getProperty:MetricsSupport",
                "-getProperty:EventSourceSupport",
                "-getProperty:HttpActivityPropagationSupport"
            };

            if (!setInProjectFile && diagnosticsEnabled is not null)
            {
                arguments.Add($"/p:BlazorWebAssemblyDiagnosticsEnabled={diagnosticsEnabled}");
            }

            var result = ExecuteCommand(build, arguments.ToArray());
            result.Should().Pass();

            using var propertiesDocument = JsonDocument.Parse(result.StdOut!);
            var properties = propertiesDocument.RootElement.GetProperty("Properties");

            properties.GetProperty("BlazorWebAssemblyDiagnosticsEnabled").GetString().Should().Be(expectedDiagnosticsEnabled);
            properties.GetProperty("MetricsSupport").GetString().Should().Be(expectedFeatureValue);
            properties.GetProperty("EventSourceSupport").GetString().Should().Be(expectedFeatureValue);
            properties.GetProperty("HttpActivityPropagationSupport").GetString().Should().Be(expectedFeatureValue);
        }
    }
}