// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#nullable disable

using Microsoft.AspNetCore.StaticWebAssets.Tasks;
using Microsoft.Build.Framework;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;

namespace Microsoft.NET.Sdk.StaticWebAssets.Tests;

[TestClass]
public class ZstandardCompressTest
{
    [TestMethod]
    [DataRow("Optimal")]
    [DataRow("23")]
    [DataRow("-131073")]
    public void InvalidCompressionLevel_LogsError(string compressionLevel)
    {
        var errorMessages = new List<string>();
        var buildEngine = new Mock<IBuildEngine>();
        buildEngine.Setup(e => e.LogErrorEvent(It.IsAny<BuildErrorEventArgs>()))
            .Callback<BuildErrorEventArgs>(args => errorMessages.Add(args.Message));

        var task = new ZstandardCompress
        {
            BuildEngine = buildEngine.Object,
            FilesToCompress = [],
            CompressionLevel = compressionLevel,
            ToolAssembly = "Microsoft.NET.Sdk.StaticWebAssets.Tool.dll",
        };

        var result = task.Execute();

        result.Should().BeFalse();
        errorMessages.Should().ContainSingle()
            .Which.Should().Be($"The Zstandard compression level '{compressionLevel}' is not valid. Use an integer from -131072 to 22.");
    }
}
