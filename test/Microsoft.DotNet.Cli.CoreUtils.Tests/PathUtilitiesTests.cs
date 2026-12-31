// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Microsoft.DotNet.Cli.CoreUtils.Tests;

[TestClass]
public class PathUtilitiesTests
{
    [TestMethod]
    public void TryGetCurrentDirectoryReturnsTheCurrentDirectory()
    {
        PathUtilities.TryGetCurrentDirectory().Should().Be(Directory.GetCurrentDirectory());
    }

    [TestMethod]
    [DataRow(typeof(FileNotFoundException))]
    [DataRow(typeof(DirectoryNotFoundException))]
    [DataRow(typeof(UnauthorizedAccessException))]
    public void TryGetCurrentDirectoryReturnsNullWhenItIsUnavailable(Type exceptionType)
    {
        PathUtilities.TryGetCurrentDirectory(() => throw (Exception)Activator.CreateInstance(exceptionType)!)
            .Should().BeNull();
    }
}
