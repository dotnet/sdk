// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.Deployment.DotNet.Releases;
using Microsoft.Dotnet.Installation;
using Microsoft.Dotnet.Installation.Internal;
using Microsoft.DotNet.Tools.Bootstrapper.Commands.Shared;
using Microsoft.DotNet.Tools.Dotnetup.Tests.Utilities;
using Spectre.Console;

namespace Microsoft.DotNet.Tools.Dotnetup.Tests;

[TestClass]
[DoNotParallelize]
public class InstallSummaryTests
{
    private const string RootPath = @"D:\sdk\.dotnet";
    private static readonly DotnetInstallRoot s_root = new(RootPath, InstallArchitecture.x64);

    [TestMethod]
    public void InstallingLine_ListsEachResolvedVersionInRequestOrder()
    {
        var requests = new[]
        {
            Request(InstallComponent.Runtime, "6.0.36"),
            Request(InstallComponent.Runtime, "10.0.8"),
            Request(InstallComponent.SDK, "10.0.100"),
        };

        CaptureLines(() => InstallSummaryDisplay.DisplayInstallingLine(requests, RootPath)).Should().ContainSingle()
            .Which.Should().Contain(
                $"{InstallComponent.Runtime.GetDisplayName()} 6.0.36, {InstallComponent.Runtime.GetDisplayName()} 10.0.8, {InstallComponent.SDK.GetDisplayName()} 10.0.100")
            .And.Contain(RootPath);
    }

    [TestMethod]
    public void Summary_UsesRequestOrderAlignmentAndOutcomes()
    {
        var requests = new[]
        {
            Request(InstallComponent.Runtime, "6.0.36"),
            Request(InstallComponent.Runtime, "8.0.27"),
            Request(InstallComponent.Runtime, "9.0.16"),
            Request(InstallComponent.Runtime, "10.0.8"),
        };

        // Results arrive in completion order, not request order.
        var batch = new InstallBatchResult(
            [
                Result(requests[3], downloadedBytes: 31_200_000),
                Result(requests[1], alreadyInstalled: true),
                Result(requests[0], downloadedBytes: 28_300_000, repaired: true),
            ],
            [new InstallFailure(requests[2], new DotnetInstallException(DotnetInstallErrorCode.DownloadFailed, "Download failed."))]);

        string runtime = InstallComponent.Runtime.GetDisplayName();
        CaptureLines(() => InstallSummaryDisplay.DisplaySummaryInRequestOrder(requests, batch, RootPath)).Should().Equal(
            $"  {runtime} 6.0.36  installed (27.0 MB, repaired)",
            $"  {runtime} 8.0.27  already installed, skipped",
            $"  {runtime} 9.0.16  failed: Download failed.",
            $"  {runtime} 10.0.8  installed (29.8 MB)",
            $"Installed at {RootPath}.");
    }

    [TestMethod]
    public void Summary_OmitsInstalledAtWhenEverythingFailed()
    {
        var request = Request(InstallComponent.SDK, "10.0.100");
        var batch = new InstallBatchResult([], [new InstallFailure(request, new DotnetInstallException(DotnetInstallErrorCode.DownloadFailed, "boom"))]);

        CaptureLines(() => InstallSummaryDisplay.DisplaySummaryInRequestOrder([request], batch, RootPath)).Should().Equal(
            $"  {InstallComponent.SDK.GetDisplayName()} 10.0.100  failed: boom");
    }

    [TestMethod]
    public void Summary_MatchesExistingBuildOfAnotherVersionToItsRequest()
    {
        var request = Request(InstallComponent.SDK, "11.0.100");
        var batch = new InstallBatchResult([Result(request, alreadyInstalled: true, installedVersion: "11.0.100-rtm.26510.101")], []);

        CaptureLines(() => InstallSummaryDisplay.DisplaySummaryInRequestOrder([request], batch, RootPath)).Should().Equal(
            $"  {InstallComponent.SDK.GetDisplayName()} 11.0.100  already installed as 11.0.100-rtm.26510.101, skipped",
            $"Installed at {RootPath}.");
    }

    [TestMethod]
    public void Summary_DoesNotGiveFailedRequestTheSuccessOfAnotherRequestForTheSameVersion()
    {
        var failedRequest = Request(InstallComponent.SDK, "10.0.100");
        var succeededRequest = Request(InstallComponent.SDK, "10.0.100");
        var batch = new InstallBatchResult(
            [Result(succeededRequest, downloadedBytes: 31_200_000)],
            [new InstallFailure(failedRequest, new DotnetInstallException(DotnetInstallErrorCode.DownloadFailed, "boom"))]);

        string sdk = InstallComponent.SDK.GetDisplayName();
        CaptureLines(() => InstallSummaryDisplay.DisplaySummaryInRequestOrder([failedRequest, succeededRequest], batch, RootPath)).Should().Equal(
            $"  {sdk} 10.0.100  failed: boom",
            $"  {sdk} 10.0.100  installed (29.8 MB)",
            $"Installed at {RootPath}.");
    }

    [TestMethod]
    public void Summary_AttributesOutcomesToOriginatingRequestsWhenVersionsMatch()
    {
        var firstRequest = Request(InstallComponent.SDK, "10.0.100");
        var secondRequest = Request(InstallComponent.SDK, "10.0.100");

        // The second request installs first; the first then finds it already installed.
        var batch = new InstallBatchResult(
            [Result(secondRequest, downloadedBytes: 31_200_000), Result(firstRequest, alreadyInstalled: true)],
            []);

        string sdk = InstallComponent.SDK.GetDisplayName();
        CaptureLines(() => InstallSummaryDisplay.DisplaySummaryInRequestOrder([firstRequest, secondRequest], batch, RootPath)).Should().Equal(
            $"  {sdk} 10.0.100  already installed, skipped",
            $"  {sdk} 10.0.100  installed (29.8 MB)",
            $"Installed at {RootPath}.");
    }

    private static ResolvedInstallRequest Request(InstallComponent component, string version) =>
        new(new DotnetInstallRequest(s_root, new UpdateChannel(version), component, new InstallRequestOptions()), new ReleaseVersion(version));

    private static InstallResult Result(ResolvedInstallRequest request, bool alreadyInstalled = false, long? downloadedBytes = null, bool repaired = false, string? installedVersion = null) =>
        new(new DotnetInstall(s_root, installedVersion is null ? request.ResolvedVersion : new ReleaseVersion(installedVersion), request.Request.Component), alreadyInstalled, repaired, downloadedBytes, request);

    private static string[] CaptureLines(Action action)
    {
        IAnsiConsole previousConsole = AnsiConsole.Console;
        using var output = new StringWriter();
        try
        {
            AnsiConsole.Console = AdminModeTestEnvironment.CreateConsole(output);
            AnsiConsole.Profile.Width = int.MaxValue;
            action();
        }
        finally
        {
            AnsiConsole.Console = previousConsole;
        }

        return output.ToString().Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries);
    }
}
