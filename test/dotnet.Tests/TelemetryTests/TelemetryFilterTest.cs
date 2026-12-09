// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.DotNet.Cli.Telemetry;
using Microsoft.DotNet.Cli.Utils;
using Microsoft.DotNet.Utilities;

namespace Microsoft.DotNet.Tests.TelemetryTests;

[TestClass]
public class TelemetryFilterTests : SdkTest
{
    [TestMethod]
    public void InstallerReportRetainsNormalizedHashing()
    {
        var filter = new TelemetryFilter(Sha256Hasher.HashWithNormalizedCasing);
        TelemetryEntryFormat entry = filter.Filter(new InstallerSuccessReport("dotnet-sdk.exe")).Single();
        entry.EventName.Should().Be("install/reportsuccess");
        entry.Properties!["exeName"].Should().Be(Sha256Hasher.Hash("DOTNET-SDK.EXE"));
    }

    [TestMethod]
    public void UnexpectedExceptionOmitsMessagesIncludingInnerMessages()
    {
        var filter = new TelemetryFilter(Sha256Hasher.HashWithNormalizedCasing);
        var exception = new AggregateException("secret outer message", new ArgumentException("secret inner message"));
        TelemetryEntryFormat entry = filter.Filter(exception).Single();
        entry.EventName.Should().Be("mainCatchException/exception");
        entry.Properties!["exceptionType"].Should().Be("System.AggregateException");
        entry.Properties["detail"].Should().Contain("System.ArgumentException").And.NotContain("secret");
    }
}
