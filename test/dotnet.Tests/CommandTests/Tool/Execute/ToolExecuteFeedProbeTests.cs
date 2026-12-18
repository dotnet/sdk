// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Sockets;
using Microsoft.DotNet.Cli.Commands.Tool.Execute;
using Microsoft.DotNet.Cli.NuGetPackageDownloader;
using Microsoft.DotNet.Cli.ToolPackage;
using Microsoft.DotNet.Cli.Utils;
using NuGet.Configuration;
using NuGet.Versioning;

namespace Microsoft.DotNet.Tests.Commands.Tool
{
    [TestClass]
    public class ToolExecuteFeedProbeTests
    {
        public TestContext TestContext { get; set; } = null!;

        private static readonly NuGetVersion s_cachedVersion = NuGetVersion.Parse("1.0.0");
        private static readonly NuGetVersion s_feedVersion = NuGetVersion.Parse("2.0.0");
        private static readonly PackageSource s_feedSource = new("https://example.invalid/v3/index.json");

        [TestMethod]
        public async Task WhenAFeedIsReachableItWaitsForTheQueryBeyondTheTimeout()
        {
            var downloader = new FakeToolPackageDownloader(async cancellationToken =>
            {
                await Task.Delay(TimeSpan.FromMilliseconds(500), cancellationToken);
                return (s_feedVersion, s_feedSource);
            });
            var reporter = new BufferedReporter();

            var (version, source) = await ProbeAsync(downloader, _ => Task.CompletedTask, feedTimeoutMilliseconds: 50, reporter, TestContext.CancellationToken);

            version.Should().Be(s_feedVersion);
            source.Should().Be(s_feedSource);
            reporter.Lines.Should().BeEmpty();
        }

        [TestMethod]
        public async Task WhenNoFeedIsReachableItFallsBackToTheCachedVersionAndReportsIt()
        {
            var downloader = new FakeToolPackageDownloader(async cancellationToken =>
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
                return (s_feedVersion, s_feedSource);
            });
            var reporter = new BufferedReporter();

            var (version, source) = await ProbeAsync(
                downloader,
                cancellationToken => Task.Delay(Timeout.Infinite, cancellationToken),
                feedTimeoutMilliseconds: 50,
                reporter,
                TestContext.CancellationToken);

            version.Should().Be(s_cachedVersion);
            source.Should().BeNull();
            downloader.QueryCancellationToken.IsCancellationRequested.Should().BeTrue();
            reporter.Lines.Should().ContainSingle()
                .Which.Should().Contain(ToolExecuteCommand.FeedTimeoutEnvironmentVariableName)
                .And.Contain(s_cachedVersion.ToNormalizedString());
        }

        [TestMethod]
        public async Task WhenTheQueryCompletesBeforeAnyConnectionIsDetectedItUsesTheQueryResult()
        {
            var downloader = new FakeToolPackageDownloader(_ => Task.FromResult((s_feedVersion, s_feedSource)));
            var reporter = new BufferedReporter();

            var (version, _) = await ProbeAsync(
                downloader,
                cancellationToken => Task.Delay(Timeout.Infinite, cancellationToken),
                feedTimeoutMilliseconds: 50,
                reporter,
                TestContext.CancellationToken);

            version.Should().Be(s_feedVersion);
            reporter.Lines.Should().BeEmpty();
        }

        [TestMethod]
        public async Task WhenTheFeedQueryFailsItFallsBackToTheCachedVersion()
        {
            var downloader = new FakeToolPackageDownloader(_ => Task.FromException<(NuGetVersion, PackageSource)>(new HttpRequestException("unreachable")));
            var reporter = new BufferedReporter();

            var (version, source) = await ProbeAsync(downloader, _ => Task.CompletedTask, feedTimeoutMilliseconds: 50, reporter, TestContext.CancellationToken);

            version.Should().Be(s_cachedVersion);
            source.Should().BeNull();
        }

        [TestMethod]
        public async Task WhenTheCommandIsCanceledItDoesNotFallBack()
        {
            var downloader = new FakeToolPackageDownloader(async cancellationToken =>
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
                return (s_feedVersion, s_feedSource);
            });
            using var cancellationTokenSource = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));

            Func<Task> probe = () => ProbeAsync(
                downloader,
                cancellationToken => Task.Delay(Timeout.Infinite, cancellationToken),
                feedTimeoutMilliseconds: 60_000,
                new BufferedReporter(),
                cancellationTokenSource.Token);

            await probe.Should().ThrowAsync<OperationCanceledException>();
        }

        [TestMethod]
        public async Task ConnectivityProbeCompletesWhenALocalSourceExists()
        {
            string existingSource = Path.GetTempPath();
            string missingSource = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));

            Task probe = FeedConnectivityProbe.WaitForAnyConnectionAsync(
                [new PackageSource(missingSource), new PackageSource(existingSource)],
                TestContext.CancellationToken);

            (await Task.WhenAny(probe, Task.Delay(TimeSpan.FromSeconds(30), TestContext.CancellationToken))).Should().Be(probe);
            probe.IsCompletedSuccessfully.Should().BeTrue();
        }

        [TestMethod]
        public async Task ConnectivityProbeWaitsUntilCanceledWhenNoSourceIsReachable()
        {
            string missingSource = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            using var cancellationTokenSource = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

            Func<Task> probe = () => FeedConnectivityProbe.WaitForAnyConnectionAsync(
                [new PackageSource(missingSource)],
                cancellationTokenSource.Token);

            await probe.Should().ThrowAsync<OperationCanceledException>();
        }

        [TestMethod]
        public async Task ConnectivityProbeCompletesWhenHttpServerWithholdsResponseHeaders()
        {
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();

            var accepted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var releaseServer = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var serverCancellationTokenSource = CancellationTokenSource.CreateLinkedTokenSource(TestContext.CancellationToken);
            Task serverTask = Task.Run(async () =>
            {
                using TcpClient client = await listener.AcceptTcpClientAsync(serverCancellationTokenSource.Token);
                accepted.TrySetResult();
                await releaseServer.Task.WaitAsync(serverCancellationTokenSource.Token);
            }, TestContext.CancellationToken);

            var endpoint = (IPEndPoint)listener.LocalEndpoint;
            using var cancellationTokenSource = CancellationTokenSource.CreateLinkedTokenSource(TestContext.CancellationToken);
            Task probe = FeedConnectivityProbe.WaitForAnyConnectionAsync(
                [new PackageSource($"http://127.0.0.1:{endpoint.Port}/v3/index.json")],
                cancellationTokenSource.Token);

            try
            {
                await accepted.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.CancellationToken);
                await probe.WaitAsync(TimeSpan.FromSeconds(30), TestContext.CancellationToken);

                probe.IsCompletedSuccessfully.Should().BeTrue();
                releaseServer.Task.IsCompleted.Should().BeFalse();
            }
            finally
            {
                releaseServer.TrySetResult();
                cancellationTokenSource.Cancel();
                try
                {
                    await probe;
                }
                catch (OperationCanceledException) when (cancellationTokenSource.IsCancellationRequested)
                {
                }
                serverCancellationTokenSource.Cancel();
                try
                {
                    await serverTask;
                }
                catch (OperationCanceledException) when (serverCancellationTokenSource.IsCancellationRequested)
                {
                }
            }
        }

        [TestMethod]
        public async Task ConnectivityProbeCanBeCanceledWhenHttpConnectionFails()
        {
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var endpoint = (IPEndPoint)listener.LocalEndpoint;
            listener.Stop();

            using var cancellationTokenSource = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
            Func<Task> probe = () => FeedConnectivityProbe.WaitForAnyConnectionAsync(
                [new PackageSource($"http://127.0.0.1:{endpoint.Port}/v3/index.json")],
                cancellationTokenSource.Token);

            await probe.Should().ThrowAsync<OperationCanceledException>();
        }

        private static Task<(NuGetVersion? version, PackageSource? source)> ProbeAsync(
            FakeToolPackageDownloader downloader,
            Func<CancellationToken, Task> waitForFeedConnectionAsync,
            int feedTimeoutMilliseconds,
            IReporter reporter,
            CancellationToken cancellationToken = default)
            => ToolExecuteCommand.ProbeFeedsForBestVersionAsync(
                downloader,
                waitForFeedConnectionAsync,
                new PackageLocation(),
                new PackageId("test.tool"),
                VersionRange.Parse("*"),
                s_cachedVersion,
                VerbosityOptions.normal,
                new RestoreActionConfig(),
                feedTimeoutMilliseconds,
                reporter,
                cancellationToken);

        private sealed class FakeToolPackageDownloader(
            Func<CancellationToken, Task<(NuGetVersion version, PackageSource source)>> getNuGetVersionAsync) : IToolPackageDownloader
        {
            public CancellationToken QueryCancellationToken { get; private set; }

            public Task<(NuGetVersion version, PackageSource source)> GetNuGetVersionAsync(
                PackageLocation packageLocation,
                PackageId packageId,
                VerbosityOptions verbosity,
                VersionRange? versionRange = null,
                RestoreActionConfig? restoreActionConfig = null,
                CancellationToken cancellationToken = default)
            {
                QueryCancellationToken = cancellationToken;
                return getNuGetVersionAsync(cancellationToken);
            }

            public IToolPackage InstallPackage(PackageLocation packageLocation, PackageId packageId, CancellationToken cancellationToken, VerbosityOptions verbosity, VersionRange? versionRange = null, string? targetFramework = null, bool isGlobalTool = false, bool isGlobalToolRollForward = false, bool verifySignatures = true, RestoreActionConfig? restoreActionConfig = null)
                => throw new NotSupportedException();

            public bool TryGetBestDownloadedTool(PackageId packageId, VersionRange versionRange, string? targetFramework, VerbosityOptions verbosity, [NotNullWhen(true)] out IToolPackage? toolPackage)
                => throw new NotSupportedException();

            public bool TryGetDownloadedTool(PackageId packageId, NuGetVersion packageVersion, string? targetFramework, VerbosityOptions verbosity, [NotNullWhen(true)] out IToolPackage? toolPackage)
                => throw new NotSupportedException();
        }
    }
}
