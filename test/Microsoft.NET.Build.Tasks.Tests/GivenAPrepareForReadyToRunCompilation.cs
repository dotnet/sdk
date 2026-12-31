// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;

namespace Microsoft.NET.Build.Tasks.UnitTests
{
    [TestClass]
    public class GivenAPrepareForReadyToRunCompilation
    {
        [TestMethod]
        public void It_uses_wasm_paths_for_separately_compiled_images()
        {
            string outputPath = Path.Combine("obj", "r2r");
            TaskItem assembly = CreateAssemblyItem("sub/Library.dll");
            PrepareForReadyToRunCompilation task = CreateTask(outputPath, "wasm", composite: false, assembly);

            task.Execute().Should().BeTrue();

            task.ReadyToRunCompileList.Should().ContainSingle()
                .Which.GetMetadata(MetadataKeys.OutputR2RImage).Should().Be(Path.Combine(outputPath, "sub/Library.wasm"));

            ITaskItem fileToPublish = task.ReadyToRunFilesToPublish.Should().ContainSingle().Which;
            fileToPublish.ItemSpec.Should().Be(Path.Combine(outputPath, "sub/Library.wasm"));
            fileToPublish.GetMetadata(MetadataKeys.RelativePath).Should().Be("sub/Library.wasm");
            fileToPublish.GetMetadata(MetadataKeys.RequiresNativeLink).Should().BeEmpty();
        }

        [TestMethod]
        public void It_preserves_macho_native_link_metadata_for_separately_compiled_images()
        {
            string outputPath = Path.Combine("obj", "r2r");
            TaskItem assembly = CreateAssemblyItem("sub/Library.dll");
            PrepareForReadyToRunCompilation task = CreateTask(outputPath, "macho", composite: false, assembly);

            task.Execute().Should().BeTrue();

            string compilerOutput = Path.Combine(outputPath, "sub/Library.o");
            task.ReadyToRunCompileList.Should().ContainSingle()
                .Which.GetMetadata(MetadataKeys.OutputR2RImage).Should().Be(compilerOutput);

            ITaskItem fileToPublish = task.ReadyToRunFilesToPublish.Should().ContainSingle().Which;
            fileToPublish.ItemSpec.Should().Be(Path.Combine(outputPath, "sub/Library.dylib"));
            fileToPublish.GetMetadata(MetadataKeys.RelativePath).Should().Be("sub/Library.dylib");
            fileToPublish.GetMetadata(MetadataKeys.RequiresNativeLink).Should().Be("true");
            fileToPublish.GetMetadata(MetadataKeys.NativeLinkerInputPath).Should().Be(compilerOutput);
        }

        [TestMethod]
        public void It_does_not_apply_macho_link_metadata_to_composite_component_images()
        {
            string outputPath = Path.Combine("obj", "r2r");
            TaskItem component = CreateAssemblyItem("sub/Component.dll");
            PrepareForReadyToRunCompilation task = CreateTask(outputPath, "macho", composite: true, component);

            task.Execute().Should().BeTrue();

            ITaskItem componentFileToPublish = task.ReadyToRunFilesToPublish
                .Single(item => item.GetMetadata(MetadataKeys.RelativePath) == "sub/Component.dll");
            componentFileToPublish.ItemSpec.Should().Be(Path.Combine(outputPath, "Component.dll"));
            componentFileToPublish.GetMetadata(MetadataKeys.RequiresNativeLink).Should().BeEmpty();
            componentFileToPublish.GetMetadata(MetadataKeys.NativeLinkerInputPath).Should().BeEmpty();
            task.ReadyToRunCompileList.Should().ContainSingle()
                .Which.GetMetadata(MetadataKeys.AdditionalOutputs).Should().Be(Path.Combine(outputPath, "Component.dll"));

            task.ReadyToRunCompositeBuildInput.Should().ContainSingle()
                .Which.GetMetadata(MetadataKeys.RelativePath).Should().Be("sub/Component.dll");
        }

        [TestMethod]
        [DataRow("browser")]
        [DataRow("wasi")]
        public void It_uses_wasm_paths_for_the_composite_owner_and_component_stubs(string targetOS)
        {
            string outputPath = Path.Combine("obj", "r2r");
            TaskItem component = CreateAssemblyItem("sub/Component.dll");
            PrepareForReadyToRunCompilation task = CreateTask(outputPath, "wasm", composite: true, component);
            task.Crossgen2Tool.SetMetadata(MetadataKeys.TargetOS, targetOS);
            string ownerRelativePath = Path.ChangeExtension(Path.GetFileName(task.MainAssembly.ItemSpec), ".r2r.wasm");

            task.Execute().Should().BeTrue();

            ITaskItem compositeEntry = task.ReadyToRunCompileList.Should().ContainSingle().Which;
            compositeEntry.GetMetadata(MetadataKeys.OutputR2RImage).Should().Be(Path.Combine(outputPath, ownerRelativePath));
            compositeEntry.GetMetadata(MetadataKeys.AdditionalOutputs).Should().Be(Path.Combine(outputPath, "Component.wasm"));

            ITaskItem owner = task.ReadyToRunFilesToPublish
                .Single(item => item.GetMetadata(MetadataKeys.RelativePath) == ownerRelativePath);
            owner.ItemSpec.Should().Be(Path.Combine(outputPath, ownerRelativePath));
            owner.GetMetadata(MetadataKeys.RequiresNativeLink).Should().BeEmpty();
            owner.GetMetadata(MetadataKeys.NativeLinkerInputPath).Should().BeEmpty();

            ITaskItem componentFileToPublish = task.ReadyToRunFilesToPublish
                .Single(item => item.GetMetadata(MetadataKeys.RelativePath) == "sub/Component.wasm");
            componentFileToPublish.ItemSpec.Should().Be(Path.Combine(outputPath, "Component.wasm"));
            componentFileToPublish.GetMetadata(MetadataKeys.RequiresNativeLink).Should().BeEmpty();
            componentFileToPublish.GetMetadata(MetadataKeys.NativeLinkerInputPath).Should().BeEmpty();
            task.ReadyToRunCompositeBuildInput.Should().ContainSingle()
                .Which.GetMetadata(MetadataKeys.RelativePath).Should().Be("sub/Component.dll");
        }

        [TestMethod]
        [DataRow(true, true, true)]
        [DataRow(true, true, false)]
        [DataRow(true, false, true)]
        [DataRow(false, true, true)]
        public void It_tracks_auxiliary_outputs_only_for_enabled_composite_compilations(bool composite, bool auxiliaryModules, bool emitSymbols)
        {
            string outputPath = Path.Combine("obj", "r2r");
            TaskItem component = CreateAssemblyItem("Component.dll");
            PrepareForReadyToRunCompilation task = CreateTask(outputPath, "wasm", composite, component);
            task.AuxiliaryModules = auxiliaryModules;
            task.EmitSymbols = emitSymbols;
            task.Crossgen2Tool.SetMetadata(MetadataKeys.PerfmapFormatVersion, "1");
            string ownerBaseName = Path.GetFileNameWithoutExtension(task.MainAssembly.ItemSpec) + ".r2r";

            task.Execute().Should().BeTrue();

            ITaskItem compilation = task.ReadyToRunCompileList.Should().ContainSingle().Which;
            compilation.GetMetadata(MetadataKeys.AuxiliaryModulesEnabled).Should().Be(composite && auxiliaryModules ? "true" : "");
            compilation.GetMetadata(MetadataKeys.OutputAuxiliaryR2RImage).Should().Be(composite && auxiliaryModules
                ? Path.Combine(outputPath, ownerBaseName + ".1.wasm") : "");
            compilation.GetMetadata(MetadataKeys.OutputAuxiliaryPerfMap).Should().Be(composite && auxiliaryModules && emitSymbols
                ? Path.Combine(outputPath, ownerBaseName + ".1.ni.r2rmap") : "");
            if (composite)
            {
                compilation.GetMetadata(MetadataKeys.AdditionalOutputs).Should().Be(Path.Combine(outputPath, "Component.wasm"));
            }
        }

        [TestMethod]
        [DataRow(1, false)]
        [DataRow(1, true)]
        [DataRow(2, false)]
        public void It_uses_the_compilers_legacy_composite_perfmap_names(int componentCount, bool unrooted)
        {
            string outputPath = Path.Combine("obj", "r2r");
            TaskItem[] components = Enumerable.Range(0, componentCount)
                .Select(index => CreateAssemblyItem($"Component{index}.dll")).ToArray();
            PrepareForReadyToRunCompilation task = CreateTask(outputPath, "wasm", composite: true, components);
            task.AuxiliaryModules = true;
            task.EmitSymbols = true;
            if (unrooted)
            {
                task.PublishReadyToRunCompositeRoots = ["NotAnInput.dll"];
            }
            string ownerBaseName = Path.GetFileNameWithoutExtension(task.MainAssembly.ItemSpec) + ".r2r";
            string perfmapSuffix = componentCount == 1
                ? ".ni.{" + typeof(GivenAPrepareForReadyToRunCompilation).Module.ModuleVersionId + "}.map"
                : ".ni.{composite}.map";

            task.Execute().Should().BeTrue();

            ITaskItem compilation = task.ReadyToRunCompileList.Should().ContainSingle().Which;
            compilation.GetMetadata(MetadataKeys.OutputPDBImage).Should().Be(Path.Combine(outputPath, ownerBaseName + perfmapSuffix));
            compilation.GetMetadata(MetadataKeys.OutputAuxiliaryPerfMap).Should().Be(Path.Combine(outputPath, ownerBaseName + ".1" + perfmapSuffix));
            if (unrooted)
            {
                task.ReadyToRunCompositeBuildInput.Should().BeEmpty();
                task.ReadyToRunCompositeUnrootedBuildInput.Should().ContainSingle();
            }
        }

        [TestMethod]
        [DataRow(true, true)]
        [DataRow(true, false)]
        [DataRow(false, true)]
        public void It_passes_the_auxiliary_switch_only_for_enabled_composite_compilations(bool composite, bool auxiliaryModules)
        {
            TaskItem assembly = CreateAssemblyItem("Component.dll");
            PrepareForReadyToRunCompilation prepare = CreateTask(Path.Combine("obj", "r2r"), "wasm", composite, assembly);
            prepare.AuxiliaryModules = auxiliaryModules;
            prepare.Execute().Should().BeTrue();
            TaskItem crossgen2Tool = new(assembly.ItemSpec);
            crossgen2Tool.SetMetadata(MetadataKeys.TargetOS, "browser");
            crossgen2Tool.SetMetadata(MetadataKeys.TargetArch, "wasm");
            TestRunReadyToRunCompiler compiler = new()
            {
                BuildEngine = new MockBuildEngine(),
                CompilationEntry = prepare.ReadyToRunCompileList.Single(),
                Crossgen2Tool = crossgen2Tool,
                UseCrossgen2 = true,
                Crossgen2ContainerFormat = "wasm",
                ImplementationAssemblyReferences = [],
                ReadyToRunCompositeBuildInput = prepare.ReadyToRunCompositeBuildInput,
                ReadyToRunCompositeUnrootedBuildInput = prepare.ReadyToRunCompositeUnrootedBuildInput,
            };

            compiler.Validate().Should().BeTrue();
            string[] arguments = compiler.ResponseFile().Split([Environment.NewLine], StringSplitOptions.RemoveEmptyEntries);

            arguments.Contains("--composite").Should().Be(composite);
            arguments.Contains("--auxiliary-modules").Should().Be(composite && auxiliaryModules);
        }

        private sealed class TestRunReadyToRunCompiler : RunReadyToRunCompiler
        {
            public bool Validate() => ValidateParameters();
            public string ResponseFile() => GenerateResponseFileCommands();
        }

        private static PrepareForReadyToRunCompilation CreateTask(string outputPath, string containerFormat, bool composite, params ITaskItem[] assemblies)
        {
            TaskItem crossgen2Tool = new("crossgen2");
            crossgen2Tool.SetMetadata(MetadataKeys.IsVersion5, "false");
            crossgen2Tool.SetMetadata(MetadataKeys.TargetOS, "osx");

            return new PrepareForReadyToRunCompilation
            {
                BuildEngine = new MockBuildEngine(),
                MainAssembly = CreateAssemblyItem("App.dll"),
                Assemblies = assemblies,
                OutputPath = outputPath,
                IncludeSymbolsInSingleFile = false,
                ReadyToRunUseCrossgen2 = true,
                Crossgen2Tool = crossgen2Tool,
                Crossgen2ContainerFormat = containerFormat,
                Crossgen2Composite = composite,
            };
        }

        private static TaskItem CreateAssemblyItem(string relativePath)
        {
            TaskItem item = new(typeof(GivenAPrepareForReadyToRunCompilation).Assembly.Location);
            item.SetMetadata(MetadataKeys.RelativePath, relativePath);
            return item;
        }
    }
}
