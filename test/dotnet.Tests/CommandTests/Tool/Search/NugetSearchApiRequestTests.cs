// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.DotNet.Cli.Commands.Tool.Search;
using Microsoft.DotNet.Cli.NugetSearch;
using Moq;
using NuGet.Common;
using NuGet.Configuration;
using NuGet.Packaging.Core;
using NuGet.Protocol.Core.Types;
using NuGet.Versioning;

namespace dotnet.Tests.ToolSearchTests;

[TestClass]
public class NugetSearchApiRequestTests
{
    private static readonly PackageSource Source = new("https://example.test/v3/index.json");

    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task GetResultUsesPackageSearchResourceAndMapsTypedMetadata(bool includeVersions)
    {
        var packageMetadata = new Mock<IPackageSearchMetadata>(MockBehavior.Strict);
        packageMetadata.SetupGet(metadata => metadata.Identity)
            .Returns(new PackageIdentity("sample.tool", NuGetVersion.Parse("2.0.0")));
        packageMetadata.SetupGet(metadata => metadata.Description).Returns("description");
        packageMetadata.SetupGet(metadata => metadata.Summary).Returns("summary");
        packageMetadata.SetupGet(metadata => metadata.Tags).Returns("tag1 tag2");
        packageMetadata.SetupGet(metadata => metadata.Authors).Returns("Author One, Author Two");
        packageMetadata.SetupGet(metadata => metadata.DownloadCount).Returns(12L);
        packageMetadata.SetupGet(metadata => metadata.PrefixReserved).Returns(true);
        if (includeVersions)
        {
            packageMetadata.Setup(metadata => metadata.GetVersionsAsync()).ReturnsAsync(
                [
                    new VersionInfo(NuGetVersion.Parse("2.0.0"), 10),
                    new VersionInfo(NuGetVersion.Parse("1.0.0"), 2),
                ]);
        }

        var resource = new CapturingPackageSearchResource([packageMetadata.Object]);
        var request = new NugetToolSearchApiRequest(
            (source, _) =>
            {
                source.Should().BeSameAs(Source);
                return Task.FromResult<PackageSearchResource?>(resource);
            });
        var parameter = new NugetSearchApiParameter("sample", skip: 3, take: 4, prerelease: true, includeVersions);

        IReadOnlyCollection<SearchResultPackage> result = await request.GetResult(parameter, Source, CancellationToken.None);

        resource.SearchTerm.Should().Be("sample");
        resource.Filter.Should().NotBeNull();
        resource.Filter!.IncludePrerelease.Should().BeTrue();
        resource.Filter.PackageType.Should().Be(PackageType.DotnetTool.Name);
        resource.Skip.Should().Be(3);
        resource.Take.Should().Be(4);

        SearchResultPackage package = result.Should().ContainSingle().Subject;
        package.Id.ToString().Should().Be("sample.tool");
        package.LatestVersion.Should().Be("2.0.0");
        package.Description.Should().Be("description");
        package.Summary.Should().Be("summary");
        package.Tags.Should().Equal("tag1", "tag2");
        package.Authors.Should().Equal("Author One", "Author Two");
        package.TotalDownloads.Should().Be(12);
        package.Verified.Should().BeTrue();
        package.Versions.Select(version => (version.Version, version.Downloads))
            .Should().Equal(includeVersions ? [("2.0.0", 10L), ("1.0.0", 2L)] : []);
    }

    [TestMethod]
    public async Task GetResultReportsSourceWithoutPackageSearchResource()
    {
        var request = new NugetToolSearchApiRequest(
            (_, _) => Task.FromResult<PackageSearchResource?>(null));

        Func<Task> act = () => request.GetResult(new NugetSearchApiParameter("sample"), Source, CancellationToken.None);

        (await act.Should().ThrowAsync<NugetSearchApiRequestException>())
            .WithMessage($"*{Source.Source}*{nameof(PackageSearchResource)}*");
    }

    [TestMethod]
    public async Task GetResultTranslatesPackageSearchResourceFailures()
    {
        var resource = new CapturingPackageSearchResource(
            new HttpRequestException("the source did not respond"));
        var request = new NugetToolSearchApiRequest(
            (_, _) => Task.FromResult<PackageSearchResource?>(resource));

        Func<Task> act = () => request.GetResult(new NugetSearchApiParameter("sample"), Source, CancellationToken.None);

        await act.Should().ThrowAsync<NugetSearchApiRequestException>()
            .WithMessage("the source did not respond");
    }

    [TestMethod]
    public async Task GetResultTranslatesUnsupportedPackageTypeFiltering()
    {
        var resource = new CapturingPackageSearchResource(
            new NotSupportedException("package type filtering is not supported"));
        var request = new NugetToolSearchApiRequest(
            (_, _) => Task.FromResult<PackageSearchResource?>(resource));

        Func<Task> act = () => request.GetResult(new NugetSearchApiParameter("sample"), Source, CancellationToken.None);

        await act.Should().ThrowAsync<NugetSearchApiRequestException>()
            .WithMessage("package type filtering is not supported");
    }

    [TestMethod]
    public async Task GetResultRejectsSourcesWithoutPackageTypeFiltering()
    {
        var request = new NugetToolSearchApiRequest(
            (_, _) => Task.FromResult<PackageSearchResource?>(new UnsupportedPackageTypeFilteringResource()));

        Func<Task> act = () => request.GetResult(new NugetSearchApiParameter("sample"), Source, CancellationToken.None);

        await act.Should().ThrowAsync<NugetSearchApiRequestException>()
            .WithMessage($"*{Source.Source}*package type*");
    }

    [TestMethod]
    public async Task GetResultPropagatesCallerCancellation()
    {
        TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var request = new NugetToolSearchApiRequest(
            async (_, cancellationToken) =>
            {
                started.SetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                return null;
            });
        using CancellationTokenSource cancellation = new();

        Task action = request.GetResult(new NugetSearchApiParameter("sample"), Source, cancellation.Token);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.CancellationToken);
        cancellation.Cancel();

        await FluentActions.Awaiting(() => action).Should().ThrowAsync<OperationCanceledException>();
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task GetResultReportsDiscoveryAndSearchTimeoutsAsRetriable(bool duringSearch)
    {
        TimeSpan timeout = TimeSpan.FromSeconds(3);
        var timeProvider = new ManualTimeProvider();
        TaskCompletionSource phaseStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var resource = new CapturingPackageSearchResource([])
        {
            BeforeSearch = token =>
            {
                phaseStarted.SetResult();
                return Task.Delay(Timeout.InfiniteTimeSpan, token);
            },
        };
        var request = new NugetToolSearchApiRequest(
            async (_, token) =>
            {
                if (!duringSearch)
                {
                    phaseStarted.SetResult();
                    await Task.Delay(Timeout.InfiniteTimeSpan, token);
                }

                return resource;
            },
            timeout,
            timeProvider);

        Task action = request.GetResult(new NugetSearchApiParameter("sample"), Source, TestContext.CancellationToken);
        await phaseStarted.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.CancellationToken);
        timeProvider.Advance(timeout);

        (await FluentActions.Awaiting(() => action.WaitAsync(TimeSpan.FromSeconds(30), TestContext.CancellationToken))
            .Should().ThrowAsync<NugetSearchApiRequestException>())
            .WithMessage($"*Retry*{Source.Source}*");
    }

    [TestMethod]
    public async Task GetResultStartsQueryTimeoutAfterEndpointDiscovery()
    {
        TimeSpan timeout = TimeSpan.FromSeconds(3);
        TimeSpan phaseDuration = TimeSpan.FromSeconds(2);
        var timeProvider = new ManualTimeProvider();
        TaskCompletionSource discoveryStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource discoveryCompleted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource searchStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource searchCompleted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var resource = new CapturingPackageSearchResource([])
        {
            BeforeSearch = async token =>
            {
                searchStarted.SetResult();
                await searchCompleted.Task.WaitAsync(token);
            },
        };
        var request = new NugetToolSearchApiRequest(
            async (_, token) =>
            {
                discoveryStarted.SetResult();
                await discoveryCompleted.Task.WaitAsync(token);
                return resource;
            },
            timeout,
            timeProvider);

        Task<IReadOnlyCollection<SearchResultPackage>> action =
            request.GetResult(new NugetSearchApiParameter("sample"), Source, TestContext.CancellationToken);

        await discoveryStarted.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.CancellationToken);
        timeProvider.Advance(phaseDuration);
        discoveryCompleted.SetResult();

        // The combined phase duration exceeds the timeout, so this fails if both phases share one budget.
        await searchStarted.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.CancellationToken);
        timeProvider.Advance(phaseDuration);
        searchCompleted.SetResult();

        IReadOnlyCollection<SearchResultPackage> result =
            await action.WaitAsync(TimeSpan.FromSeconds(30), TestContext.CancellationToken);
        result.Should().BeEmpty();
    }

    [TestMethod]
    public async Task GetResultDoesNotReportUnrelatedCancellationAsTimeout()
    {
        var request = new NugetToolSearchApiRequest(
            (_, _) => Task.FromException<PackageSearchResource?>(new OperationCanceledException()));

        Func<Task> action = () => request.GetResult(new NugetSearchApiParameter("sample"), Source, TestContext.CancellationToken);

        await Assert.ThrowsExactlyAsync<OperationCanceledException>(action);
    }

    [TestMethod]
    public async Task GetResultCancelsVersionDiscovery()
    {
        TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<IEnumerable<VersionInfo>> versions = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var packageMetadata = new Mock<IPackageSearchMetadata>(MockBehavior.Strict);
        packageMetadata.Setup(metadata => metadata.GetVersionsAsync()).Returns(() =>
        {
            started.SetResult();
            return versions.Task;
        });
        var resource = new CapturingPackageSearchResource([packageMetadata.Object]);
        var request = new NugetToolSearchApiRequest((_, _) => Task.FromResult<PackageSearchResource?>(resource));
        using CancellationTokenSource cancellation = new();

        Task action = request.GetResult(new NugetSearchApiParameter("sample", includeVersions: true), Source, cancellation.Token);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.CancellationToken);
        cancellation.Cancel();

        await FluentActions.Awaiting(() => action).Should().ThrowAsync<OperationCanceledException>();
        versions.SetResult([]);
    }

    [TestMethod]
    public async Task GetResultEscapesSearchTermForV3Request()
    {
        await using var server = new TestV3SearchServer();
        var source = new PackageSource(server.ServiceIndexUri.AbsoluteUri)
        {
            AllowInsecureConnections = true,
        };
        var request = new NugetToolSearchApiRequest();

        await request.GetResult(
            new NugetSearchApiParameter("C# + &", skip: 3, take: 4, prerelease: true),
            source,
            TestContext.CancellationToken);

        server.SearchRawUrl.Should().Contain("q=C%23%20%2B%20%26");
        server.SearchRawUrl.Should().Contain("&skip=3&take=4&prerelease=true");
        server.SearchRawUrl.Should().Contain("&packageType=DotnetTool");
    }

    private sealed class CapturingPackageSearchResource : PackageSearchResource
    {
        private readonly IEnumerable<IPackageSearchMetadata>? _results;
        private readonly Exception? _exception;

        public CapturingPackageSearchResource(IEnumerable<IPackageSearchMetadata> results)
        {
            _results = results;
        }

        public CapturingPackageSearchResource(Exception exception)
        {
            _exception = exception;
        }

        public string? SearchTerm { get; private set; }

        public SearchFilter? Filter { get; private set; }

        public int Skip { get; private set; }

        public int Take { get; private set; }

        public Func<CancellationToken, Task>? BeforeSearch { get; init; }

        public override bool SupportsPackageTypeFiltering => true;

        public override async Task<IEnumerable<IPackageSearchMetadata>> SearchAsync(
            string searchTerm,
            SearchFilter filters,
            int skip,
            int take,
            ILogger log,
            CancellationToken cancellationToken)
        {
            SearchTerm = searchTerm;
            Filter = filters;
            Skip = skip;
            Take = take;

            if (BeforeSearch is not null)
            {
                await BeforeSearch(cancellationToken);
            }

            if (_exception is not null)
            {
                throw _exception;
            }

            return _results!;
        }
    }

    private sealed class UnsupportedPackageTypeFilteringResource : PackageSearchResource
    {
        public override bool SupportsPackageTypeFiltering => false;

        public override Task<IEnumerable<IPackageSearchMetadata>> SearchAsync(
            string searchTerm,
            SearchFilter filters,
            int skip,
            int take,
            ILogger log,
            CancellationToken cancellationToken)
            => throw new InvalidOperationException("Search should not be called.");
    }

    private sealed class ManualTimeProvider : TimeProvider
    {
        private readonly object _gate = new();
        private readonly List<ManualTimer> _timers = [];
        private TimeSpan _now;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new ManualTimer(this, callback, state);
            lock (_gate)
            {
                _timers.Add(timer);
            }

            timer.Change(dueTime, period);
            return timer;
        }

        public void Advance(TimeSpan delta)
        {
            List<ManualTimer> due = [];
            lock (_gate)
            {
                // Fail rather than silently advancing nothing, so a request that ignores this provider cannot fall back to a real timer.
                if (!_timers.Any(timer => timer.DueAt is not null))
                {
                    throw new InvalidOperationException("No timer created by this provider is armed.");
                }

                _now += delta;
                foreach (ManualTimer timer in _timers)
                {
                    if (timer.DueAt is TimeSpan dueAt && dueAt <= _now)
                    {
                        timer.DueAt = null;
                        due.Add(timer);
                    }
                }
            }

            foreach (ManualTimer timer in due)
            {
                timer.Fire();
            }
        }

        private sealed class ManualTimer(ManualTimeProvider owner, TimerCallback callback, object? state) : ITimer
        {
            public TimeSpan? DueAt { get; set; }

            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                lock (owner._gate)
                {
                    DueAt = dueTime == Timeout.InfiniteTimeSpan ? null : owner._now + dueTime;
                }

                return true;
            }

            public void Fire() => callback(state);

            public void Dispose()
            {
                lock (owner._gate)
                {
                    DueAt = null;
                    owner._timers.Remove(this);
                }
            }

            public ValueTask DisposeAsync()
            {
                Dispose();
                return ValueTask.CompletedTask;
            }
        }
    }

    private sealed class TestV3SearchServer : IAsyncDisposable
    {
        private readonly HttpListener _listener = new();
        private readonly Task _serverTask;

        public TestV3SearchServer()
        {
            int port;
            using (var portReservation = new TcpListener(IPAddress.Loopback, 0))
            {
                portReservation.Start();
                port = ((IPEndPoint)portReservation.LocalEndpoint).Port;
            }

            BaseUri = new Uri($"http://127.0.0.1:{port}/");
            ServiceIndexUri = new Uri(BaseUri, "v3/index.json");
            _listener.Prefixes.Add(BaseUri.AbsoluteUri);
            _listener.Start();
            _serverTask = ServeAsync();
        }

        private Uri BaseUri { get; }

        public Uri ServiceIndexUri { get; }

        public string? SearchRawUrl { get; private set; }

        public async ValueTask DisposeAsync()
        {
            // Do not call Stop() before Close(): on non-Windows platforms, Close() after Stop() removes the
            // prefixes again, which re-binds the already released port and can throw "Address already in use".
            _listener.Close();
            await _serverTask.ConfigureAwait(false);
        }

        private async Task ServeAsync()
        {
            try
            {
                while (_listener.IsListening)
                {
                    HttpListenerContext context = await _listener.GetContextAsync().ConfigureAwait(false);
                    string response;
                    if (context.Request.Url?.AbsolutePath == ServiceIndexUri.AbsolutePath)
                    {
                        response =
                            $$"""
                            {
                              "version": "3.0.0",
                              "resources": [
                                {
                                  "@id": "{{new Uri(BaseUri, "query").AbsoluteUri}}",
                                  "@type": "SearchQueryService/3.5.0"
                                }
                              ]
                            }
                            """;
                    }
                    else
                    {
                        SearchRawUrl = context.Request.RawUrl;
                        response = """{"totalHits":0,"data":[]}""";
                    }

                    byte[] content = Encoding.UTF8.GetBytes(response);
                    context.Response.ContentType = "application/json";
                    context.Response.ContentLength64 = content.Length;
                    await context.Response.OutputStream.WriteAsync(content).ConfigureAwait(false);
                    context.Response.Close();

                    if (SearchRawUrl is not null)
                    {
                        return;
                    }
                }
            }
            catch (HttpListenerException) when (!_listener.IsListening)
            {
            }
            catch (ObjectDisposedException)
            {
            }
        }
    }
}
