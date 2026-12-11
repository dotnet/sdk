// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;
using Microsoft.NET.Build.Containers.Tasks;
using Moq;

namespace Microsoft.NET.Build.Containers.UnitTests;

[TestClass]
public class SerializeContainerItemsTests
{
    [TestMethod]
    public void RoundTripsArbitraryAnnotationValues()
    {
        ITaskItem[] annotations =
        [
            Create("first:semicolon", "Manifest,Index", "true", "semi;colon:percent% apostrophe' backtick` dollar$ at@ parentheses()"),
            Create("second%20", "Index", "", "https://example.com/My%20Project"),
        ];
        var encoder = new SerializeContainerItems
        {
            Items = annotations,
            MetadataNames = ["Value", "Scope", "SdkGenerated"],
            BuildEngine = new Mock<IBuildEngine>().Object,
        };
        Assert.IsTrue(encoder.Execute());

        var decoder = new SerializeContainerItems
        {
            Deserialize = true,
            SerializedItems = encoder.SerializedItems,
            MetadataNames = encoder.MetadataNames,
            BuildEngine = new Mock<IBuildEngine>().Object,
        };
        Assert.IsTrue(decoder.Execute());
        Assert.HasCount(2, decoder.Items);
        for (int i = 0; i < annotations.Length; i++)
        {
            Assert.AreEqual(annotations[i].ItemSpec, decoder.Items[i].ItemSpec);
            Assert.AreEqual(annotations[i].GetMetadata("Scope"), decoder.Items[i].GetMetadata("Scope"));
            Assert.AreEqual(annotations[i].GetMetadata("Value"), decoder.Items[i].GetMetadata("Value"));
            Assert.AreEqual(annotations[i].GetMetadata("SdkGenerated"), decoder.Items[i].GetMetadata("SdkGenerated"));
        }
    }

    private static TaskItem Create(string identity, string scope, string sdkGenerated, string value)
    {
        TaskItem item = new(identity.Replace("%", "%25", StringComparison.Ordinal), treatAsFilePath: false);
        ((ITaskItem2)item).SetMetadataValueLiteral("Scope", scope);
        ((ITaskItem2)item).SetMetadataValueLiteral("Value", value);
        item.SetMetadata("SdkGenerated", sdkGenerated);
        return item;
    }
}
