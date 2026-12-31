// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#nullable disable

using Microsoft.NET.TestFramework;
using Microsoft.NET.TestFramework.Assertions;
using Microsoft.NET.TestFramework.Commands;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.NET.Sdk.StaticWebAssets.Tests;

[TestClass]
public class CompressionToolTest : SdkTest
{
    [TestMethod]
    [DataRow("brotli")]
    [DataRow("zstd")]
    public void FailedCompression_ReturnsError_AndDeletesOutput(string format)
    {
        var directory = TestAssetsManager.CreateTestDirectory(identifier: format).Path;
        var source = Path.Combine(directory, "missing.js");
        var output = Path.Combine(directory, "missing.js.compressed");
        File.WriteAllText(output, "stale");

        var toolsDirectory = Path.Combine(SdkTestContext.Current.ToolsetUnderTest.SdksPath, "Microsoft.NET.Sdk.StaticWebAssets", "tools");
        var tool = Directory.GetFiles(toolsDirectory, "Microsoft.NET.Sdk.StaticWebAssets.Tool.dll", SearchOption.AllDirectories)
            .Should().ContainSingle().Which;

        var result = new DotnetCommand(Log, tool, format, "-s", source, "-o", output).Execute();

        result.Should().Fail().And.HaveStdErrContaining($"Error compressing '{source}'");
        new FileInfo(output).Should().NotExist();
    }
}
