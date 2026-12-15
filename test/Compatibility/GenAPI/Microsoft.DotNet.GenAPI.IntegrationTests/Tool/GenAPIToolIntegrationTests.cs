// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using Microsoft.DotNet.Cli.Utils;

namespace Microsoft.DotNet.GenAPI.IntegrationTests.Tool
{
    /// <summary>
    /// End-to-end tests that drive the <c>genapi</c> CLI tool by invoking
    /// <c>dotnet exec Microsoft.DotNet.GenAPI.Tool.dll</c> against a real built assembly and
    /// asserting on the produced reference source, exactly as a customer would.
    /// </summary>
    [TestClass]
    public class GenAPIToolIntegrationTests : SdkTest
    {
        private const string TestAssetName = "GenAPITaskTestProject";

        [TestMethod]
        public void GenAPITool_GeneratesSourceForAssembly()
        {
            (string assembly, string outputDirectory) = BuildAndPrepareOutput(nameof(GenAPITool_GeneratesSourceForAssembly));

            Run("--assembly", assembly, "--output-path", outputDirectory).Should().Pass();

            string generated = Path.Combine(outputDirectory, $"{TestAssetName}.cs");
            File.Exists(generated).Should().BeTrue();
            string contents = File.ReadAllText(generated);
            contents.Should().Contain("public partial class Calculator")
                .And.Contain("Add")
                .And.Contain("Subtract")
                .And.NotContain("InternalMultiply");
        }

        [TestMethod]
        public void GenAPITool_HeaderFile_IsPrependedToOutput()
        {
            (string assembly, string outputDirectory) = BuildAndPrepareOutput(nameof(GenAPITool_HeaderFile_IsPrependedToOutput));

            string headerFile = Path.Combine(outputDirectory, "header.txt");
            string headerLine = "// Custom GenAPI header";
            File.WriteAllText(headerFile, headerLine + Environment.NewLine);

            Run("--assembly", assembly, "--output-path", outputDirectory, "--header-file", headerFile).Should().Pass();

            string generated = Path.Combine(outputDirectory, $"{TestAssetName}.cs");
            File.ReadAllText(generated).Should().StartWith(headerLine);
        }

        [TestMethod]
        public void GenAPITool_RespectInternals_IncludesInternalMembers()
        {
            (string assembly, string outputDirectory) = BuildAndPrepareOutput(nameof(GenAPITool_RespectInternals_IncludesInternalMembers));

            Run("--assembly", assembly, "--output-path", outputDirectory, "--respect-internals").Should().Pass();

            string generated = Path.Combine(outputDirectory, $"{TestAssetName}.cs");
            File.ReadAllText(generated).Should().Contain("InternalMultiply");
        }

        // Regression test: generating a core library (one that defines System.String with a user-defined
        // conversion and an [IndexerName] indexer) used to overflow the stack because the input assembly
        // was also passed as a metadata reference, so every type was declared twice during simplification.
        // The tool runs in a child process so a stack overflow fails this test instead of the test host.
        [TestMethod]
        public void GenAPITool_CoreLibrary_DoesNotOverflowStack()
        {
            const string coreLibrarySource = """
                [assembly: System.Reflection.AssemblyVersion("8.0.0.0")]
                namespace System
                {
                    public class Object { }
                    public abstract class ValueType { }
                    public abstract class Enum : ValueType { }
                    public struct Void { }
                    public struct Boolean { }
                    public struct Char { }
                    public struct Int32 { }
                    public abstract class Attribute { }
                    public enum AttributeTargets { Class = 4, Property = 128, All = 32767 }
                    [AttributeUsage(AttributeTargets.Class)]
                    public sealed class AttributeUsageAttribute : Attribute
                    {
                        public AttributeUsageAttribute(AttributeTargets validOn) { }
                        public bool AllowMultiple { get; set; }
                        public bool Inherited { get; set; }
                    }
                    public sealed class String
                    {
                        [System.Runtime.CompilerServices.IndexerName("Chars")]
                        public char this[int index] => default;
                        public static implicit operator Char(String value) => default;
                    }
                }
                namespace System.Runtime.CompilerServices
                {
                    [AttributeUsage(AttributeTargets.Property)]
                    public sealed class IndexerNameAttribute : Attribute
                    {
                        public IndexerNameAttribute(string indexerName) { }
                    }
                }
                namespace System.Reflection
                {
                    public sealed class AssemblyVersionAttribute : Attribute
                    {
                        public AssemblyVersionAttribute(string version) { }
                    }
                    public sealed class DefaultMemberAttribute : Attribute
                    {
                        public DefaultMemberAttribute(string memberName) { }
                    }
                }
                """;

            string testRoot = TestAssetsManager.CreateTestDirectory().Path;
            string assembly = Path.Combine(testRoot, "System.Runtime.dll");
            CSharpCompilation compilation = CSharpCompilation.Create(
                "System.Runtime",
                [CSharpSyntaxTree.ParseText(coreLibrarySource, cancellationToken: TestContext.CancellationToken)],
                references: [],
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            EmitResult emitResult;
            using (FileStream peStream = File.Create(assembly))
            {
                emitResult = compilation.Emit(peStream,
                    options: new EmitOptions(runtimeMetadataVersion: "v4.0.30319"),
                    cancellationToken: TestContext.CancellationToken);
            }
            emitResult.Success.Should().BeTrue(string.Join(Environment.NewLine, emitResult.Diagnostics));

            string outputDirectory = Path.Combine(testRoot, "ref");
            Directory.CreateDirectory(outputDirectory);

            Run("--assembly", assembly, "--output-path", outputDirectory).Should().Pass();

            File.ReadAllText(Path.Combine(outputDirectory, "System.Runtime.cs"))
                .Should().Contain("IndexerName(\"Chars\")")
                .And.Contain("public static implicit operator char(string value)");
        }

        private CommandResult Run(params string[] args)
        {
            var allArgs = new List<string> { "exec", ToolPaths.GenAPIToolDll };
            allArgs.AddRange(args);
            return new DotnetCommand(Log, allArgs.ToArray()).Execute();
        }

        /// <summary>
        /// Builds a copy of the test asset and returns the assembly path together with a fresh,
        /// per-test output directory for the generated reference source.
        /// </summary>
        private (string assembly, string outputDirectory) BuildAndPrepareOutput(string identifier)
        {
            TestAsset asset = TestAssetsManager
                .CopyTestAsset(TestAssetName, identifier: identifier)
                .WithSource();

            new BuildCommand(asset).Execute().Should().Pass();

            string assembly = Path.Combine(asset.TestRoot, "bin", "Debug",
                ToolsetInfo.CurrentTargetFramework, $"{TestAssetName}.dll");
            string outputDirectory = Path.Combine(asset.TestRoot, "ref");
            Directory.CreateDirectory(outputDirectory);
            return (assembly, outputDirectory);
        }
    }
}
