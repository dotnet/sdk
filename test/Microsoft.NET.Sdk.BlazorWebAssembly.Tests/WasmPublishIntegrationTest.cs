// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#nullable disable

using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.NET.Sdk.WebAssembly;
using static Microsoft.NET.Sdk.BlazorWebAssembly.Tests.ServiceWorkerAssert;

using Microsoft.VisualStudio.TestTools.UnitTesting;
namespace Microsoft.NET.Sdk.BlazorWebAssembly.Tests
{
    [TestClass]
    public class WasmPublishIntegrationTest : WasmPublishIntegrationTestBase
    {
        [TestMethod]

        [RequiresMSBuildVersion("17.12")]
        public void Publish_MinimalApp_Works()
        {
            // Arrange
            var testAppName = "BlazorWasmMinimal";
            var testInstance = CreateAspNetSdkTestAsset(testAppName)
                .WithProjectChanges((path, project) =>
                {
                    var ns = project.Root.Name.Namespace;
                    var itemGroup = new XElement(ns + "PropertyGroup");
                    itemGroup.Add(new XElement("WasmFingerprintAssets", false));
                    project.Root.Add(itemGroup);
                });

            var publishCommand = CreatePublishCommand(testInstance);
            ExecuteCommand(publishCommand).Should().Pass()
                .And.NotHaveStdOutContaining("warning IL")
                .And.NotHaveStdOutContaining("MSB4011");

            var publishDirectory = publishCommand.GetOutputDirectory(DefaultTfm);

            var expectedFiles = new[]
            {
                $"wwwroot/_framework/{WasmBootConfigFileName}",
                "wwwroot/_framework/blazor.webassembly.js",
                "wwwroot/_framework/dotnet.native.wasm",
                "wwwroot/_framework/blazorwasm-minimal.wasm",
                "wwwroot/index.html",
                "web.config"
            };

            publishDirectory.Should().HaveFiles(expectedFiles);
            AssertRuntimeConfigDiagnostics(Path.Combine(publishDirectory.FullName, "blazorwasm-minimal.runtimeconfig.json"), metrics: false, diagnostics: false, activitySource: false);

            // Verify web.config
            var content = File.ReadAllText(Path.Combine(publishDirectory.ToString(), "web.config"));
            content.Should().Contain("<remove fileExtension=\".blat\" />");

            VerifyBootManifestHashes(testInstance, Path.Combine(publishDirectory.ToString(), "wwwroot"));
        }

        [TestMethod]
        [CoreMSBuildOnly]
        [DataRow(null, null, false, null, false, false)]
        [DataRow("true", "false", false, null, false, true)]
        [DataRow(null, null, true, null, true, true)]
        [DataRow("false", null, true, null, false, false)]
        [DataRow(null, null, true, "false", false, true)]
        [DataRow(null, null, false, "true", true, false)]
        public void Publish_ResolvesBlazorDiagnosticsWithoutChangingBuildConfiguration(
            string diagnosticsEnabled, string metricsSupport, bool withOpenTelemetry, string publishFeatureSupport,
            bool expectedPublishMetrics, bool expectedPublishDiagnostics)
        {
            var testInstance = CreateAspNetSdkTestAsset("BlazorWasmMinimal",
                    identifier: $"{diagnosticsEnabled ?? "default"}_{withOpenTelemetry}_{publishFeatureSupport ?? "default"}")
                .WithProjectChanges((_, project) =>
                {
                    var properties = new XElement("PropertyGroup", new XElement("WasmFingerprintAssets", false));
                    if (diagnosticsEnabled is not null)
                    {
                        properties.Add(new XElement("BlazorWebAssemblyDiagnosticsEnabled", diagnosticsEnabled));
                        if (metricsSupport is not null)
                        {
                            properties.Add(new XElement("MetricsSupport", metricsSupport));
                        }
                    }

                    project.Root.Add(properties);
                    if (withOpenTelemetry)
                    {
                        project.Root.Add(new XElement("ItemGroup",
                            new XElement("PackageReference", new XAttribute("Include", "OpenTelemetry"), new XAttribute("Version", "1.16.0"))));
                    }

                    AddPublishHostOptionsDump(project);
                });

            var build = CreateBuildCommand(testInstance);
            ExecuteCommand(build).Should().Pass();
            var buildConfig = Path.Combine(build.GetOutputDirectory(DefaultTfm).FullName, "blazorwasm-minimal.runtimeconfig.json");
            var originalConfig = File.ReadAllText(buildConfig);
            AssertRuntimeConfigDiagnostics(buildConfig, metricsSupport is null && diagnosticsEnabled != "false", diagnosticsEnabled != "false");

            var publish = CreatePublishCommand(testInstance);
            string[] publishArgs = publishFeatureSupport is null
                ? ["-p:NoBuild=true"]
                : ["-p:NoBuild=true", $"-p:MetricsSupport={publishFeatureSupport}", $"-p:ActivitySourceSupport={publishFeatureSupport}"];
            ExecuteCommand(publish, publishArgs).Should().Pass();

            File.ReadAllText(buildConfig).Should().Be(originalConfig);
            AssertPublishDiagnostics(publish, expectedPublishMetrics, expectedPublishDiagnostics, activitySource: publishFeatureSupport is null ? null : bool.Parse(publishFeatureSupport));
        }

        [TestMethod]
        [CoreMSBuildOnly]
        public void Publish_EnablesDiagnosticsForTransitiveOpenTelemetryInPlainWasm()
        {
            var targetFramework = ToolsetInfo.CurrentTargetFramework;
            var testInstance = CreateAspNetSdkTestAsset("VanillaWasm")
                .WithProjectChanges(project =>
                {
                    project.Root.Add(
                        new XElement("PropertyGroup",
                            new XElement("WasmFingerprintAssets", false),
                            new XElement("WasmBuildNative", false),
                            new XElement("PublishReadyToRun", false)),
                        new XElement("ItemGroup",
                            new XElement("PackageReference", new XAttribute("Include", "OpenTelemetry.Extensions.Hosting"), new XAttribute("Version", "1.16.0"))));
                    AddPublishHostOptionsDump(project);
                });
            var build = CreateBuildCommand(testInstance);
            ExecuteCommand(build).Should().Pass();
            AssertRuntimeConfigDiagnostics(Path.Combine(build.GetOutputDirectory(targetFramework).FullName, "VanillaWasm.runtimeconfig.json"), metrics: false, diagnostics: true, httpActivityPropagation: false);

            var publish = CreatePublishCommand(testInstance);
            ExecuteCommand(publish, "-p:NoBuild=true", "-p:MetricsSupport=false").Should().Pass();
            AssertPublishDiagnostics(publish, metrics: false, diagnostics: true);
        }

        [TestMethod]
        [CoreMSBuildOnly]
        [DataRow("true", null, true)]
        [DataRow("false", null, false)]
        [DataRow("true", "false", false)]
        public void BuildAndPublish_MapLegacyEnableDiagnosticsOnlyWhenEventSourceSupportIsUnset(
            string enableDiagnostics, string eventSourceSupport, bool expectedEventSourceSupport)
        {
            var testInstance = CreateAspNetSdkTestAsset("BlazorWasmMinimal",
                    identifier: $"{enableDiagnostics}_{eventSourceSupport ?? "unset"}")
                .WithProjectChanges((_, project) =>
                {
                    var properties = new XElement("PropertyGroup", new XElement("EnableDiagnostics", enableDiagnostics));
                    if (eventSourceSupport is not null)
                    {
                        properties.Add(new XElement("EventSourceSupport", eventSourceSupport));
                    }

                    project.Root.Add(properties);
                    AddPublishHostOptionsDump(project);
                });

            var build = CreateBuildCommand(testInstance);
            ExecuteCommand(build).Should().Pass();
            AssertRuntimeConfigDiagnostics(Path.Combine(build.GetOutputDirectory(DefaultTfm).FullName, "blazorwasm-minimal.runtimeconfig.json"),
                metrics: true, diagnostics: expectedEventSourceSupport, httpActivityPropagation: true);

            var publish = CreatePublishCommand(testInstance);
            ExecuteCommand(publish, "-p:NoBuild=true").Should().Pass();
            AssertPublishDiagnostics(publish, metrics: false, diagnostics: expectedEventSourceSupport, activitySource: false, httpActivityPropagation: false);
        }

        [TestMethod]
        [CoreMSBuildOnly]
        [DataRow("VanillaWasm", "VanillaWasm", false)]
        [DataRow("BlazorWasmMinimal", "blazorwasm-minimal", true)]
        public void BuildAndPublish_ProductionDefaultsEventSourceSupportToFalse(
            string assetName, string appName, bool buildDiagnosticsDefaults)
        {
            var testInstance = CreateAspNetSdkTestAsset(assetName)
                .WithProjectChanges(project =>
                {
                    project.Root.Add(new XElement("PropertyGroup",
                        new XElement("WasmNativeFlavor", "Production"),
                        new XElement("PublishReadyToRun", false)));
                    AddPublishHostOptionsDump(project);
                });

            var build = CreateBuildCommand(testInstance);
            ExecuteCommand(build).Should().Pass();
            AssertRuntimeConfigDiagnostics(Path.Combine(build.GetOutputDirectory(DefaultTfm).FullName, $"{appName}.runtimeconfig.json"),
                metrics: buildDiagnosticsDefaults, diagnostics: false, httpActivityPropagation: buildDiagnosticsDefaults);

            var publish = CreatePublishCommand(testInstance);
            ExecuteCommand(publish, "-p:NoBuild=true").Should().Pass();
            AssertPublishDiagnostics(publish, metrics: false, diagnostics: false);
        }

        [TestMethod]
        [CoreMSBuildOnly]
        [Ignore("https://github.com/dotnet/sdk/issues/57775")]
        [DataRow(true)]
        [DataRow(false)]
        public void Publish_NoBuildSelectsNativePrelinkForEffectiveEventSourceSupport(bool enableTracing)
        {
            string targetFramework = ToolsetInfo.CurrentTargetFramework;
            var testInstance = CreateAspNetSdkTestAsset("VanillaWasm", identifier: enableTracing.ToString())
                .WithProjectChanges(project =>
                {
                    project.Root.Add(
                        new XElement("PropertyGroup",
                            new XElement("WasmFingerprintAssets", false),
                            new XElement("WasmBuildNative", false),
                            new XElement("PublishReadyToRun", false),
                            new XElement("WasmEmitSymbolMap", false)),
                        new XElement("ItemGroup",
                            new XElement("PackageReference", new XAttribute("Include", "OpenTelemetry.Extensions.Hosting"), new XAttribute("Version", "1.16.0"))),
                        new XElement("Target",
                            new XAttribute("Name", "_TestWriteNativePrelinks"),
                            new XAttribute("AfterTargets", "ProcessPublishFilesForWasm"),
                            new XElement("WriteLinesToFile",
                                new XAttribute("File", "publish-native-prelinks.txt"),
                                new XAttribute("Lines", "$(_WasmCoreClrProductionNativeDir)dotnet.native.wasm;$(_WasmCoreClrDiagnosticsNativeDir)dotnet.native.wasm"),
                                new XAttribute("Overwrite", "true"))));
                });

            var build = CreateBuildCommand(testInstance);
            ExecuteCommand(build, enableTracing ? "-p:EventSourceSupport=false" : "-p:EnableDiagnostics=true").Should().Pass();

            var publish = CreatePublishCommand(testInstance);
            string[] publishArgs = enableTracing
                ? ["-p:NoBuild=true"]
                : ["-p:NoBuild=true", "-p:EnableDiagnostics=true", "-p:EventSourceSupport=false"];
            ExecuteCommand(publish, publishArgs).Should().Pass();

            string[] prelinks = File.ReadAllLines(Path.Combine(publish.ProjectRootPath, "publish-native-prelinks.txt"));
            string frameworkPath = Path.Combine(publish.GetOutputDirectory(targetFramework).FullName, "wwwroot", "_framework");
            string expectedWasm = prelinks[enableTracing ? 1 : 0];
            string publishedWasm = Path.Combine(frameworkPath, "dotnet.native.wasm");
            File.ReadAllBytes(publishedWasm).AsSpan().SequenceEqual(File.ReadAllBytes(expectedWasm))
                .Should().BeTrue($"the published Wasm should match the {(enableTracing ? "Development" : "Production")} prelink");
            File.Exists(Path.Combine(frameworkPath, "dotnet.diagnostics.js")).Should().Be(enableTracing);
        }

        [TestMethod]
        [CoreMSBuildOnly]
        [DataRow("BlazorWebAssemblyDiagnosticsEnabled", true, true, true)]
        [DataRow("MetricsSupport", true, false, false)]
        [DataRow("ActivitySourceSupport", false, false, true)]
        public void Publish_RespectsBlazorDiagnosticsInPublishProfile(string property, bool expectedMetrics, bool expectedDiagnostics, bool expectedActivitySource)
        {
            var testInstance = CreateAspNetSdkTestAsset("BlazorWasmMinimal", identifier: property)
                .WithProjectChanges((_, project) =>
                {
                    project.Root.Add(new XElement("PropertyGroup", new XElement("WasmFingerprintAssets", false)));
                    AddPublishHostOptionsDump(project);
                });
            var profileDirectory = Path.Combine(testInstance.TestRoot, "Properties", "PublishProfiles");
            Directory.CreateDirectory(profileDirectory);
            File.WriteAllText(Path.Combine(profileDirectory, "Diagnostics.pubxml"),
                $"<Project><PropertyGroup><{property}>true</{property}></PropertyGroup></Project>");

            var publish = CreatePublishCommand(testInstance);
            ExecuteCommand(publish, "-p:PublishProfile=Diagnostics").Should().Pass();

            AssertPublishDiagnostics(publish, expectedMetrics, expectedDiagnostics, expectedActivitySource);
            AssertRuntimeConfigDiagnostics(Path.Combine(publish.GetOutputDirectory(DefaultTfm).FullName, "blazorwasm-minimal.runtimeconfig.json"), expectedMetrics, expectedDiagnostics, expectedActivitySource);

            // A later build without the profile regenerates the build runtimeconfig with the build defaults.
            var build = CreateBuildCommand(testInstance);
            ExecuteCommand(build).Should().Pass();
            AssertRuntimeConfigDiagnostics(Path.Combine(build.GetOutputDirectory(DefaultTfm).FullName, "blazorwasm-minimal.runtimeconfig.json"), metrics: true, diagnostics: true);
        }

        private const string PublishHostOptionsFile = "publish-host-options.txt";
        private const string PublishEventSourceSupportFile = "publish-event-source-support.txt";

        private static void AddPublishHostOptionsDump(XDocument project)
        {
            project.Root.Add(new XElement("Target",
                new XAttribute("Name", "_TestWritePublishHostOptions"),
                new XAttribute("AfterTargets", "PrepareForPublish"),
                new XElement("WriteLinesToFile",
                    new XAttribute("File", $"$(MSBuildProjectDirectory)/{PublishHostOptionsFile}"),
                    new XAttribute("Lines", "@(RuntimeHostConfigurationOption->'%(Identity)=%(Value)')"),
                    new XAttribute("Overwrite", "true")),
                new XElement("WriteLinesToFile",
                    new XAttribute("File", $"$(MSBuildProjectDirectory)/{PublishEventSourceSupportFile}"),
                    new XAttribute("Lines", "$(_WasmPublishEventSourceSupport)"),
                    new XAttribute("Overwrite", "true"))));
        }

        private static void AssertPublishDiagnostics(MSBuildCommand publish, bool metrics, bool diagnostics, bool? activitySource = null, bool? httpActivityPropagation = null)
        {
            var options = File.ReadAllLines(Path.Combine(publish.ProjectRootPath, PublishHostOptionsFile))
                .Select(line => line.Split('=', 2))
                .ToDictionary(parts => parts[0], parts => parts[1]);
            options["System.Diagnostics.Metrics.Meter.IsSupported"].Should().Be(metrics ? "true" : "false");
            options["System.Diagnostics.Tracing.EventSource.IsSupported"].Should().Be(diagnostics ? "true" : "false");
            File.ReadAllText(Path.Combine(publish.ProjectRootPath, PublishEventSourceSupportFile)).Trim()
                .Should().Be(diagnostics ? "true" : "false");
            options["System.Net.Http.EnableActivityPropagation"].Should().Be((httpActivityPropagation ?? diagnostics) ? "true" : "false");
            options["System.Diagnostics.ActivitySource.IsSupported"].Should().Be((activitySource ?? diagnostics) ? "true" : "false");
        }

        private static void AssertRuntimeConfigDiagnostics(string runtimeConfigPath, bool metrics, bool diagnostics, bool? activitySource = null, bool? httpActivityPropagation = null)
        {
            using var config = JsonDocument.Parse(File.ReadAllText(runtimeConfigPath));
            var options = config.RootElement.GetProperty("runtimeOptions").GetProperty("configProperties");
            options.GetProperty("System.Diagnostics.Metrics.Meter.IsSupported").GetBoolean().Should().Be(metrics);
            options.GetProperty("System.Diagnostics.Tracing.EventSource.IsSupported").GetBoolean().Should().Be(diagnostics);
            options.GetProperty("System.Net.Http.EnableActivityPropagation").GetBoolean().Should().Be(httpActivityPropagation ?? diagnostics);
            bool hasActivitySource = options.TryGetProperty("System.Diagnostics.ActivitySource.IsSupported", out var activitySourceOption);
            hasActivitySource.Should().Be(activitySource.HasValue);
            if (activitySource.HasValue)
            {
                activitySourceOption.GetBoolean().Should().Be(activitySource.Value);
            }
        }

        [TestMethod]
        [RequiresMSBuildVersion("17.12")]
        public void Publish_WithDefaultSettings_Works()
        {
            // Arrange
            var testAppName = "BlazorWasmWithLibrary";
            var testInstance = CreateAspNetSdkTestAsset(testAppName)
                .WithProjectChanges((path, project) =>
                {
                    var ns = project.Root.Name.Namespace;
                    var itemGroup = new XElement(ns + "PropertyGroup");
                    itemGroup.Add(new XElement("WasmFingerprintAssets", false));
                    project.Root.Add(itemGroup);
                });

            var publishCommand = CreatePublishCommand(testInstance, "blazorwasm");
            ExecuteCommand(publishCommand).Should().Pass();

            var publishDirectory = publishCommand.GetOutputDirectory(DefaultTfm);

            var expectedFiles = new[]
            {
                $"wwwroot/_framework/{WasmBootConfigFileName}",
                "wwwroot/_framework/blazor.webassembly.js",
                "wwwroot/_framework/dotnet.native.wasm",
                "wwwroot/_framework/blazorwasm.wasm",
                "wwwroot/_framework/System.Text.Json.wasm",
                "wwwroot/_content/RazorClassLibrary/wwwroot/exampleJsInterop.js",
                "wwwroot/_content/RazorClassLibrary/styles.css",
                "wwwroot/index.html",
                "wwwroot/js/LinkedScript.js",
                "wwwroot/css/app.css",
                "web.config"
            };

            publishDirectory.Should().HaveFiles(expectedFiles);

            var blazorPublishDirectory = Path.Combine(publishDirectory.ToString(), "wwwroot");
            var cssFile = new FileInfo(Path.Combine(blazorPublishDirectory, "css", "app.css"));
            cssFile.Should().Exist();
            cssFile.Should().Contain(".publish");

            new FileInfo(Path.Combine(publishDirectory.ToString(), "dist", "Fake-License.txt"));

            VerifyBootManifestHashes(testInstance, blazorPublishDirectory);
            VerifyServiceWorkerFiles(testInstance, blazorPublishDirectory,
                serviceWorkerPath: Path.Combine("serviceworkers", "my-service-worker.js"),
                serviceWorkerContent: "// This is the production service worker",
                assetsManifestPath: "custom-service-worker-assets.js");

            VerifyTypeGranularTrimming(blazorPublishDirectory);
        }

        [TestMethod]
        [RequiresMSBuildVersion("17.12")]
        public void Publish_Works_WithLibraryUsingHintPath()
        {
            // Arrange
            var testAppName = "BlazorWasmWithLibrary";
            var testInstance = CreateAspNetSdkTestAsset(testAppName)
                .WithProjectChanges((path, project) =>
                {
                    var ns = project.Root.Name.Namespace;
                    var itemGroup = new XElement(ns + "PropertyGroup");
                    itemGroup.Add(new XElement("WasmFingerprintAssets", false));
                    project.Root.Add(itemGroup);
                });

            testInstance.WithProjectChanges((project, document) =>
            {
                if (Path.GetFileNameWithoutExtension(project) == "blazorwasm")
                {
                    var reference = document
                        .Descendants()
                        .Single(e =>
                            e.Name == "ProjectReference" &&
                            e.Attribute("Include").Value == @"..\razorclasslibrary\RazorClassLibrary.csproj");

                    reference.Name = "Reference";
                    reference.Add(new XElement(
                        "HintPath",
                        Path.Combine("..", "razorclasslibrary", "bin", "Debug", DefaultTfm, "RazorClassLibrary.dll")));
                }
            });

            var buildLibraryCommand = CreateBuildCommand(testInstance, "razorclasslibrary");
            ExecuteCommand(buildLibraryCommand)
                .Should().Pass();

            var publishCommand = CreatePublishCommand(testInstance, "blazorwasm");
            ExecuteCommand(publishCommand).Should().Pass();

            var publishOutputDirectory = publishCommand.GetOutputDirectory(DefaultTfm).ToString();

            new FileInfo(Path.Combine(publishOutputDirectory, "wwwroot", "_framework", WasmBootConfigFileName)).Should().Exist();
            new FileInfo(Path.Combine(publishOutputDirectory, "wwwroot", "_framework", "blazor.webassembly.js")).Should().Exist();
            new FileInfo(Path.Combine(publishOutputDirectory, "wwwroot", "_framework", "dotnet.native.wasm")).Should().Exist();
            new FileInfo(Path.Combine(publishOutputDirectory, "wwwroot", "_framework", "dotnet.native.wasm.gz")).Should().Exist();
            new FileInfo(Path.Combine(publishOutputDirectory, "wwwroot", "_framework", "blazorwasm.wasm")).Should().Exist();
            new FileInfo(Path.Combine(publishOutputDirectory, "wwwroot", "_framework", "System.Text.Json.wasm")).Should().Exist();
            new FileInfo(Path.Combine(publishOutputDirectory, "wwwroot", "_framework", "System.Text.Json.wasm.gz")).Should().Exist();
            new FileInfo(Path.Combine(publishOutputDirectory, "wwwroot", "_framework", "System.Private.CoreLib.wasm")).Should().Exist();
            new FileInfo(Path.Combine(publishOutputDirectory, "wwwroot", "_framework", "System.Private.CoreLib.wasm.gz")).Should().Exist();

            new FileInfo(Path.Combine(publishOutputDirectory, "wwwroot", "_framework", "RazorClassLibrary.wasm")).Should().Exist();
        }

        [TestMethod]
        [RequiresMSBuildVersion("17.12")]
        public void Publish_WithScopedCss_Works()
        {
            // Arrange
            var testAppName = "BlazorWasmWithLibrary";
            var testInstance = CreateAspNetSdkTestAsset(testAppName)
                .WithProjectChanges((path, project) =>
                {
                    var ns = project.Root.Name.Namespace;
                    var itemGroup = new XElement(ns + "PropertyGroup");
                    itemGroup.Add(new XElement("WasmFingerprintAssets", false));
                    project.Root.Add(itemGroup);
                });
            File.WriteAllText(Path.Combine(testInstance.TestRoot, "blazorwasm", "App.razor.css"), "h1 { font-size: 16px; }");

            var publishCommand = CreatePublishCommand(testInstance, "blazorwasm");
            ExecuteCommand(publishCommand).Should().Pass();

            var publishDirectory = publishCommand.GetOutputDirectory(DefaultTfm);

            var blazorPublishDirectory = Path.Combine(publishDirectory.ToString(), "wwwroot");

            var expectedFiles = new[]
            {
                $"wwwroot/_framework/{WasmBootConfigFileName}",
                "wwwroot/_framework/blazor.webassembly.js",
                "wwwroot/_framework/dotnet.native.wasm",
                "wwwroot/_framework/blazorwasm.wasm",
                "wwwroot/_framework/System.Text.Json.wasm",
                "wwwroot/_content/RazorClassLibrary/wwwroot/exampleJsInterop.js",
                "wwwroot/_content/RazorClassLibrary/styles.css",
                "wwwroot/index.html",
                "wwwroot/js/LinkedScript.js",
                "wwwroot/blazorwasm.styles.css",
                "wwwroot/css/app.css",
                "web.config"
            };

            publishDirectory.Should().HaveFiles(expectedFiles);

            new FileInfo(Path.Combine(blazorPublishDirectory, "css", "app.css")).Should().Contain(".publish");

            VerifyBootManifestHashes(testInstance, blazorPublishDirectory);
            VerifyServiceWorkerFiles(testInstance, blazorPublishDirectory,
                serviceWorkerPath: Path.Combine("serviceworkers", "my-service-worker.js"),
                serviceWorkerContent: "// This is the production service worker",
                assetsManifestPath: "custom-service-worker-assets.js");
        }

        [TestMethod]
        [RequiresMSBuildVersion("17.12")]
        public void Publish_InRelease_Works()
        {
            // Arrange
            var testAppName = "BlazorWasmWithLibrary";
            var testInstance = CreateAspNetSdkTestAsset(testAppName)
                .WithProjectChanges((path, project) =>
                {
                    var ns = project.Root.Name.Namespace;
                    var itemGroup = new XElement(ns + "PropertyGroup");
                    itemGroup.Add(new XElement("WasmFingerprintAssets", false));
                    project.Root.Add(itemGroup);
                });

            File.WriteAllText(Path.Combine(testInstance.TestRoot, "blazorwasm", "App.razor.css"), "h1 { font-size: 16px; }");

            var publishCommand = CreatePublishCommand(testInstance, "blazorwasm");
            ExecuteCommand(publishCommand, "/p:Configuration=Release").Should().Pass();

            var publishDirectory = publishCommand.GetOutputDirectory(DefaultTfm, "Release");

            var blazorPublishDirectory = Path.Combine(publishDirectory.ToString(), "wwwroot");

            var expectedFiles = new[]
            {
                $"wwwroot/_framework/{WasmBootConfigFileName}",
                "wwwroot/_framework/blazor.webassembly.js",
                "wwwroot/_framework/dotnet.native.wasm",
                "wwwroot/_framework/blazorwasm.wasm",
                "wwwroot/_framework/System.Text.Json.wasm",
                "wwwroot/_content/RazorClassLibrary/wwwroot/exampleJsInterop.js",
                "wwwroot/_content/RazorClassLibrary/styles.css",
                "wwwroot/index.html",
                "wwwroot/js/LinkedScript.js",
                "wwwroot/blazorwasm.styles.css",
                "wwwroot/css/app.css",
                "web.config"
            };

            publishDirectory.Should().HaveFiles(expectedFiles);

            new FileInfo(Path.Combine(blazorPublishDirectory, "css", "app.css")).Should().Contain(".publish");
        }

        [TestMethod]
        [RequiresMSBuildVersion("17.12")]
        public void Publish_WithExistingWebConfig_Works()
        {
            // Arrange
            var testAppName = "BlazorWasmWithLibrary";
            var testInstance = CreateAspNetSdkTestAsset(testAppName);

            var webConfigContents = "test webconfig contents";
            File.WriteAllText(Path.Combine(testInstance.TestRoot, "blazorwasm", "web.config"), webConfigContents);

            var publishCommand = CreatePublishCommand(testInstance, "blazorwasm");
            ExecuteCommand(publishCommand, "/p:Configuration=Release").Should().Pass();

            // Verify web.config
            var outputDirectory = CreateBuildCommand(testInstance, "blazorwasm").GetOutputDirectory(configuration: "Release");
            var webConfig = outputDirectory.File("web.config");
            webConfig.Should().Exist();
            webConfig.Should().Contain(webConfigContents);
        }

        [TestMethod]
        [RequiresMSBuildVersion("17.12")]
        public void Publish_WithNoBuild_Works()
        {
            // Arrange
            var testAppName = "BlazorWasmWithLibrary";
            var testInstance = CreateAspNetSdkTestAsset(testAppName)
                .WithProjectChanges((path, project) =>
                {
                    var itemGroup = new XElement("PropertyGroup");
                    itemGroup.Add(new XElement("WasmFingerprintAssets", false));
                    project.Root.Add(itemGroup);
                });

            var buildCommand = CreateBuildCommand(testInstance, "blazorwasm");
            ExecuteCommand(buildCommand)
                .Should().Pass();

            var publishCommand = CreatePublishCommand(testInstance, "blazorwasm");
            ExecuteCommand(publishCommand, "/p:NoBuild=true").Should().Pass();

            var publishDirectory = publishCommand.GetOutputDirectory(DefaultTfm);
            var blazorPublishDirectory = Path.Combine(publishDirectory.ToString(), "wwwroot");

            var expectedFiles = new[]
            {
                $"wwwroot/_framework/{WasmBootConfigFileName}",
                "wwwroot/_framework/blazor.webassembly.js",
                "wwwroot/_framework/dotnet.native.wasm",
                "wwwroot/_framework/blazorwasm.wasm",
                "wwwroot/_framework/System.Text.Json.wasm",
                "wwwroot/_content/RazorClassLibrary/wwwroot/exampleJsInterop.js",
                "wwwroot/_content/RazorClassLibrary/styles.css",
                "wwwroot/index.html",
                "wwwroot/js/LinkedScript.js",
                "wwwroot/css/app.css",
                "web.config"
            };

            publishDirectory.Should().HaveFiles(expectedFiles);

            VerifyBootManifestHashes(testInstance, blazorPublishDirectory);
            VerifyServiceWorkerFiles(testInstance, blazorPublishDirectory,
                serviceWorkerPath: Path.Combine("serviceworkers", "my-service-worker.js"),
                serviceWorkerContent: "// This is the production service worker",
                assetsManifestPath: "custom-service-worker-assets.js");

            VerifyCompression(testInstance, blazorPublishDirectory);
        }

        [TestMethod]
        [RequiresMSBuildVersion("17.12")]
        [DataRow("different-path")]
        [DataRow("/different-path")]
        public void Publish_WithStaticWebBasePathWorks(string basePath)
        {
            // Arrange
            var testAppName = "BlazorWasmWithLibrary";
            var testInstance = CreateAspNetSdkTestAsset(testAppName, identifier: basePath);

            testInstance.WithProjectChanges((path, project) =>
            {
                if (path.Contains("blazorwasm"))
                {
                    var ns = project.Root.Name.Namespace;
                    var itemGroup = new XElement(ns + "PropertyGroup");
                    itemGroup.Add(new XElement("StaticWebAssetBasePath", basePath));
                    itemGroup.Add(new XElement("WasmFingerprintAssets", false));
                    project.Root.Add(itemGroup);
                }

            });

            var publishCommand = CreatePublishCommand(testInstance, "blazorwasm");
            ExecuteCommand(publishCommand).Should().Pass();

            var publishDirectory = publishCommand.GetOutputDirectory(DefaultTfm);

            var expectedFiles = new[]
            {
                $"wwwroot/different-path/_framework/{WasmBootConfigFileName}",
                "wwwroot/different-path/_framework/blazor.webassembly.js",
                "wwwroot/different-path/_framework/dotnet.native.wasm",
                "wwwroot/different-path/_framework/blazorwasm.wasm",
                "wwwroot/different-path/_framework/System.Text.Json.wasm",
                "wwwroot/different-path/_content/RazorClassLibrary/wwwroot/exampleJsInterop.js",
                "wwwroot/different-path/_content/RazorClassLibrary/styles.css",
                "wwwroot/different-path/index.html",
                "wwwroot/different-path/js/LinkedScript.js",
                "wwwroot/different-path/css/app.css",
                "web.config"
            };

            publishDirectory.Should().HaveFiles(expectedFiles);

            // Verify nothing is published directly to the wwwroot directory
            new DirectoryInfo(Path.Combine(publishDirectory.ToString(), "wwwroot")).Should().HaveDirectory("different-path");

            var blazorPublishDirectory = Path.Combine(publishDirectory.ToString(), "wwwroot", "different-path");

            // Verify web.config
            var content = File.ReadAllText(Path.Combine(publishDirectory.ToString(), "web.config"));
            content.Should().Contain("<remove fileExtension=\".blat\" />");


            VerifyBootManifestHashes(testInstance, blazorPublishDirectory);
            VerifyServiceWorkerFiles(testInstance,
                Path.Combine(publishDirectory.ToString(), "wwwroot"),
                serviceWorkerPath: Path.Combine("serviceworkers", "my-service-worker.js"),
                serviceWorkerContent: "// This is the production service worker",
                assetsManifestPath: "custom-service-worker-assets.js",
                staticWebAssetsBasePath: "different-path");
        }

        [TestMethod]
        [RequiresMSBuildVersion("17.12")]
        [DataRow("different-path/")]
        [DataRow("/different-path/")]
        public void Publish_Hosted_WithStaticWebBasePathWorks(string basePath)
        {
            var testAppName = "BlazorHosted";
            var testInstance = CreateAspNetSdkTestAsset(testAppName, identifier: basePath);

            testInstance.WithProjectChanges((path, project) =>
            {
                if (path.Contains("blazorwasm"))
                {
                    var ns = project.Root.Name.Namespace;
                    var itemGroup = new XElement(ns + "PropertyGroup");
                    itemGroup.Add(new XElement("StaticWebAssetBasePath", basePath));
                    itemGroup.Add(new XElement("WasmFingerprintAssets", false));
                    project.Root.Add(itemGroup);
                }

            });

            var publishCommand = CreatePublishCommand(testInstance, "blazorhosted");
            ExecuteCommand(publishCommand).Should().Pass();

            var publishDirectory = publishCommand.GetOutputDirectory(DefaultTfm);

            var expectedFiles = new[]
            {
                $"wwwroot/different-path/_framework/{WasmBootConfigFileName}",
                "wwwroot/different-path/_framework/blazor.webassembly.js",
                "wwwroot/different-path/_framework/dotnet.native.wasm",
                "wwwroot/different-path/_framework/dotnet.native.wasm.br",
                "wwwroot/different-path/_framework/dotnet.native.wasm.gz",
                "wwwroot/different-path/_framework/blazorwasm.wasm",
                "wwwroot/different-path/_framework/blazorwasm.wasm.gz",
                "wwwroot/different-path/_framework/System.Text.Json.wasm",
                "wwwroot/different-path/_framework/System.Text.Json.wasm.gz",
                "wwwroot/different-path/_framework/System.Text.Json.wasm.br",
                "wwwroot/different-path/_framework/RazorClassLibrary.wasm.gz",
                "wwwroot/different-path/_framework/RazorClassLibrary.wasm.br",
                "wwwroot/_content/RazorClassLibrary/wwwroot/exampleJsInterop.js",
                "wwwroot/_content/RazorClassLibrary/styles.css",
                "wwwroot/different-path/index.html",
                "web.config"
            };

            publishDirectory.Should().HaveFiles(expectedFiles);

            // Verify nothing is published directly to the wwwroot directory
            new DirectoryInfo(Path.Combine(publishDirectory.ToString(), "wwwroot")).Should().HaveDirectory("different-path");

            var blazorPublishDirectory = Path.Combine(publishDirectory.ToString(), "wwwroot", "different-path");

            VerifyBootManifestHashes(testInstance, blazorPublishDirectory);
        }

        private static void VerifyCompression(TestAsset testAsset, string blazorPublishDirectory)
        {
            var original = Path.Combine(blazorPublishDirectory, "_framework", WasmBootConfigFileName);
            var compressed = Path.Combine(blazorPublishDirectory, "_framework", $"{WasmBootConfigFileName}.br");
            using var brotliStream = new BrotliStream(File.OpenRead(compressed), CompressionMode.Decompress);
            using var textReader = new StreamReader(brotliStream);
            var uncompressedText = textReader.ReadToEnd();
            var originalText = File.ReadAllText(original);

            uncompressedText.Should().Be(originalText);
        }

        [TestMethod]
        [RequiresMSBuildVersion("17.12")]
        public void Publish_WithTrimmingdDisabled_Works()
        {
            // Arrange
            var testAppName = "BlazorWasmWithLibrary";
            var testInstance = CreateAspNetSdkTestAsset(testAppName);

            testInstance.WithProjectChanges((path, project) =>
            {
                if (path.Contains("blazorwasm"))
                {
                    var ns = project.Root.Name.Namespace;
                    var itemGroup = new XElement(ns + "PropertyGroup");
                    itemGroup.Add(new XElement("PublishTrimmed", false));
                    itemGroup.Add(new XElement("WasmFingerprintAssets", false));
                    project.Root.Add(itemGroup);
                }
            });

            var publishCommand = CreatePublishCommand(testInstance, "blazorwasm");
            ExecuteCommand(publishCommand).Should().Pass();

            var publishDirectory = publishCommand.GetOutputDirectory(DefaultTfm);
            var blazorPublishDirectory = Path.Combine(publishDirectory.ToString(), "wwwroot");

            publishDirectory.Should().HaveFiles(new[]
            {
                $"wwwroot/_framework/{WasmBootConfigFileName}",
                "wwwroot/_framework/blazor.webassembly.js",
                "wwwroot/_framework/dotnet.native.wasm",
                "wwwroot/_framework/blazorwasm.wasm",
                "wwwroot/_framework/System.Text.Json.wasm"
            });

            // Verify compression works
            publishDirectory.Should().HaveFiles(new[]
            {
                "wwwroot/_framework/dotnet.native.wasm.br",
                "wwwroot/_framework/System.Text.Json.wasm.br"
            });

            // Verify static assets are in the publish directory
            publishDirectory.Should().HaveFiles(new[]
            {
                "wwwroot/index.html"
            });

            // Verify referenced static web assets
            publishDirectory.Should().HaveFiles(new[]
            {
                "wwwroot/_content/RazorClassLibrary/wwwroot/exampleJsInterop.js",
                "wwwroot/_content/RazorClassLibrary/styles.css",
            });

            // Verify web.config
            publishDirectory.Should().HaveFiles(new[]
            {
                "web.config"
            });

            VerifyBootManifestHashes(testInstance, blazorPublishDirectory);
            VerifyServiceWorkerFiles(testInstance, blazorPublishDirectory,
                serviceWorkerPath: Path.Combine("serviceworkers", "my-service-worker.js"),
                serviceWorkerContent: "// This is the production service worker",
                assetsManifestPath: "custom-service-worker-assets.js");

            // Verify assemblies are not trimmed
            var loggingAssemblyPath = Path.Combine(blazorPublishDirectory, "_framework", "Microsoft.Extensions.Logging.wasm");
            VerifyAssemblyHasTypes(loggingAssemblyPath, new[] { "Microsoft.Extensions.Logging.LoggerFactory" });
        }

        [TestMethod]
        [Ignore("https://github.com/dotnet/sdk/issues/52429")]
        public void Publish_SatelliteAssemblies_AreCopiedToBuildOutput()
        {
            // Arrange
            var testAppName = "BlazorHosted";
            var testInstance = CreateAspNetSdkTestAsset(testAppName)
                .WithProjectChanges((path, project) =>
                {
                    if (path.Contains("blazorwasm"))
                    {
                        var ns = project.Root.Name.Namespace;
                        var itemGroup = new XElement(ns + "PropertyGroup");
                        itemGroup.Add(new XElement("WasmFingerprintAssets", false));
                        project.Root.Add(itemGroup);
                    }
                });

            testInstance.WithProjectChanges((path, project) =>
            {
                if (path.Contains("blazorwasm"))
                {
                    var ns = project.Root.Name.Namespace;
                    var propertyGroup = new XElement(ns + "PropertyGroup");
                    propertyGroup.Add(new XElement("WasmFingerprintAssets", false));
                    propertyGroup.Add(new XElement("DefineConstants", @"$(DefineConstants);REFERENCE_classlibrarywithsatelliteassemblies"));
                    var itemGroup = new XElement(ns + "ItemGroup");
                    itemGroup.Add(new XElement("ProjectReference", new XAttribute("Include", @"..\classlibrarywithsatelliteassemblies\classlibrarywithsatelliteassemblies.csproj")));
                    project.Root.Add(propertyGroup);
                    project.Root.Add(itemGroup);
                }
            });

            var publishCommand = CreatePublishCommand(testInstance, "blazorwasm");
            ExecuteCommand(publishCommand).Should().Pass();

            var publishDirectory = publishCommand.GetOutputDirectory(DefaultTfm);
            var blazorPublishDirectory = Path.Combine(publishDirectory.ToString(), "wwwroot");

            publishDirectory.Should().HaveFiles(new[]
            {
                "wwwroot/_framework/Microsoft.CodeAnalysis.CSharp.wasm",
                "wwwroot/_framework/fr/Microsoft.CodeAnalysis.CSharp.resources.wasm"
            });

            var bootJsonData = new FileInfo(Path.Combine(blazorPublishDirectory, "_framework", WasmBootConfigFileName));
            bootJsonData.Should().Contain("\"Microsoft.CodeAnalysis.CSharp.wasm\"");
            bootJsonData.Should().Contain("\"fr\"");
            bootJsonData.Should().Contain("\"Microsoft.CodeAnalysis.CSharp.resources.wasm\"");

            VerifyBootManifestHashes(testInstance, blazorPublishDirectory);
        }

        [TestMethod]
        [RequiresMSBuildVersion("17.12")]
        public void Publish_HostedApp_DefaultSettings_Works()
        {
            // Arrange
            var testAppName = "BlazorHosted";
            var testInstance = CreateAspNetSdkTestAsset(testAppName)
                .WithProjectChanges((path, project) =>
                {
                    if (path.Contains("blazorwasm"))
                    {
                        var ns = project.Root.Name.Namespace;
                        var itemGroup = new XElement(ns + "PropertyGroup");
                        itemGroup.Add(new XElement("WasmFingerprintAssets", false));
                        project.Root.Add(itemGroup);
                    }
                });

            var publishCommand = CreatePublishCommand(testInstance, "blazorhosted");
            ExecuteCommand(publishCommand).Should().Pass();

            var publishOutputDirectory = publishCommand.GetOutputDirectory(DefaultTfm);

            // Verification for https://github.com/dotnet/aspnetcore/issues/19926. Verify binaries for projects
            // referenced by the Hosted project appear in the publish directory
            publishOutputDirectory.Should().HaveFiles(new[]
            {
                "RazorClassLibrary.dll",
                "blazorwasm.dll"
            });
            AssertRuntimeConfigDiagnostics(Path.Combine(publishOutputDirectory.FullName, "blazorwasm.runtimeconfig.json"), metrics: false, diagnostics: false, activitySource: false);

            var blazorPublishDirectory = Path.Combine(publishOutputDirectory.ToString(), "wwwroot");
            publishOutputDirectory.Should().HaveFiles(new[]
            {
                $"wwwroot/_framework/{WasmBootConfigFileName}",
                "wwwroot/_framework/blazor.webassembly.js",
                "wwwroot/_framework/dotnet.native.wasm",
                "wwwroot/_framework/blazorwasm.wasm",
                "wwwroot/_framework/System.Text.Json.wasm"
            });

            // Verify project references appear as static web assets
            publishOutputDirectory.Should().HaveFiles(new[]
            {
                "wwwroot/_framework/RazorClassLibrary.wasm",
                "RazorClassLibrary.dll"
            });

            // Verify static assets are in the publish directory
            publishOutputDirectory.Should().HaveFiles(new[]
            {
                "wwwroot/index.html"
            });

            // Verify static web assets from referenced projects are copied.
            publishOutputDirectory.Should().HaveFiles(new[]
            {
                "wwwroot/_content/RazorClassLibrary/wwwroot/exampleJsInterop.js",
                "wwwroot/_content/RazorClassLibrary/styles.css",
            });

            // Verify web.config
            publishOutputDirectory.Should().HaveFiles(new[]
            {
                "web.config"
            });

            VerifyBootManifestHashes(testInstance, blazorPublishDirectory);

            // Verify compression works
            publishOutputDirectory.Should().HaveFiles(new[]
            {
                "wwwroot/_framework/dotnet.native.wasm.br",
                "wwwroot/_framework/blazorwasm.wasm.br",
                "wwwroot/_framework/RazorClassLibrary.wasm.br",
                "wwwroot/_framework/System.Text.Json.wasm.br"
            });

            publishOutputDirectory.Should().HaveFiles(new[]
            {
                "wwwroot/_framework/dotnet.native.wasm.gz",
                "wwwroot/_framework/blazorwasm.wasm.gz",
                "wwwroot/_framework/RazorClassLibrary.wasm.gz",
                "wwwroot/_framework/System.Text.Json.wasm.gz"
            });

            VerifyServiceWorkerFiles(testInstance, blazorPublishDirectory,
                serviceWorkerPath: Path.Combine("serviceworkers", "my-service-worker.js"),
                serviceWorkerContent: "// This is the production service worker",
                assetsManifestPath: "custom-service-worker-assets.js");

            VerifyTypeGranularTrimming(blazorPublishDirectory);
        }

        [TestMethod]
        [RequiresMSBuildVersion("17.12")]
        public void Publish_HostedApp_ProducesBootJsonDataWithExpectedContent()
        {
            // Arrange
            var testAppName = "BlazorHosted";
            var testInstance = CreateAspNetSdkTestAsset(testAppName)
                .WithProjectChanges((path, project) =>
                {
                    if (path.Contains("blazorwasm"))
                    {
                        var ns = project.Root.Name.Namespace;
                        var itemGroup = new XElement(ns + "PropertyGroup");
                        itemGroup.Add(new XElement("WasmFingerprintAssets", false));
                        project.Root.Add(itemGroup);
                    }
                });

            var wwwroot = Path.Combine(testInstance.TestRoot, "blazorwasm", "wwwroot");
            File.WriteAllText(Path.Combine(wwwroot, "appsettings.json"), "Default settings");
            File.WriteAllText(Path.Combine(wwwroot, "appsettings.development.json"), "Development settings");

            var publishCommand = CreatePublishCommand(testInstance, "blazorhosted");
            ExecuteCommand(publishCommand).Should().Pass();

            var buildOutputDirectory = publishCommand.GetOutputDirectory(DefaultTfm).ToString();

            var bootJsonPath = Path.Combine(buildOutputDirectory, "wwwroot", "_framework", WasmBootConfigFileName);
            var bootJsonData = ReadBootJsonData(bootJsonPath);

            bootJsonData.resources.wasmNative.Should().ContainKey("dotnet.native.wasm");

            var assemblies = bootJsonData.resources.assembly;
            assemblies.Should().ContainKey("blazorwasm.wasm");
            assemblies.Should().ContainKey("RazorClassLibrary.wasm");
            assemblies.Should().ContainKey("System.Text.Json.wasm");

            bootJsonData.resources.satelliteResources.Should().BeNull();

            bootJsonData.config.Should().Contain("../appsettings.json");
            bootJsonData.config.Should().Contain("../appsettings.development.json");
        }

        [TestMethod]
        [Ignore("https://github.com/dotnet/sdk/issues/52429")]
        public void Publish_HostedApp_WithSatelliteAssemblies()
        {
            // Arrange
            var testAppName = "BlazorHosted";
            var testInstance = CreateAspNetSdkTestAsset(testAppName)
                .WithProjectChanges((path, project) =>
                {
                    if (path.Contains("blazorwasm"))
                    {
                        var ns = project.Root.Name.Namespace;
                        var itemGroup = new XElement(ns + "PropertyGroup");
                        itemGroup.Add(new XElement("WasmFingerprintAssets", false));
                        project.Root.Add(itemGroup);
                    }
                });

            testInstance.WithProjectChanges((path, project) =>
            {
                if (path.Contains("blazorwasm"))
                {
                    var ns = project.Root.Name.Namespace;
                    // Workaround for https://github.com/mono/linker/issues/1390
                    var propertyGroup = new XElement(ns + "PropertyGroup");

                    propertyGroup.Add(new XElement("PublishTrimmed", false));
                    propertyGroup.Add(new XElement("WasmFingerprintAssets", false));
                    propertyGroup.Add(new XElement("DefineConstants", @"$(DefineConstants);REFERENCE_classlibrarywithsatelliteassemblies"));
                    var itemGroup = new XElement(ns + "ItemGroup");
                    itemGroup.Add(new XElement("ProjectReference", new XAttribute("Include", @"..\classlibrarywithsatelliteassemblies\classlibrarywithsatelliteassemblies.csproj")));
                    project.Root.Add(propertyGroup);
                    project.Root.Add(itemGroup);
                }

            });

            var resxfileInProject = Path.Combine(testInstance.TestRoot, "blazorwasm", "Resources.ja.resx.txt");
            File.Move(resxfileInProject, Path.Combine(testInstance.TestRoot, "blazorwasm", "Resource.ja.resx"));

            var publishCommand = CreatePublishCommand(testInstance, "blazorhosted");
            ExecuteCommand(publishCommand).Should().Pass();

            var publishOutputDirectory = publishCommand.GetOutputDirectory(DefaultTfm);

            var bootJsonData = new FileInfo(Path.Combine(publishOutputDirectory.ToString(), "wwwroot", "_framework", WasmBootConfigFileName));

            publishOutputDirectory.Should().HaveFiles(new[]
            {
                "wwwroot/_framework/blazorwasm.wasm",
                "wwwroot/_framework/classlibrarywithsatelliteassemblies.wasm",
                "wwwroot/_framework/Microsoft.CodeAnalysis.CSharp.wasm",
                "wwwroot/_framework/fr/Microsoft.CodeAnalysis.CSharp.resources.wasm",
            });

            bootJsonData.Should().Contain("\"Microsoft.CodeAnalysis.CSharp.wasm\"");
            bootJsonData.Should().Contain("\"fr\"");
            bootJsonData.Should().Contain("\"Microsoft.CodeAnalysis.CSharp.resources.wasm\"");
        }

        [TestMethod]
        [RequiresMSBuildVersion("17.12")]
        // Regression test for https://github.com/dotnet/aspnetcore/issues/18752
        public void Publish_HostedApp_WithoutTrimming_Works()
        {
            // Arrange
            var testAppName = "BlazorHosted";
            var testInstance = CreateAspNetSdkTestAsset(testAppName);

            testInstance.WithProjectChanges((path, project) =>
            {
                if (path.Contains("blazorwasm"))
                {
                    var ns = project.Root.Name.Namespace;
                    var propertyGroup = new XElement(ns + "PropertyGroup");
                    propertyGroup.Add(new XElement("WasmFingerprintAssets", false));
                    propertyGroup.Add(new XElement("PublishTrimmed", false));
                    project.Root.Add(propertyGroup);
                }
            });

            // VS builds projects individually and then a publish with BuildDependencies=false, but building the main project is a close enough approximation for this test.
            var buildCommand = CreateBuildCommand(testInstance, "blazorwasm");
            ExecuteCommand(buildCommand).Should().Pass();

            // Publish
            var publishCommand = CreatePublishCommand(testInstance, "blazorhosted");
            ExecuteCommand(publishCommand, "/p:BuildDependencies=false", "/bl").Should().Pass();

            var publishDirectory = publishCommand.GetOutputDirectory(DefaultTfm);
            // Make sure the main project exists
            new FileInfo(Path.Combine(publishDirectory.ToString(), "blazorhosted.dll")).Should().Exist();

            // Verification for https://github.com/dotnet/aspnetcore/issues/19926. Verify binaries for projects
            // referenced by the Hosted project appear in the publish directory
            publishDirectory.Should().HaveFiles(new[]
            {
                "RazorClassLibrary.dll",
                "blazorwasm.dll"
            });

            publishDirectory.Should().HaveFiles(new[]
            {
                $"wwwroot/_framework/{WasmBootConfigFileName}",
                "wwwroot/_framework/blazor.webassembly.js",
                "wwwroot/_framework/dotnet.native.wasm",
                "wwwroot/_framework/blazorwasm.wasm",
                "wwwroot/_framework/System.Text.Json.wasm"
            });

            // Verify project references appear as static web assets
            // Also verify project references to the server project appear in the publish output
            publishDirectory.Should().HaveFiles(new[]
            {
                "wwwroot/_framework/RazorClassLibrary.wasm",
                "RazorClassLibrary.dll"
            });

            // Verify static assets are in the publish directory
            publishDirectory.Should().HaveFiles(new[]
            {
                "wwwroot/index.html"
            });

            // Verify static web assets from referenced projects are copied.
            publishDirectory.Should().HaveFiles(new[]
            {
                "wwwroot/_content/RazorClassLibrary/wwwroot/exampleJsInterop.js",
                "wwwroot/_content/RazorClassLibrary/styles.css",
            });

            // Verify web.config
            publishDirectory.Should().HaveFiles(new[]
            {
                "web.config"
            });

            VerifyBootManifestHashes(testInstance, Path.Combine(publishDirectory.ToString(), "wwwroot"));

            // Verify compression works
            publishDirectory.Should().HaveFiles(new[]
            {
                "wwwroot/_framework/dotnet.native.wasm.br",
                "wwwroot/_framework/blazorwasm.wasm.br",
                "wwwroot/_framework/RazorClassLibrary.wasm.br",
                "wwwroot/_framework/System.Text.Json.wasm.br"
            });

            publishDirectory.Should().HaveFiles(new[]
            {
                "wwwroot/_framework/dotnet.native.wasm.gz",
                "wwwroot/_framework/blazorwasm.wasm.gz",
                "wwwroot/_framework/RazorClassLibrary.wasm.gz",
                "wwwroot/_framework/System.Text.Json.wasm.gz"
            });

            VerifyServiceWorkerFiles(testInstance, Path.Combine(publishDirectory.ToString(), "wwwroot"),
                serviceWorkerPath: Path.Combine("serviceworkers", "my-service-worker.js"),
                serviceWorkerContent: "// This is the production service worker",
                assetsManifestPath: "custom-service-worker-assets.js");
        }

        [TestMethod]
        [RequiresMSBuildVersion("17.12")]
        public void Publish_HostedApp_WithNoBuild_Works()
        {
            // Arrange
            var testAppName = "BlazorHosted";
            var testInstance = CreateAspNetSdkTestAsset(testAppName)
                .WithProjectChanges((path, project) =>
                {
                    if (path.Contains("blazorwasm"))
                    {
                        var ns = project.Root.Name.Namespace;
                        var itemGroup = new XElement(ns + "PropertyGroup");
                        itemGroup.Add(new XElement("WasmFingerprintAssets", false));
                        project.Root.Add(itemGroup);
                    }
                });

            var buildCommand = CreateBuildCommand(testInstance, "blazorhosted");
            ExecuteCommand(buildCommand).Should().Pass();

            var publishCommand = CreatePublishCommand(testInstance, "blazorhosted");
            ExecuteCommand(publishCommand, "/p:NoBuild=true").Should().Pass();

            var publishDirectory = publishCommand.GetOutputDirectory(DefaultTfm);
            // Make sure the main project exists
            new FileInfo(Path.Combine(publishDirectory.ToString(), "blazorhosted.dll")).Should().Exist();

            publishDirectory.Should().HaveFiles(new[]
            {
                $"wwwroot/_framework/{WasmBootConfigFileName}",
                "wwwroot/_framework/blazor.webassembly.js",
                "wwwroot/_framework/dotnet.native.wasm",
                "wwwroot/_framework/blazorwasm.wasm",
                "wwwroot/_framework/System.Text.Json.wasm"
            });

            // Verify static assets are in the publish directory
            publishDirectory.Should().HaveFiles(new[]
            {
                "wwwroot/index.html"
            });

            // Verify static web assets from referenced projects are copied.
            publishDirectory.Should().HaveFiles(new[]
            {
                "wwwroot/_content/RazorClassLibrary/wwwroot/exampleJsInterop.js",
                "wwwroot/_content/RazorClassLibrary/styles.css",
            });

            // Verify web.config
            publishDirectory.Should().HaveFiles(new[]
            {
                "web.config"
            });

            VerifyBootManifestHashes(testInstance, Path.Combine(publishDirectory.ToString(), "wwwroot"));
            VerifyServiceWorkerFiles(testInstance, Path.Combine(publishDirectory.ToString(), "wwwroot"),
                serviceWorkerPath: Path.Combine("serviceworkers", "my-service-worker.js"),
                serviceWorkerContent: "// This is the production service worker",
                assetsManifestPath: "custom-service-worker-assets.js");
        }

        [TestMethod]
        [RequiresMSBuildVersion("17.12")]
        public void Publish_HostedApp_VisualStudio()
        {
            // Simulates publishing the same way VS does by setting BuildProjectReferences=false.
            // Arrange
            var testAppName = "BlazorHosted";
            var testInstance = CreateAspNetSdkTestAsset(testAppName)
                .WithProjectChanges((path, project) =>
                {
                    if (path.Contains("blazorwasm"))
                    {
                        var ns = project.Root.Name.Namespace;
                        var itemGroup = new XElement(ns + "PropertyGroup");
                        itemGroup.Add(new XElement("WasmFingerprintAssets", false));
                        project.Root.Add(itemGroup);
                    }
                });

            // VS builds projects individually and then a publish with BuildDependencies=false, but building the main project is a close enough approximation for this test.
            var buildCommand = CreateBuildCommand(testInstance, "blazorwasm");
            ExecuteCommand(buildCommand, "/p:BuildInsideVisualStudio=true").Should().Pass();

            // Publish
            var publishCommand = CreatePublishCommand(testInstance, "blazorhosted");
            ExecuteCommand(publishCommand, "/p:BuildProjectReferences=false", "/p:BuildInsideVisualStudio=true").Should().Pass();

            var publishDirectory = publishCommand.GetOutputDirectory(DefaultTfm);
            // Make sure the main project exists
            new FileInfo(Path.Combine(publishDirectory.ToString(), "blazorhosted.dll")).Should().Exist();

            // Verification for https://github.com/dotnet/aspnetcore/issues/19926. Verify binaries for projects
            // referenced by the Hosted project appear in the publish directory
            publishDirectory.Should().HaveFiles(new[]
            {
                "RazorClassLibrary.dll",
                "blazorwasm.dll"
            });

            publishDirectory.Should().HaveFiles(new[]
            {
                $"wwwroot/_framework/{WasmBootConfigFileName}",
                "wwwroot/_framework/blazor.webassembly.js",
                "wwwroot/_framework/dotnet.native.wasm",
                "wwwroot/_framework/blazorwasm.wasm",
                "wwwroot/_framework/System.Text.Json.wasm"
            });

            // Verify project references appear as static web assets
            // Also verify project references to the server project appear in the publish output
            publishDirectory.Should().HaveFiles(new[]
            {
                "wwwroot/_framework/RazorClassLibrary.wasm",
                "RazorClassLibrary.dll"
            });

            // Verify static assets are in the publish directory
            publishDirectory.Should().HaveFiles(new[]
            {
                "wwwroot/index.html"
            });

            // Verify static web assets from referenced projects are copied.
            publishDirectory.Should().HaveFiles(new[]
            {
                "wwwroot/_content/RazorClassLibrary/wwwroot/exampleJsInterop.js",
                "wwwroot/_content/RazorClassLibrary/styles.css",
            });

            // Verify web.config
            publishDirectory.Should().HaveFiles(new[]
            {
                "web.config"
            });

            VerifyBootManifestHashes(testInstance, Path.Combine(publishDirectory.ToString(), "wwwroot"));

            // Verify compression works
            publishDirectory.Should().HaveFiles(new[]
            {
                "wwwroot/_framework/dotnet.native.wasm.br",
                "wwwroot/_framework/blazorwasm.wasm.br",
                "wwwroot/_framework/RazorClassLibrary.wasm.br",
                "wwwroot/_framework/System.Text.Json.wasm.br"
            });

            var blazorPublishDirectory = Path.Combine(publishDirectory.ToString(), "wwwroot");

            VerifyBootManifestHashes(testInstance, blazorPublishDirectory);
            VerifyServiceWorkerFiles(testInstance, blazorPublishDirectory,
                serviceWorkerPath: Path.Combine("serviceworkers", "my-service-worker.js"),
                serviceWorkerContent: "// This is the production service worker",
                assetsManifestPath: "custom-service-worker-assets.js");
        }

        [TestMethod]
        [RequiresMSBuildVersion("17.12")]
        public void Publish_HostedAppWithScopedCss_VisualStudio()
        {
            // Simulates publishing the same way VS does by setting BuildProjectReferences=false.
            var testAppName = "BlazorHosted";
            var testInstance = CreateAspNetSdkTestAsset(testAppName)
                .WithProjectChanges((path, project) =>
                {
                    if (path.Contains("blazorwasm"))
                    {
                        var ns = project.Root.Name.Namespace;
                        var itemGroup = new XElement(ns + "PropertyGroup");
                        itemGroup.Add(new XElement("WasmFingerprintAssets", false));
                        project.Root.Add(itemGroup);
                    }
                });

            File.WriteAllText(Path.Combine(testInstance.TestRoot, "blazorwasm", "App.razor.css"), "h1 { font-size: 16px; }");

            // VS builds projects individually and then a publish with BuildDependencies=false, but building the main project is a close enough approximation for this test.
            var buildCommand = CreateBuildCommand(testInstance, "blazorwasm");
            ExecuteCommand(buildCommand, "/bl:build.msbuild.binlog", "/p:BuildInsideVisualStudio=true", "/p:Configuration=Release").Should().Pass();

            // Publish
            var publishCommand = CreatePublishCommand(testInstance, "blazorhosted");
            ExecuteCommand(publishCommand, "/bl:publish.msbuild.binlog", "/p:BuildProjectReferences=false", "/p:BuildInsideVisualStudio=true", "/p:Configuration=Release").Should().Pass();

            var publishDirectory = publishCommand.GetOutputDirectory(DefaultTfm, "Release");
            var blazorPublishDirectory = Path.Combine(publishDirectory.ToString(), "wwwroot");

            // Make sure the main project exists
            new FileInfo(Path.Combine(publishDirectory.ToString(), "blazorhosted.dll")).Should().Exist();

            // Verification for https://github.com/dotnet/aspnetcore/issues/19926. Verify binaries for projects
            // referenced by the Hosted project appear in the publish directory
            publishDirectory.Should().HaveFiles(new[]
            {
                "RazorClassLibrary.dll",
                "blazorwasm.dll"
            });

            publishDirectory.Should().HaveFiles(new[]
            {
                $"wwwroot/_framework/{WasmBootConfigFileName}",
                "wwwroot/_framework/blazor.webassembly.js",
                "wwwroot/_framework/dotnet.native.wasm",
                "wwwroot/_framework/blazorwasm.wasm",
                "wwwroot/_framework/System.Text.Json.wasm"
            });

            // Verify project references appear as static web assets
            // Also verify project references to the server project appear in the publish output
            publishDirectory.Should().HaveFiles(new[]
            {
                "wwwroot/_framework/RazorClassLibrary.wasm",
                "RazorClassLibrary.dll"
            });

            // Verify static assets are in the publish directory
            publishDirectory.Should().HaveFiles(new[]
            {
                "wwwroot/index.html"
            });

            // Verify scoped css
            publishDirectory.Should().HaveFiles(new[]
            {
                "wwwroot/blazorwasm.styles.css"
            });

            // Verify static web assets from referenced projects are copied.
            publishDirectory.Should().HaveFiles(new[]
            {
                "wwwroot/_content/RazorClassLibrary/wwwroot/exampleJsInterop.js",
                "wwwroot/_content/RazorClassLibrary/styles.css",
            });

            // Verify web.config
            publishDirectory.Should().HaveFiles(new[]
            {
                "web.config"
            });

            VerifyBootManifestHashes(testInstance, Path.Combine(publishDirectory.ToString(), "wwwroot"));

            // Verify compression works
            publishDirectory.Should().HaveFiles(new[]
            {
                "wwwroot/_framework/dotnet.native.wasm.br",
                "wwwroot/_framework/blazorwasm.wasm.br",
                "wwwroot/_framework/RazorClassLibrary.wasm.br",
                "wwwroot/_framework/System.Text.Json.wasm.br"
            });

            VerifyBootManifestHashes(testInstance, blazorPublishDirectory);
            VerifyServiceWorkerFiles(testInstance, blazorPublishDirectory,
                serviceWorkerPath: Path.Combine("serviceworkers", "my-service-worker.js"),
                serviceWorkerContent: "// This is the production service worker",
                assetsManifestPath: "custom-service-worker-assets.js");
        }

        // Regression test to verify satellite assemblies from the blazor app are copied to the published app's wwwroot output directory as
        // part of publishing in VS
        [TestMethod]
        [Ignore("https://github.com/dotnet/sdk/issues/52429")]
        public void Publish_HostedApp_VisualStudio_WithSatelliteAssemblies()
        {
            var testAppName = "BlazorWasmWithLibrary";
            var testInstance = CreateAspNetSdkTestAsset(testAppName)
                .WithProjectChanges((path, project) =>
                {
                    if (path.Contains("blazorwasm"))
                    {
                        var ns = project.Root.Name.Namespace;
                        var itemGroup = new XElement(ns + "PropertyGroup");
                        itemGroup.Add(new XElement("WasmFingerprintAssets", false));
                        project.Root.Add(itemGroup);
                    }
                });

            testInstance.WithProjectChanges((path, project) =>
            {
                if (path.Contains("blazorwasm"))
                {
                    var ns = project.Root.Name.Namespace;
                    var propertyGroup = new XElement(ns + "PropertyGroup");
                    propertyGroup.Add(new XElement("WasmFingerprintAssets", false));
                    propertyGroup.Add(new XElement("DefineConstants", @"$(DefineConstants);REFERENCE_classlibrarywithsatelliteassemblies"));
                    var itemGroup = new XElement(ns + "ItemGroup");
                    itemGroup.Add(new XElement("ProjectReference", new XAttribute("Include", @"..\classlibrarywithsatelliteassemblies\classlibrarywithsatelliteassemblies.csproj")));
                    project.Root.Add(propertyGroup);
                    project.Root.Add(itemGroup);
                }
            });

            var resxfileInProject = Path.Combine(testInstance.TestRoot, "blazorwasm", "Resources.ja.resx.txt");
            File.Move(resxfileInProject, Path.Combine(testInstance.TestRoot, "blazorwasm", "Resource.ja.resx"));

            var buildCommand = CreateBuildCommand(testInstance, "blazorwasm");
            ExecuteCommand(buildCommand, "/bl:build-msbuild.binlog").Should().Pass();

            var publishCommand = CreatePublishCommand(testInstance, "blazorwasm");
            ExecuteCommand(publishCommand, "/p:BuildProjectReferences=false", "/bl:publish-msbuild.binlog").Should().Pass();

            var publishDirectory = publishCommand.GetOutputDirectory(DefaultTfm);
            var blazorPublishDirectory = Path.Combine(publishDirectory.ToString(), "wwwroot");

            publishDirectory.Should().HaveFiles(new[]
            {
                $"wwwroot/_framework/{WasmBootConfigFileName}",
                "wwwroot/_framework/ja/blazorwasm.resources.wasm",
                "wwwroot/_framework/fr/Microsoft.CodeAnalysis.CSharp.resources.wasm"
            });

            var bootJsonData = new FileInfo(Path.Combine(blazorPublishDirectory, "_framework", WasmBootConfigFileName));
            bootJsonData.Should().Contain("\"es-ES\"");
            bootJsonData.Should().Contain("\"ja\"");
            bootJsonData.Should().Contain("\"fr\"");
            bootJsonData.Should().Contain("\"classlibrarywithsatelliteassemblies.resources.wasm\"");
            bootJsonData.Should().Contain("\"blazorwasm.resources.wasm\"");
            bootJsonData.Should().Contain("\"Microsoft.CodeAnalysis.CSharp.resources.wasm\"");

            VerifyBootManifestHashes(testInstance, blazorPublishDirectory);
        }

        [TestMethod]
        [RequiresMSBuildVersion("17.12")]
        public void Publish_HostedApp_WithRidSpecifiedInCLI_Works()
        {
            // Arrange
            var testAppName = "BlazorHostedRID";
            var testInstance = CreateAspNetSdkTestAsset(testAppName)
                .WithProjectChanges((path, project) =>
                {
                    if (path.Contains("blazorwasm"))
                    {
                        var ns = project.Root.Name.Namespace;
                        var itemGroup = new XElement(ns + "PropertyGroup");
                        itemGroup.Add(new XElement("WasmFingerprintAssets", false));
                        project.Root.Add(itemGroup);
                    }
                });

            var publishCommand = CreatePublishCommand(testInstance, "blazorhosted");
            ExecuteCommand(publishCommand, "/p:RuntimeIdentifier=linux-x64").Should().Pass();

            AssertRIDPublishOutput(publishCommand, testInstance, hosted: true);
        }

        [TestMethod]
        [RequiresMSBuildVersion("17.12")]
        public void Publish_HostedApp_WithRidSpecifiedAsArgument_NoSelfContained_Works()
        {
            // Arrange
            var testAppName = "BlazorHostedRID";
            var testInstance = CreateAspNetSdkTestAsset(testAppName);
            testInstance.WithProjectChanges((project, doc) =>
            {
                if (Path.GetFileName(project) == "blazorhosted-rid.csproj")
                {
                    var projectReference = doc.Descendants("ProjectReference").Single();
                    var itemGroup = projectReference.Parent;
                    projectReference.Remove();
                    itemGroup.Add(XElement.Parse("""
    <ProjectReference Include="..\blazorwasm\blazorwasm.csproj">
      <GlobalPropertiesToRemove>SelfContained</GlobalPropertiesToRemove>
    </ProjectReference>
    """));
                }

                if (Path.GetFileName(project) == "blazorwasm.csproj")
                {
                    var ns = doc.Root.Name.Namespace;
                    var propertyGroup = new XElement(ns + "PropertyGroup");
                    propertyGroup.Add(new XElement("WasmFingerprintAssets", false));
                    doc.Root.Add(propertyGroup);
                }
            });
            var publishCommand = new DotnetPublishCommand(Log, Path.Combine(testInstance.TestRoot, "blazorhosted"));
            publishCommand.WithRuntime("linux-x64");
            publishCommand.WithWorkingDirectory(Path.Combine(testInstance.TestRoot, "blazorhosted"));
            var result = ExecuteCommand(publishCommand, "--no-self-contained");
            result.Should().Pass();
            AssertRIDPublishOutput(publishCommand, testInstance, hosted: true, selfContained: false);
        }

        [TestMethod]
        public void Publish_HostedApp_WithRidSpecifiedAsArgument_Works()
        {
            // Arrange
            var testAppName = "BlazorHostedRID";
            var testInstance = CreateAspNetSdkTestAsset(testAppName)
                .WithProjectChanges((path, project) =>
                {
                    if (path.Contains("blazorwasm"))
                    {
                        var ns = project.Root.Name.Namespace;
                        var itemGroup = new XElement(ns + "PropertyGroup");
                        itemGroup.Add(new XElement("WasmFingerprintAssets", false));
                        project.Root.Add(itemGroup);
                    }
                });

            var publishCommand = new DotnetPublishCommand(Log, Path.Combine(testInstance.TestRoot, "blazorhosted"));
            publishCommand.WithRuntime("linux-x64");
            publishCommand.WithWorkingDirectory(Path.Combine(testInstance.TestRoot, "blazorhosted"));
            var result = ExecuteCommand(publishCommand, "--self-contained");

            result.Should().Pass();
            AssertRIDPublishOutput(publishCommand, testInstance, hosted: true);
        }

        [TestMethod]
        [RequiresMSBuildVersion("17.12")]
        public void Publish_HostedApp_WithRid_Works()
        {
            // Arrange
            var testAppName = "BlazorHostedRID";
            var testInstance = CreateAspNetSdkTestAsset(testAppName)
                .WithProjectChanges((path, project) =>
                {
                    if (path.Contains("blazorwasm"))
                    {
                        var ns = project.Root.Name.Namespace;
                        var itemGroup = new XElement(ns + "PropertyGroup");
                        itemGroup.Add(new XElement("WasmFingerprintAssets", false));
                        project.Root.Add(itemGroup);
                    }
                });

            var publishCommand = CreatePublishCommand(testInstance, "blazorhosted");
            ExecuteCommand(publishCommand).Should().Pass();

            AssertRIDPublishOutput(publishCommand, testInstance, hosted: true);
        }

        private void AssertRIDPublishOutput(PublishCommand command, TestAsset testInstance, bool hosted = false)
        {
            var publishDirectory = command.GetOutputDirectory(DefaultTfm, "Debug", "linux-x64");

            // Make sure the main project exists
            publishDirectory.Should().HaveFiles(new[]
            {
                "libhostfxr.so" // Verify that we're doing a self-contained deployment
            });

            publishDirectory.Should().HaveFiles(new[]
            {
                "RazorClassLibrary.dll",
                "blazorwasm.dll",
            });

            publishDirectory.Should().HaveFiles(new[]
            {
                $"wwwroot/_framework/{WasmBootConfigFileName}",
                "wwwroot/_framework/blazor.webassembly.js",
                "wwwroot/_framework/dotnet.native.wasm",
                "wwwroot/_framework/blazorwasm.wasm",
                "wwwroot/_framework/System.Text.Json.wasm"
            });


            publishDirectory.Should().HaveFiles(new[]
            {
                // Verify project references appear as static web assets
                "wwwroot/_framework/RazorClassLibrary.wasm",
                // Also verify project references to the server project appear in the publish output
                "RazorClassLibrary.dll",
            });

            // Verify static assets are in the publish directory
            publishDirectory.Should().HaveFiles(new[]
            {
                "wwwroot/index.html"
            });

            // Verify static web assets from referenced projects are copied.
            publishDirectory.Should().HaveFiles(new[]
            {
                "wwwroot/_content/RazorClassLibrary/wwwroot/exampleJsInterop.js",
                "wwwroot/_content/RazorClassLibrary/styles.css",
            });

            if (!hosted)
            {
                // Verify web.config
                publishDirectory.Should().HaveFiles(new[]
                {
                    "web.config"
                });
            }

            VerifyBootManifestHashes(testInstance, Path.Combine(publishDirectory.ToString(), "wwwroot"));

            // Verify compression works
            publishDirectory.Should().HaveFiles(new[]
            {
                "wwwroot/_framework/dotnet.native.wasm.br",
                "wwwroot/_framework/blazorwasm.wasm.br",
                "wwwroot/_framework/RazorClassLibrary.wasm.br",
                "wwwroot/_framework/System.Text.Json.wasm.br"
            });
            publishDirectory.Should().HaveFiles(new[]
            {
                "wwwroot/_framework/dotnet.native.wasm.gz",
                "wwwroot/_framework/blazorwasm.wasm.gz",
                "wwwroot/_framework/RazorClassLibrary.wasm.gz",
                "wwwroot/_framework/System.Text.Json.wasm.gz"
            });

            VerifyServiceWorkerFiles(testInstance, Path.Combine(publishDirectory.ToString(), "wwwroot"),
                serviceWorkerPath: Path.Combine("serviceworkers", "my-service-worker.js"),
                serviceWorkerContent: "// This is the production service worker",
                assetsManifestPath: "custom-service-worker-assets.js");
        }

        private void AssertRIDPublishOutput(DotnetPublishCommand command, TestAsset testInstance, bool hosted = false, bool selfContained = true)
        {
            var publishDirectory = command.GetOutputDirectory(DefaultTfm, "Release", "linux-x64");

            if (selfContained)
            {
                // Make sure the main project exists
                publishDirectory.Should().HaveFiles(new[]
                {
                    "libhostfxr.so" // Verify that we're doing a self-contained deployment
                });
            }

            publishDirectory.Should().HaveFiles(new[]
            {
                "RazorClassLibrary.dll",
                "blazorwasm.dll",
            });

            publishDirectory.Should().HaveFiles(new[]
            {
                $"wwwroot/_framework/{WasmBootConfigFileName}",
                "wwwroot/_framework/blazor.webassembly.js",
                "wwwroot/_framework/dotnet.native.wasm",
                "wwwroot/_framework/blazorwasm.wasm",
                "wwwroot/_framework/System.Text.Json.wasm"
            });

            publishDirectory.Should().HaveFiles(new[]
            {
                // Verify project references appear as static web assets
                "wwwroot/_framework/RazorClassLibrary.wasm",
                // Also verify project references to the server project appear in the publish output
                "RazorClassLibrary.dll",
            });

            // Verify static assets are in the publish directory
            publishDirectory.Should().HaveFiles(new[]
            {
                "wwwroot/index.html"
            });

            // Verify static web assets from referenced projects are copied.
            publishDirectory.Should().HaveFiles(new[]
            {
                "wwwroot/_content/RazorClassLibrary/wwwroot/exampleJsInterop.js",
                "wwwroot/_content/RazorClassLibrary/styles.css",
            });

            if (!hosted)
            {
                // Verify web.config
                publishDirectory.Should().HaveFiles(new[]
                {
                    "web.config"
                });
            }

            VerifyBootManifestHashes(testInstance, Path.Combine(publishDirectory.ToString(), "wwwroot"));

            // Verify compression works
            publishDirectory.Should().HaveFiles(new[]
            {
                "wwwroot/_framework/dotnet.native.wasm.br",
                "wwwroot/_framework/blazorwasm.wasm.br",
                "wwwroot/_framework/RazorClassLibrary.wasm.br",
                "wwwroot/_framework/System.Text.Json.wasm.br"
            });
            publishDirectory.Should().HaveFiles(new[]
            {
                "wwwroot/_framework/dotnet.native.wasm.gz",
                "wwwroot/_framework/blazorwasm.wasm.gz",
                "wwwroot/_framework/RazorClassLibrary.wasm.gz",
                "wwwroot/_framework/System.Text.Json.wasm.gz"
            });

            VerifyServiceWorkerFiles(testInstance, Path.Combine(publishDirectory.ToString(), "wwwroot"),
                serviceWorkerPath: Path.Combine("serviceworkers", "my-service-worker.js"),
                serviceWorkerContent: "// This is the production service worker",
                assetsManifestPath: "custom-service-worker-assets.js");
        }

        [TestMethod]
        [RequiresMSBuildVersion("17.12")]
        public void Publish_WithInvariantGlobalizationEnabled_DoesNotCopyGlobalizationData()
        {
            // Arrange
            var testAppName = "BlazorWasmMinimal";
            var testInstance = CreateAspNetSdkTestAsset(testAppName);

            testInstance.WithProjectChanges((project) =>
            {
                var ns = project.Root.Name.Namespace;
                var itemGroup = new XElement(ns + "PropertyGroup");
                itemGroup.Add(new XElement("WasmFingerprintAssets", false));
                itemGroup.Add(new XElement("InvariantGlobalization", true));
                project.Root.Add(itemGroup);
            });

            var publishCommand = CreatePublishCommand(testInstance);
            ExecuteCommand(publishCommand).Should().Pass();

            var publishOutputDirectory = publishCommand.GetOutputDirectory(DefaultTfm).ToString();

            var bootJsonPath = Path.Combine(publishOutputDirectory.ToString(), "wwwroot", "_framework", WasmBootConfigFileName);
            var bootJsonData = ReadBootJsonData(bootJsonPath);

            bootJsonData.globalizationMode.Should().Be("invariant");

            bootJsonData.resources.wasmNative.Should().ContainKey("dotnet.native.wasm");
            bootJsonData.resources.icu.Should().BeNull();

            new FileInfo(Path.Combine(publishOutputDirectory, "wwwroot", "_framework", "dotnet.native.wasm")).Should().Exist();
            new FileInfo(Path.Combine(publishOutputDirectory, "wwwroot", "_framework", "icudt.dat")).Should().NotExist();
            new FileInfo(Path.Combine(publishOutputDirectory, "wwwroot", "_framework", "icudt_CJK.dat")).Should().NotExist();
            new FileInfo(Path.Combine(publishOutputDirectory, "wwwroot", "_framework", "icudt_EFIGS.dat")).Should().NotExist();
            new FileInfo(Path.Combine(publishOutputDirectory, "wwwroot", "_framework", "icudt_no_CJK.dat")).Should().NotExist();
        }

        [TestMethod]
        [RequiresMSBuildVersion("17.12")]
        [Ignore("https://github.com/dotnet/sdk/issues/53689")]
        public void Publish_HostingMultipleBlazorWebApps_Works()
        {
            // Regression test for https://github.com/dotnet/aspnetcore/issues/29264
            // Arrange
            var testAppName = "BlazorMultiApp";
            var testInstance = CreateAspNetSdkTestAsset(testAppName)
                .WithProjectChanges((path, project) =>
                {
                    var ns = project.Root.Name.Namespace;
                    var itemGroup = new XElement(ns + "PropertyGroup");
                    itemGroup.Add(new XElement("WasmFingerprintAssets", false));
                    project.Root.Add(itemGroup);
                });

            var publishCommand = CreatePublishCommand(testInstance, "BlazorMultipleApps.Server");
            ExecuteCommand(publishCommand).Should().Pass();

            var publishOutputDirectory = publishCommand.GetOutputDirectory(DefaultTfm).ToString();

            new FileInfo(Path.Combine(publishOutputDirectory, "BlazorMultipleApps.Server.dll")).Should().Exist();
            new FileInfo(Path.Combine(publishOutputDirectory, "BlazorMultipleApps.FirstClient.dll")).Should().Exist();
            new FileInfo(Path.Combine(publishOutputDirectory, "BlazorMultipleApps.SecondClient.dll")).Should().Exist();

            var firstAppPublishDirectory = Path.Combine(publishOutputDirectory, "wwwroot", "FirstApp");

            var firstCss = Path.Combine(firstAppPublishDirectory, "css", "app.css");
            new FileInfo(firstCss).Should().Exist();
            new FileInfo(firstCss).Should().Exist("/* First app.css */");

            var firstBootJsonPath = Path.Combine(firstAppPublishDirectory, "_framework", WasmBootConfigFileName);
            var firstBootJson = ReadBootJsonData(firstBootJsonPath);

            // Do a sanity check that the boot json has files.
            firstBootJson.resources.assembly.Keys.Should().Contain("System.Text.Json.wasm");

            VerifyBootManifestHashes(testInstance, firstAppPublishDirectory);

            // Verify compression works
            new FileInfo(Path.Combine(firstAppPublishDirectory, "_framework", "dotnet.native.wasm.br")).Should().Exist();
            new FileInfo(Path.Combine(firstAppPublishDirectory, "_framework", "BlazorMultipleApps.FirstClient.wasm.br")).Should().Exist();
            new FileInfo(Path.Combine(firstAppPublishDirectory, "_framework", "Newtonsoft.Json.wasm.br")).Should().Exist();

            var secondAppPublishDirectory = Path.Combine(publishOutputDirectory, "wwwroot", "SecondApp");

            var secondCss = Path.Combine(secondAppPublishDirectory, "css", "app.css");
            new FileInfo(secondCss).Should().Exist();
            new FileInfo(secondCss).Should().Exist("/* Second app.css */");

            var secondBootJsonPath = Path.Combine(secondAppPublishDirectory, "_framework", WasmBootConfigFileName);
            var secondBootJson = ReadBootJsonData(secondBootJsonPath);

            VerifyBootManifestHashes(testInstance, secondAppPublishDirectory);

            // Verify compression works
            new FileInfo(Path.Combine(secondAppPublishDirectory, "_framework", "dotnet.native.wasm.br")).Should().Exist();
            new FileInfo(Path.Combine(secondAppPublishDirectory, "_framework", "BlazorMultipleApps.SecondClient.wasm.br")).Should().Exist();
            new FileInfo(Path.Combine(secondAppPublishDirectory, "_framework", "System.Private.CoreLib.wasm.br")).Should().Exist();
            new FileInfo(Path.Combine(secondAppPublishDirectory, "_framework", "Newtonsoft.Json.wasm.br")).Should().NotExist();
        }

        [TestMethod]
        [RequiresMSBuildVersion("17.12")]
        public void Publish_WithTransitiveReference_Works()
        {
            // Regression test for https://github.com/dotnet/aspnetcore/issues/37574.
            var testInstance = CreateAspNetSdkTestAsset("BlazorWasmWithLibrary");

            var buildCommand = CreateBuildCommand(testInstance, "classlibrarywithsatelliteassemblies");
            ExecuteCommand(buildCommand).Should().Pass();
            var referenceAssemblyPath = new FileInfo(Path.Combine(
                buildCommand.GetOutputDirectory(DefaultTfm).ToString(),
                "classlibrarywithsatelliteassemblies.dll"));

            referenceAssemblyPath.Should().Exist();

            testInstance.WithProjectChanges((path, project) =>
            {
                if (path.Contains("razorclasslibrary"))
                {
                    var ns = project.Root.Name.Namespace;
                    // <ItemGroup>
                    //  <Reference Include="classlibrarywithsatelliteassemblies" HintPath="$Path\classlibrarywithsatelliteassemblies.wasm" />
                    // </ItemGroup>
                    var itemGroup = new XElement(ns + "ItemGroup",
                        new XElement(ns + "Reference",
                            new XAttribute("Include", "classlibrarywithsatelliteassemblies"),
                            new XAttribute("HintPath", referenceAssemblyPath)));

                    project.Root.Add(itemGroup);
                }

                if (path.Contains("blazorwasm"))
                {
                    var propertyGroup = new XElement("PropertyGroup");
                    propertyGroup.Add(new XElement("WasmFingerprintAssets", false));
                    project.Root.Add(propertyGroup);
                }
            });

            // Ensure a compile time reference exists between the project and the assembly added as a reference. This is required for
            // the assembly to be resolved by the "app" as part of RAR
            File.WriteAllText(Path.Combine(testInstance.Path, "razorclasslibrary", "TestReference.cs"),
@"
public class TestReference
{
    public void Method() => System.GC.KeepAlive(typeof(classlibrarywithsatelliteassemblies.Class1));
}");

            var publishCommand = CreatePublishCommand(testInstance, "blazorwasm");
            ExecuteCommand(publishCommand).Should().Pass();

            // Assert
            var outputDirectory = publishCommand.GetOutputDirectory(DefaultTfm).ToString();
            var fileInWwwroot = new FileInfo(Path.Combine(outputDirectory, "wwwroot", "_framework", "classlibrarywithsatelliteassemblies.wasm"));
            fileInWwwroot.Should().Exist();
        }

        [TestMethod]
        [RequiresMSBuildVersion("17.12")]
        [DataRow("")]
        [DataRow("/p:BlazorFingerprintBlazorJs=false")]
        public void Publish_BlazorWasmReferencedByAspNetCoreServer(string publishArg)
        {
            var testInstance = CreateAspNetSdkTestAsset("BlazorWasmReferencedByAspNetCoreServer", identifier: string.IsNullOrEmpty(publishArg) ? "HostedWasmFp" : "HostedWasmNoFp");
            var publishCommand = CreatePublishCommand(testInstance, "Server");
            ExecuteCommand(publishCommand, publishArg).Should().Pass();

            AssertHostedBlazorWasmHtmlIsRewritten(publishCommand);
            AssertHostedBlazorWasmCompressedHtmlMatchesRewrittenHtml(publishCommand);
            AssertClientBuildManifestKeepsWasmResourcesAsBuildAssets(testInstance);
        }

        [TestMethod]
        [RequiresMSBuildVersion("17.12")]
        [DataRow("")]
        [DataRow("/p:BlazorFingerprintBlazorJs=false")]
        public void Publish_BlazorWasmReferencedByAspNetCoreServer_NoBuild_RewritesHtml(string publishArg)
        {
            var testInstance = CreateAspNetSdkTestAsset("BlazorWasmReferencedByAspNetCoreServer", identifier: string.IsNullOrEmpty(publishArg) ? "HostedWasmNoBuildFp" : "HostedWasmNoBuildNoFp");

            var buildCommand = CreateBuildCommand(testInstance, "Server");
            ExecuteCommand(buildCommand, publishArg).Should().Pass();

            // Publish with NoBuild must produce the rewritten HTML from the build manifest alone. Delete any
            // publish output first so the assertions can't be satisfied by leftovers from a previous publish.
            var publishCommand = CreatePublishCommand(testInstance, "Server");
            var publishDirectory = publishCommand.GetOutputDirectory(DefaultTfm).ToString();
            if (Directory.Exists(publishDirectory))
            {
                Directory.Delete(publishDirectory, recursive: true);
            }

            ExecuteCommand(publishCommand, publishArg, "/p:NoBuild=true").Should().Pass();

            AssertHostedBlazorWasmHtmlIsRewritten(publishCommand);
            AssertHostedBlazorWasmCompressedHtmlMatchesRewrittenHtml(publishCommand);
        }

        private void AssertHostedBlazorWasmHtmlIsRewritten(PublishCommand publishCommand)
        {
            var publishDirectory = publishCommand.GetOutputDirectory(DefaultTfm).ToString();
            var wwwroot = Path.Combine(publishDirectory, "wwwroot");
            var indexHtmlPath = Path.Combine(wwwroot, "index.html");
            var content = File.ReadAllText(indexHtmlPath);

            content.Should().NotContain("<script type=\"importmap\"></script>");
            content.Should().Contain("<script type=\"importmap\">");
            content.Should().NotContain("#[.{fingerprint}]");

            using var endpointsDocument = JsonDocument.Parse(File.ReadAllText(Path.Combine(publishDirectory, "Server.staticwebassets.endpoints.json")));
            var endpoints = endpointsDocument.RootElement.GetProperty("Endpoints").EnumerateArray().ToArray();

            var blazorJsEndpoint = endpoints
                .Single(endpoint => endpoint.GetProperty("Route").GetString() == "_framework/blazor.webassembly.js" &&
                    endpoint.GetProperty("Selectors").GetArrayLength() == 0);
            var blazorJsPath = blazorJsEndpoint.GetProperty("AssetFile").GetString();

            blazorJsPath.Should().NotBeNull();
            content.Should().Contain($"src=\"{blazorJsPath}\"");
            new FileInfo(Path.Combine(wwwroot, blazorJsPath!)).Should().Exist();

            // The preload placeholder is replaced with concrete preload links for the WebAssembly resources
            // rather than simply being dropped from the document.
            var dotnetJsEndpoint = endpoints
                .Single(endpoint => endpoint.GetProperty("Route").GetString() == "_framework/dotnet.js" &&
                    endpoint.GetProperty("Selectors").GetArrayLength() == 0);
            var dotnetJsPath = dotnetJsEndpoint.GetProperty("AssetFile").GetString();

            content.Should().NotContain("id=\"webassembly\"");
            content.Should().Contain($"<link href=\"{dotnetJsPath}\" rel=\"preload\" as=\"script\"");

            // The import map must actually map the framework assets, not just be non-empty.
            var importMapJson = Regex.Match(content, "<script type=\"importmap\">(?<map>.*?)</script>", RegexOptions.Singleline).Groups["map"].Value;
            using var importMapDocument = JsonDocument.Parse(importMapJson);
            var imports = importMapDocument.RootElement.GetProperty("imports");

            imports.GetProperty("./_framework/dotnet.js").GetString().Should().Be($"./{dotnetJsPath}");
        }

        private void AssertHostedBlazorWasmCompressedHtmlMatchesRewrittenHtml(PublishCommand publishCommand)
        {
            var wwwroot = Path.Combine(publishCommand.GetOutputDirectory(DefaultTfm).ToString(), "wwwroot");
            var expected = File.ReadAllText(Path.Combine(wwwroot, "index.html"));

            // Compression must run against the rewritten HTML, not against the retained placeholder source.
            ReadCompressed(Path.Combine(wwwroot, "index.html.gz"), stream => new GZipStream(stream, CompressionMode.Decompress)).Should().Be(expected);
            ReadCompressed(Path.Combine(wwwroot, "index.html.br"), stream => new BrotliStream(stream, CompressionMode.Decompress)).Should().Be(expected);

            static string ReadCompressed(string path, Func<Stream, Stream> decompress)
            {
                new FileInfo(path).Should().Exist();
                using var decompressed = decompress(File.OpenRead(path));
                using var reader = new StreamReader(decompressed);
                return reader.ReadToEnd();
            }
        }

        private void AssertClientBuildManifestKeepsWasmResourcesAsBuildAssets(TestAsset testInstance)
        {
            // Retagging the HTML placeholder source as a publish asset must not leak that metadata onto unrelated
            // assets. When it did, the WebAssembly resources were duplicated at publish time and GenerateWasmBootJson
            // failed with "An item with the same key has already been added".
            var manifestPath = Path.Combine(testInstance.Path, "Client", "obj", "Debug", DefaultTfm, "staticwebassets.build.json");
            new FileInfo(manifestPath).Should().Exist();

            using var manifest = JsonDocument.Parse(File.ReadAllBytes(manifestPath));
            var assets = manifest.RootElement.GetProperty("Assets").EnumerateArray().ToArray();

            assets.Where(asset => asset.GetProperty("AssetTraitName").GetString() == "WasmResource")
                .Select(asset => asset.GetProperty("AssetKind").GetString())
                .Should().NotBeEmpty()
                .And.OnlyContain(kind => kind == "Build");

            // Only the HTML placeholder source is retagged as a publish asset.
            assets.Where(asset => asset.GetProperty("AssetKind").GetString() == "Publish")
                .Should().OnlyContain(asset => asset.GetProperty("RelativePath").GetString() == "index.html");
        }

        private void VerifyTypeGranularTrimming(string blazorPublishDirectory)
        {
            VerifyAssemblyHasTypes(Path.Combine(blazorPublishDirectory, "_framework", "Microsoft.AspNetCore.Components.wasm"), new[] {
                    "Microsoft.AspNetCore.Components.RouteView",
                    "Microsoft.AspNetCore.Components.RouteData",
                    "Microsoft.AspNetCore.Components.CascadingParameterAttribute"
                });
        }

        private void VerifyAssemblyHasTypes(string assemblyPath, string[] expectedTypes)
        {
            new FileInfo(assemblyPath).Should().Exist();

            // TODO MF: Test moved to runtime
            // using (var file = File.OpenRead(assemblyPath))
            // {
            //     using var peReader = new PEReader(file);
            //     var metadataReader = peReader.GetMetadataReader();
            //     var types = metadataReader.TypeDefinitions.Where(t => !t.IsNil).Select(t =>
            //     {
            //         var type = metadataReader.GetTypeDefinition(t);
            //         return metadataReader.GetString(type.Namespace) + "." + metadataReader.GetString(type.Name);
            //     }).ToArray();
            //     types.Should().Contain(expectedTypes);
            // }
        }

        private static BootJsonData ReadBootJsonData(string path)
        {
            return BootJsonDataLoader.ParseBootData(path);
        }
    }

    internal static class DotNetPublishCommandExtensions
    {
        public static DirectoryInfo GetOutputDirectory(this DotnetPublishCommand command, string targetFramework = "netcoreapp1.1", string configuration = "Debug", string runtimeIdentifier = "")
        {
            targetFramework = targetFramework ?? string.Empty;
            configuration = configuration ?? string.Empty;
            runtimeIdentifier = runtimeIdentifier ?? string.Empty;

            string output = Path.Combine(command.WorkingDirectory, "bin", configuration, targetFramework, runtimeIdentifier);
            var baseDirectory = new DirectoryInfo(output);

            return new DirectoryInfo(Path.Combine(baseDirectory.FullName, "publish"));
        }
    }
}
