// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.DotNet.Cli.ToolPackage;
using Microsoft.Extensions.EnvironmentAbstractions;
using NuGet.Configuration;
using NuGet.Versioning;

namespace Microsoft.DotNet.Cli.NuGetPackageDownloader
{
    internal class MockNuGetPackageDownloader : INuGetPackageDownloader
    {
        public static readonly string MOCK_FEEDS_TEXT = "{MockFeeds}";

        private readonly string _downloadPath;
        private readonly bool _manifestDownload;
        private NuGetVersion _lastPackageVersion = new("1.0.0");
        private readonly IEnumerable<NuGetVersion> _packageVersions;

        public List<(PackageId id, NuGetVersion? version, DirectoryPath? downloadFolder, PackageSourceLocation? packageSourceLocation)> DownloadCallParams = new();

        public List<string> DownloadCallResult = new();

        public List<(PackageId id, int numberOfResults, PackageSourceLocation? packageSourceLocation, bool includePreview)> GetLatestPackageVersionsCallParams = new();

        public List<(string, DirectoryPath)> ExtractCallParams = new();

        public List<(PackageId id, PackageSourceLocation? packageSourceLocation)> GetLatestPackageVersionCallParams = new();

        public HashSet<string> PackageIdsToNotFind { get; set; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public string? MockFeedWithNoPackages { get; set; }

        /// <summary>
        /// When set, <see cref="GetLatestPackageVersion"/> results don't complete until this task completes.
        /// </summary>
        public Task? DelayGetLatestPackageVersionUntil { get; set; }

        public MockNuGetPackageDownloader(
            string? dotnetRoot = null,
            bool manifestDownload = false,
            IEnumerable<NuGetVersion>? packageVersions = null)
        {
            _manifestDownload = manifestDownload;
            _downloadPath = dotnetRoot == null ? string.Empty : Path.Combine(dotnetRoot, "metadata", "temp");
            if (_downloadPath != string.Empty)
            {
                Directory.CreateDirectory(_downloadPath);
            }

            _packageVersions = packageVersions ?? [new NuGetVersion("1.0.42")];

            PackageIdsToNotFind.Add("does.not.exist");
        }

        bool ShouldFindPackage(PackageId packageId, PackageSourceLocation? packageSourceLocation)
        {
            var sourceFeedOverrides = packageSourceLocation?.SourceFeedOverrides;
            if (PackageIdsToNotFind.Contains(packageId.ToString()) ||
                (!string.IsNullOrEmpty(MockFeedWithNoPackages) && sourceFeedOverrides?.Length == 1 && sourceFeedOverrides[0] == MockFeedWithNoPackages))
            {
                return false;
            }
            return true;
        }


        public Task<string> DownloadPackageAsync(PackageId packageId,
            CancellationToken cancellationToken,
            NuGetVersion? packageVersion = null,
            PackageSourceLocation? packageSourceLocation = null,
            bool includePreview = false,
            bool? includeUnlisted = null,
            DirectoryPath? downloadFolder = null,
            PackageSourceMapping? packageSourceMapping = null)
        {
            DownloadCallParams.Add((packageId, packageVersion, downloadFolder, packageSourceLocation));

            if (!ShouldFindPackage(packageId, packageSourceLocation))
            {
                return Task.FromException<string>(new NuGetPackageNotFoundException(string.Format(CliStrings.IsNotFoundInNuGetFeeds, packageId, MOCK_FEEDS_TEXT)));
            }

            var path = Path.Combine(_downloadPath, "mock.nupkg");
            DownloadCallResult.Add(path);
            if (_downloadPath != string.Empty)
            {
                try
                {
                    File.WriteAllText(path, string.Empty);
                }
                catch (IOException)
                {
                    // Do not write this file twice in parallel
                }
            }
            _lastPackageVersion = packageVersion ?? GetHighestPackageVersion();
            return Task.FromResult(path);
        }

        public Task<IEnumerable<string>> ExtractPackageAsync(string packagePath, DirectoryPath targetFolder, CancellationToken cancellationToken)
        {
            ExtractCallParams.Add((packagePath, targetFolder));
            if (_manifestDownload)
            {
                var dataFolder = Path.Combine(targetFolder.Value, "data");
                Directory.CreateDirectory(dataFolder);
                string manifestContents = $@"{{
  ""version"": ""{_lastPackageVersion.ToString()}"",
  ""workloads"": {{
    }}
  }},
  ""packs"": {{
  }}
}}";

                File.WriteAllText(Path.Combine(dataFolder, "WorkloadManifest.json"), manifestContents);
            }

            return Task.FromResult(new List<string>() as IEnumerable<string>);
        }

        public Task<IEnumerable<NuGetVersion>> GetLatestPackageVersions(
            PackageId packageId,
            int numberOfResults,
            CancellationToken cancellationToken,
            PackageSourceLocation? packageSourceLocation = null,
            bool includePreview = false)
        {
            GetLatestPackageVersionsCallParams.Add((packageId, numberOfResults, packageSourceLocation, includePreview));

            if (!ShouldFindPackage(packageId, packageSourceLocation))
            {
                return Task.FromResult(Enumerable.Empty<NuGetVersion>());
            }

            return Task.FromResult(_packageVersions ?? Enumerable.Empty<NuGetVersion>());
        }

        public Task<NuGetVersion> GetLatestPackageVersion(
            PackageId packageId,
            CancellationToken cancellationToken,
            PackageSourceLocation? packageSourceLocation = null,
            bool includePreview = false)
        {
            GetLatestPackageVersionCallParams.Add((packageId, packageSourceLocation));

            var result = ShouldFindPackage(packageId, packageSourceLocation)
                ? Task.FromResult(GetHighestPackageVersion())
                : Task.FromException<NuGetVersion>(new NuGetPackageNotFoundException(string.Format(CliStrings.IsNotFoundInNuGetFeeds, packageId, MOCK_FEEDS_TEXT)));

            return DelayGetLatestPackageVersionUntil is { } delay ? DelayResultAsync(delay, result, cancellationToken) : result;

            static async Task<NuGetVersion> DelayResultAsync(Task delay, Task<NuGetVersion> result, CancellationToken cancellationToken)
            {
                await delay.WaitAsync(cancellationToken);
                return await result;
            }
        }

        public async Task<NuGetVersion> GetBestPackageVersionAsync(
            PackageId packageId,
            VersionRange versionRange,
            CancellationToken cancellationToken,
            PackageSourceLocation? packageSourceLocation = null)
        {
            return (await GetBestPackageVersionAndSourceAsync(packageId, versionRange, cancellationToken, packageSourceLocation)).version;
        }

        public Task<(NuGetVersion version, PackageSource source)> GetBestPackageVersionAndSourceAsync(
            PackageId packageId,
            VersionRange versionRange,
            CancellationToken cancellationToken,
            PackageSourceLocation? packageSourceLocation = null)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!ShouldFindPackage(packageId, packageSourceLocation))
            {
                return Task.FromException<(NuGetVersion version, PackageSource source)>(new NuGetPackageNotFoundException(string.Format(CliStrings.IsNotFoundInNuGetFeeds, packageId, MOCK_FEEDS_TEXT)));
            }

            NuGetVersion bestVersion = versionRange.FindBestMatch(_packageVersions)
                ?? versionRange.MinVersion
                ?? throw new InvalidOperationException("The version range does not contain a usable package version.");

            var source = new PackageSource("http://mock-url", "MockSource");

            return Task.FromResult((bestVersion, source));
        }



        public Task<string> GetPackageUrl(PackageId packageId,
            CancellationToken cancellationToken,
            NuGetVersion packageVersion,
            PackageSourceLocation? packageSourceLocation = null,
            bool includePreview = false)
        {
            return Task.FromResult($"http://mock-url/{packageId}.{packageVersion}.nupkg");
        }

        private NuGetVersion GetHighestPackageVersion()
            => _packageVersions.Max()
                ?? throw new InvalidOperationException("At least one package version must be configured.");
    }
}
