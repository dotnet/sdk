// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.NET.TestFramework;
using ManifestReaderTests;

namespace Microsoft.NET.Sdk.WorkloadManifestReader.Tests
{
    [TestClass]
    public class WorkloadResolverTests : SdkTest
    {
        private const string fakeRootPath = "fakeRootPath";

        [TestMethod]
        public void GetExtendedWorkloads_SampleDeduplicatedClosureExpected()
        {
            var manifestPath = Path.Combine(TestAssetsManager.GetAndValidateTestProjectDirectory("SampleManifest"), "Sample.json");
            var workloadResolver = WorkloadResolver.CreateForTests(new FakeManifestProvider(manifestPath), fakeRootPath);

            var resultWorkloads = workloadResolver.GetExtendedWorkloads(new List<WorkloadId>()
            {
                new WorkloadId("xamarin-android-build-x86"),
                new WorkloadId("xamarin-empty-mock"),
                new WorkloadId("xamarin-android"),
            }).ToList();

            List<WorkloadResolver.WorkloadInfo> expected = new()
            {
                new(new WorkloadId("xamarin-android-build-x86"), null),
                new(new WorkloadId("xamarin-android-build"), "Build and run Android apps"),
                new(new WorkloadId("xamarin-empty-mock"), "Empty mock workload for testing"),
                new(new WorkloadId("xamarin-android"), "Create, build and run Android apps"),
                new(new WorkloadId("xamarin-android-build-armv7a"), null),
            };

            resultWorkloads.Should().Equal(expected,
                (w1, w2) => w1.Id.Equals(w2.Id) && string.Equals(w1.Description, w2.Description),
                "WorkloadResolver should return expected workload infos based on manifest");
        }

        [TestMethod]
        public void GetExtendedWorkloads_EmptyInputYieldsEmptyOutput()
        {
            var manifestPath = Path.Combine(TestAssetsManager.GetAndValidateTestProjectDirectory("SampleManifest"), "Sample.json");
            var workloadResolver = WorkloadResolver.CreateForTests(new FakeManifestProvider(manifestPath), fakeRootPath);

            var resultWorkloads = workloadResolver.GetExtendedWorkloads(Enumerable.Empty<WorkloadId>()).ToList();

            resultWorkloads.Should().BeEmpty();
        }

        [TestMethod]
        public void GetExtendedWorkloads_ThrowsOnUnknownWorkload()
        {
            var manifestPath = Path.Combine(TestAssetsManager.GetAndValidateTestProjectDirectory("SampleManifest"), "Sample.json");
            var workloadResolver = WorkloadResolver.CreateForTests(new FakeManifestProvider(manifestPath), fakeRootPath);

            Exception exc = Assert.ThrowsExactly<WorkloadManifestCompositionException>(() =>
                workloadResolver.GetExtendedWorkloads(new List<WorkloadId>() { new WorkloadId("BAH"), }).ToList());

            exc.Message.Should().StartWith("Could not find workload 'BAH'");
        }

        [TestMethod]
        public void BuiltSdkManifests_ComposeAndDropNet11MobileMonoWhileKeepingNet11WasmMono()
        {
            var dotnetRoot = SdkTestContext.Current.ToolsetUnderTest.DotNetRoot;
            var sdkVersion = SdkTestContext.Current.ToolsetUnderTest.SdkVersion;
            var manifestProvider = new SdkDirectoryWorkloadManifestProvider(dotnetRoot, sdkVersion, userProfileDir: null, globalJsonPath: null);
            var resolver = WorkloadResolver.Create(manifestProvider, dotnetRoot, sdkVersion, userProfileDir: null);

            // Verify all bundled 11.0 manifests and built-in manifests compose cleanly without missing extends.
            WorkloadId[] topLevelWorkloads =
            [
                new("maui"),
                new("android"),
                new("ios"),
                new("maccatalyst"),
                new("macos"),
                new("tvos"),
                new("wasm-tools"),
                new("wasm-tools-net11"),
                new("wasm-experimental-net11"),
                new("wasi-experimental-net11"),
                new("mobile-librarybuilder-net11"),
            ];
            resolver.GetExtendedWorkloads(topLevelWorkloads).Should().NotBeEmpty();

            // Mobile net11 workloads use CoreCLR runtime packs and shared MonoTargets.Sdk, with no Mono runtime or Mono AOT packs.
            string[] net11MobileWorkloads =
            [
                "microsoft-net-runtime-android-net11",
                "microsoft-net-runtime-android-aot-net11",
                "microsoft-net-runtime-ios-net11",
                "microsoft-net-runtime-maccatalyst-net11",
                "microsoft-net-runtime-macos-net11",
                "microsoft-net-runtime-tvos-net11",
                "mobile-librarybuilder-net11",
            ];

            foreach (var workload in net11MobileWorkloads)
            {
                var packs = resolver.GetPacksInWorkload(new WorkloadId(workload)).Select(p => p.ToString()).ToList();
                packs.Should().Contain("Microsoft.NET.Runtime.MonoTargets.Sdk.net11");
                packs.Should().NotContain("Microsoft.NET.Runtime.MonoAOTCompiler.Task.net11");
                packs.Should().NotContain(p => p.Contains(".Runtime.Mono.", StringComparison.OrdinalIgnoreCase));
                packs.Should().NotContain(p => p.Contains(".AOT.Cross.", StringComparison.OrdinalIgnoreCase));
            }

            resolver.GetPacksInWorkload(new WorkloadId("microsoft-net-runtime-android-net11"))
                .Select(p => p.ToString())
                .Should()
                .Contain(["Microsoft.NETCore.App.Runtime.net11.android-arm", "Microsoft.NETCore.App.Runtime.net11.android-arm64", "Microsoft.NETCore.App.Runtime.net11.android-x64"])
                .And
                .NotContain(p => p.EndsWith("android-x86", StringComparison.OrdinalIgnoreCase));

            resolver.GetPacksInWorkload(new WorkloadId("microsoft-net-runtime-ios-net11"))
                .Select(p => p.ToString())
                .Should()
                .Contain(["Microsoft.NETCore.App.Runtime.net11.ios-arm64", "Microsoft.NETCore.App.Runtime.net11.iossimulator-arm64", "Microsoft.NETCore.App.Runtime.net11.iossimulator-x64"]);

            // WebAssembly and WASI net11 workloads retain Mono runtime packs and Mono AOT compiler packs.
            resolver.GetPacksInWorkload(new WorkloadId("wasm-tools-net11"))
                .Select(p => p.ToString())
                .Should()
                .Contain([
                    "Microsoft.NET.Runtime.MonoAOTCompiler.Task.net11",
                    "Microsoft.NETCore.App.Runtime.Mono.net11.browser-wasm",
                    "Microsoft.NETCore.App.Runtime.net11.browser-wasm",
                    "Microsoft.NETCore.App.Runtime.AOT.Cross.net11.browser-wasm",
                ]);

            resolver.GetPacksInWorkload(new WorkloadId("wasm-experimental-net11"))
                .Select(p => p.ToString())
                .Should()
                .Contain("Microsoft.NETCore.App.Runtime.Mono.multithread.net11.browser-wasm");

            resolver.GetPacksInWorkload(new WorkloadId("wasi-experimental-net11"))
                .Select(p => p.ToString())
                .Should()
                .Contain([
                    "Microsoft.NET.Runtime.MonoAOTCompiler.Task.net11",
                    "Microsoft.NETCore.App.Runtime.Mono.net11.wasi-wasm",
                    "Microsoft.NETCore.App.Runtime.AOT.Cross.net11.wasi-wasm",
                ]);
        }
    }
}
