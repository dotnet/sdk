// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Security;
using Microsoft.DotNet.Cli.Telemetry;

namespace Microsoft.DotNet.Tests.TelemetryTests;

[TestClass]
public class DeviceIdGetterTests
{
    [TestMethod]
    public void ItReturnsEmptyWithoutReplacingTheIdWhenTheCachedIdCannotBeRead()
    {
        // An unreadable ID is not a missing one: other tools share it, so it must not be overwritten.
        bool cached = false;

        string deviceId = DeviceIdGetter.GetDeviceId(
            () => throw new SecurityException("Requested registry access is not allowed."),
            _ => cached = true);

        deviceId.Should().BeEmpty();
        cached.Should().BeFalse();
    }

    [TestMethod]
    public void ItReturnsTheCachedId()
    {
        DeviceIdGetter.GetDeviceId(() => "cached-id", _ => throw new InvalidOperationException()).Should().Be("cached-id");
    }

    [TestMethod]
    public void ItGeneratesAndCachesAnIdWhenNoneIsCached()
    {
        string? cachedId = null;

        string deviceId = DeviceIdGetter.GetDeviceId(() => null!, id => cachedId = id);

        Guid.TryParse(deviceId, out _).Should().BeTrue();
        cachedId.Should().Be(deviceId);
    }

    [TestMethod]
    public void ItReturnsEmptyWhenTheNewIdCannotBeCached()
    {
        DeviceIdGetter.GetDeviceId(() => null!, _ => throw new UnauthorizedAccessException()).Should().BeEmpty();
    }
}
