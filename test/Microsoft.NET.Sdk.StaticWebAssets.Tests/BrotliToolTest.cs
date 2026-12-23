// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Buffers;
using System.Globalization;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using Microsoft.NET.TestFramework.Assertions;
using Microsoft.NET.TestFramework.Commands;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.NET.Sdk.StaticWebAssets.Tests;

[TestClass]
public sealed class BrotliToolTest : SdkTest
{
    private const int MiB = 1024 * 1024;
    private const int LimitedHeapSize = 24 * MiB;
    private const string ParallelCompressionSwitch = "System.IO.Compression.Brotli.EnableParallelCompression";

    [TestMethod]
    [DataRow(null)]
    [DataRow(false)]
    [DataRow(true)]
    public void RoundTripsSmallAndLargeFiles(bool? enabled)
    {
        string directory = TestAssetsManager.CreateTestDirectory(identifier: enabled?.ToString() ?? "unset").Path;
        string small = CreateInput(directory, "small", 1024);
        string large = CreateInput(directory, "large", 32 * MiB);
        File.WriteAllText(large + ".br", "existing output");

        // Off and unset must still stream a file too large to buffer in this heap.
        CreateCommand(directory, enabled, [small, large], heapLimit: enabled is true ? null : LimitedHeapSize)
            .Execute().Should().Pass().And.NotHaveStdOut().And.NotHaveStdErr();

        AssertRoundTrip(small);
        AssertRoundTrip(large);
    }

    [TestMethod]
    [ArchitectureCondition(Architecture.X64, Architecture.Arm64)]
    [DataRow(32 * MiB, 1, true)]
    [DataRow(128 * MiB + 1, 1, true)]
    [DataRow(32 * MiB, 2, false)]
    public void BatchBufferAllocationFailureFallsBackOnlyForSingleEligibleFile(int length, int fileCount, bool expectAllocationFallback)
    {
        string directory = TestAssetsManager.CreateTestDirectory(identifier: $"{length}-{fileCount}").Path;
        string first = CreateInput(directory, "first", length);
        string[] sources = fileCount == 1 ? [first] : [first, CreateInput(directory, "second", length + 1)];

        // The heap permits ordinary streaming but not a full 32 MiB batch buffer.
        var result = CreateCommand(directory, true, sources, heapLimit: LimitedHeapSize, processorCount: 8)
            .Execute().Should().Pass().And.NotHaveStdErr();
        if (expectAllocationFallback)
        {
            result.And.HaveStdOutContaining($"Using streaming Brotli compression for '{first}' because the batch buffer could not be allocated.");
        }
        else
        {
            result.And.NotHaveStdOut();
        }

        foreach (string source in sources)
        {
            AssertRoundTrip(source);
        }
    }

    [TestMethod]
    [ArchitectureCondition(Architecture.X64, Architecture.Arm64)]
    [DataRow(8 * MiB, false, 1, 0)]
    [DataRow(8 * MiB, true, 2, 0)]
    [DataRow(8 * MiB - 1, true, 1, 0)]
    [DataRow(8 * MiB, true, 1, 1)]
    [DataRow(8 * MiB + 1, true, 1, 1)]
    public void OutputFailureExitsNonzeroOnlyForBatchedFile(int length, bool enabled, int fileCount, int expectedExitCode)
    {
        string directory = TestAssetsManager.CreateTestDirectory(identifier: $"{length}-{enabled}-{fileCount}").Path;
        string first = CreateInput(directory, "first", length);
        string[] sources = fileCount == 1 ? [first] : [first, CreateInput(directory, "second", length + 1)];
        string output = first + ".br";

        // A nonempty directory blocks publication without depending on OS-specific file locking.
        Directory.CreateDirectory(output);
        string sentinel = Path.Combine(output, "keep");
        File.WriteAllText(sentinel, "existing output");
        var command = CreateCommand(directory, enabled, sources, heapLimit: null, processorCount: 8);
        string[] expectedEntries = Directory.GetFileSystemEntries(directory);

        command.Execute().Should().ExitWith(expectedExitCode)
            .And.HaveStdErrContaining($"Error compressing '{first}' into '{output}'")
            .And.HaveStdErrMatching(@"System\.(IO\.IOException|UnauthorizedAccessException):")
            .And.NotHaveStdOut();

        if (fileCount == 2)
        {
            AssertRoundTrip(sources[1]);
            expectedEntries = [.. expectedEntries, sources[1] + ".br"];
        }

        Assert.AreEqual("existing output", File.ReadAllText(sentinel));
        Directory.GetFileSystemEntries(directory).Should().BeEquivalentTo(expectedEntries);
    }

    [TestMethod]
    [ArchitectureCondition(Architecture.X64, Architecture.Arm64)]
    [DataRow(64 * MiB)]
    [DataRow(128 * MiB + 123)]
    public void SingleLargeFileRoundTripsAcrossBatches(int length)
    {
        string directory = TestAssetsManager.CreateTestDirectory(identifier: length.ToString(CultureInfo.InvariantCulture)).Path;
        string source = CreateInput(directory, "large", length);
        File.WriteAllText(source + ".br", "existing output");

        CreateCommand(directory, true, [source], heapLimit: null)
            .Execute().Should().Pass().And.NotHaveStdOut().And.NotHaveStdErr();

        AssertRoundTrip(source);
    }

    private DotnetCommand CreateCommand(string directory, bool? enabled, string[] sources, int? heapLimit, int processorCount = 2)
    {
        string tool = Path.Combine(SdkTestContext.Current.ToolsetUnderTest.SdksPath,
            "Microsoft.NET.Sdk.StaticWebAssets", "tools", ToolsetInfo.SdkTargetFramework,
            "Microsoft.NET.Sdk.StaticWebAssets.Tool.dll");
        var config = JsonNode.Parse(File.ReadAllText(Path.ChangeExtension(tool, ".runtimeconfig.json")))!;
        var options = config["runtimeOptions"]!.AsObject();
        var properties = (options["configProperties"] ??= new JsonObject()).AsObject();
        if (enabled is bool value)
        {
            properties[ParallelCompressionSwitch] = value;
        }
        else
        {
            properties.Remove(ParallelCompressionSwitch);
        }

        if (heapLimit is int limit)
        {
            properties["System.GC.HeapHardLimit"] = limit;
        }

        string configPath = Path.Combine(directory, "tool.runtimeconfig.json");
        File.WriteAllText(configPath, config.ToJsonString());

        List<string> args = ["exec", "--runtimeconfig", configPath, tool, "brotli"];
        foreach (string source in sources)
        {
            args.AddRange(["-s", source, "-o", source + ".br"]);
        }

        var command = new DotnetCommand(Log, [.. args]) { WorkingDirectory = directory };
        command.WithEnvironmentVariable("DOTNET_PROCESSOR_COUNT", processorCount.ToString(CultureInfo.InvariantCulture));
        return command;
    }

    private static string CreateInput(string directory, string name, int length)
    {
        string path = Path.Combine(directory, name + ".dat");
        using var file = File.Create(path);
        file.WriteByte(0x12);
        file.SetLength(length);
        file.Position = length - 1;
        file.WriteByte(0x34);
        return path;
    }

    private static void AssertRoundTrip(string source)
    {
        using FileStream original = File.OpenRead(source);
        ReadOnlySpan<byte> compressed = File.ReadAllBytes(source + ".br");
        byte[] decoded = new byte[64 * 1024];
        byte[] expected = new byte[decoded.Length];
        using var decoder = new BrotliDecoder();
        OperationStatus status;
        do
        {
            status = decoder.Decompress(compressed, decoded, out int consumed, out int written);
            compressed = compressed[consumed..];
            original.ReadExactly(expected.AsSpan(0, written));
            Assert.IsTrue(expected.AsSpan(0, written).SequenceEqual(decoded.AsSpan(0, written)), source);
        }
        while (status == OperationStatus.DestinationTooSmall);

        Assert.AreEqual(OperationStatus.Done, status, "The encoder must finish the Brotli stream.");
        Assert.IsTrue(compressed.IsEmpty, "The output should not contain trailing bytes.");
        Assert.AreEqual(original.Length, original.Position, $"'{source}' should round-trip");
    }
}
