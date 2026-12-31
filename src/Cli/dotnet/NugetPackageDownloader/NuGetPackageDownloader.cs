// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#nullable disable

using System.Collections.Concurrent;
using Microsoft.DotNet.Cli.NugetPackageDownloader;
using Microsoft.DotNet.Cli.ToolPackage;
using Microsoft.DotNet.Cli.Utils;
using Microsoft.Extensions.EnvironmentAbstractions;
using NuGet.Common;
using NuGet.Configuration;
using NuGet.Credentials;
using NuGet.Packaging;
using NuGet.Protocol;
using NuGet.Protocol.Core.Types;
using NuGet.Versioning;

namespace Microsoft.DotNet.Cli.NuGetPackageDownloader;

// TODO: Never name a class the same name as the namespace. Update either for easier type resolution.
internal class NuGetPackageDownloader : INuGetPackageDownloader
{
    private readonly SourceCacheContext _cacheSettings;
    private readonly IFilePermissionSetter _filePermissionSetter;

    /// <summary>
    /// In many commands we don't passing NuGetConsoleLogger and pass NullLogger instead to reduce the verbosity
    /// </summary>
    private readonly ILogger _verboseLogger;
    private readonly DirectoryPath _packageInstallDir;
    private readonly RestoreActionConfig _restoreActionConfig;
    private readonly Func<IEnumerable<Task>> _retryTimer;

    /// <summary>
    /// Reporter would output to the console regardless
    /// </summary>
    private readonly IReporter _reporter;
    private readonly IFirstPartyNuGetPackageSigningVerifier _firstPartyNuGetPackageSigningVerifier;
    private bool _validationMessagesDisplayed = false;
    private readonly ConcurrentDictionary<PackageSource, SourceRepository> _sourceRepositories;
    private readonly bool _shouldUsePackageSourceMapping;

    /// <summary>
    /// Controls whether NuGet package (.nupkg) signatures are verified after download.
    /// </summary>
    /// <remarks>
    /// <para>This field is the result of two gating levels:</para>
    /// <list type="number">
    ///   <item><b>Caller decision</b> — the <c>verifySignatures</c> constructor parameter. For workloads,
    ///     this comes from <c>WorkloadUtilities.ShouldVerifySignatures()</c>, which returns <see langword="false"/>
    ///     on non-Windows at compile time. For tools, callers typically pass <see langword="true"/>.</item>
    ///   <item><b>Platform gate</b> (constructor) — even if the caller requests verification, this field
    ///     is set to <see langword="false"/> on macOS (unless <c>DOTNET_NUGET_SIGNATURE_VERIFICATION=true</c>)
    ///     because macOS lacks full support for NuGet's certificate store.</item>
    /// </list>
    /// <para>MSI Authenticode verification is a separate system controlled by
    /// <c>InstallerBase.VerifyMsiSignature</c> (Windows only).</para>
    /// </remarks>
    private readonly bool _verifySignatures;
    private readonly VerbosityOptions _verbosityOptions;
    private readonly string _currentWorkingDirectory;

    public NuGetPackageDownloader(
        DirectoryPath packageInstallDir,
        IFilePermissionSetter filePermissionSetter = null,
        IFirstPartyNuGetPackageSigningVerifier firstPartyNuGetPackageSigningVerifier = null,
        ILogger verboseLogger = null,
        IReporter reporter = null,
        RestoreActionConfig restoreActionConfig = null,
        Func<IEnumerable<Task>> timer = null,
        bool verifySignatures = false,
        bool shouldUsePackageSourceMapping = true,
        VerbosityOptions verbosityOptions = VerbosityOptions.normal,
        string currentWorkingDirectory = null)
    {
        _currentWorkingDirectory = currentWorkingDirectory;
        _packageInstallDir = packageInstallDir;
        _reporter = reporter ?? Reporter.Output;
        _verboseLogger = verboseLogger ?? new NuGetConsoleLogger();
        _firstPartyNuGetPackageSigningVerifier = firstPartyNuGetPackageSigningVerifier ??
                                                 new FirstPartyNuGetPackageSigningVerifier();
        _filePermissionSetter = filePermissionSetter ?? new FilePermissionSetter();
        _restoreActionConfig = restoreActionConfig ?? new RestoreActionConfig();
        _retryTimer = timer;
        _sourceRepositories = new();

        // Platform gate: when the caller requests verification (verifySignatures == true),
        // this additional gate may disable it based on OS support:
        //   - Windows: always enabled (uses the OS certificate store).
        //   - Linux: enabled by default. Uses TRP root certificate bundles (.pem) shipped with
        //     the SDK. Disable with DOTNET_NUGET_SIGNATURE_VERIFICATION=false.
        //   - macOS: disabled by default — lacks full certificate store support (#46857).
        //     Enable with DOTNET_NUGET_SIGNATURE_VERIFICATION=true.
        //
        // For workloads, this gate is moot: ShouldVerifySignatures() returns false on non-Windows,
        // so verifySignatures is already false before this code runs. This gate primarily affects
        // non-workload callers (e.g., dotnet tool install).
        _verifySignatures = verifySignatures
            && (OperatingSystem.IsWindows()
                || (bool.TryParse(Environment.GetEnvironmentVariable(NuGetSignatureVerificationEnabler.DotNetNuGetSignatureVerification), out var shouldVerifySignature)
                    ? shouldVerifySignature
                    : OperatingSystem.IsLinux()));

        if (verifySignatures && !_verifySignatures)
        {
            _verboseLogger.LogInformationSummary(
                $"NuGet package signature verification was requested but is not supported on this platform. " +
                $"Set {NuGetSignatureVerificationEnabler.DotNetNuGetSignatureVerification}=true to enable.");
        }

        _cacheSettings = new SourceCacheContext
        {
            NoCache = _restoreActionConfig.NoCache,
            DirectDownload = true,
            IgnoreFailedSources = _restoreActionConfig.IgnoreFailedSources,
        };

        DefaultCredentialServiceUtility.SetupDefaultCredentialService(new NuGetConsoleLogger(),
            !_restoreActionConfig.Interactive);
        _shouldUsePackageSourceMapping = shouldUsePackageSourceMapping;
        _verbosityOptions = verbosityOptions;
    }

    /// <summary>
    /// Creates a <see cref="NuGetPackageDownloader"/> configured for workload operations.
    /// </summary>
    /// <remarks>
    /// Centralizes the common construction pattern used by workload commands, ensuring consistent
    /// defaults for the first-party signing verifier and package source mapping.
    /// </remarks>
    /// <param name="packageInstallDir">Temporary directory for downloaded packages.</param>
    /// <param name="verifyNuGetSignatures">Whether to verify NuGet package signatures after download.</param>
    /// <param name="verboseLogger">NuGet logger; defaults to <see cref="NullLogger"/> if not provided.</param>
    /// <param name="reporter">Reporter for user-facing output; defaults to <see cref="NullReporter"/> if not provided.</param>
    /// <param name="restoreActionConfig">NuGet restore configuration; defaults to a new instance if not provided.</param>
    /// <param name="shouldUsePackageSourceMapping">Whether package source mapping is in use; defaults to <see langword="true"/>.</param>
    /// <param name="currentWorkingDirectory">Captured directory for resolving NuGet configuration.</param>
    public static NuGetPackageDownloader CreateForWorkloads(
        DirectoryPath packageInstallDir,
        bool verifyNuGetSignatures,
        ILogger verboseLogger = null,
        IReporter reporter = null,
        RestoreActionConfig restoreActionConfig = null,
        bool shouldUsePackageSourceMapping = true,
        string currentWorkingDirectory = null)
    {
        return new NuGetPackageDownloader(
            packageInstallDir,
            filePermissionSetter: null,
            new FirstPartyNuGetPackageSigningVerifier(),
            verboseLogger ?? new NullLogger(),
            reporter,
            restoreActionConfig: restoreActionConfig,
            verifySignatures: verifyNuGetSignatures,
            shouldUsePackageSourceMapping: shouldUsePackageSourceMapping,
            currentWorkingDirectory: currentWorkingDirectory);
    }

    public async Task<string> DownloadPackageAsync(PackageId packageId,
        CancellationToken cancellationToken,
        NuGetVersion packageVersion = null,
        PackageSourceLocation packageSourceLocation = null,
        bool includePreview = false,
        bool? includeUnlisted = null,
        DirectoryPath? downloadFolder = null,
        PackageSourceMapping packageSourceMapping = null)
    {
        (var source, var resolvedPackageVersion) = await GetPackageSourceAndVersion(
            packageId,
            cancellationToken,
            packageVersion,
            packageSourceLocation,
            includePreview,
            includeUnlisted ?? packageVersion is not null,
            packageSourceMapping).ConfigureAwait(false);

        FindPackageByIdResource resource = null;
        SourceRepository repository = GetSourceRepository(source);

        resource = await repository.GetResourceAsync<FindPackageByIdResource>(cancellationToken)
            .ConfigureAwait(false);

        if (resource == null)
        {
            throw new NuGetPackageNotFoundException(
                string.Format(CliStrings.IsNotFoundInNuGetFeeds, packageId, source.Source));
        }

        var resolvedDownloadFolder = downloadFolder == null || !downloadFolder.HasValue ? _packageInstallDir.Value : downloadFolder.Value.Value;
        if (string.IsNullOrEmpty(resolvedDownloadFolder))
        {
            throw new ArgumentException($"Package download folder must be specified either via {nameof(NuGetPackageDownloader)} constructor or via {nameof(downloadFolder)} method argument.");
        }
        var pathResolver = new VersionFolderPathResolver(resolvedDownloadFolder);

        string nupkgPath = pathResolver.GetPackageFilePath(packageId.ToString(), resolvedPackageVersion);
        Directory.CreateDirectory(Path.GetDirectoryName(nupkgPath));

        using FileStream destinationStream = File.Create(nupkgPath);
        bool success = await ExponentialRetry.ExecuteWithRetryOnFailure(async () => await resource.CopyNupkgToStreamAsync(
            packageId.ToString(),
            resolvedPackageVersion,
            destinationStream,
            _cacheSettings,
            _verboseLogger,
            cancellationToken),
            cancellationToken,
            timer: _retryTimer ?? (() => ExponentialRetry.Timer(ExponentialRetry.Intervals, cancellationToken)));
        destinationStream.Close();

        if (!success)
        {
            throw new NuGetPackageInstallerException(
                string.Format("Downloading {0} version {1} failed", packageId,
                    packageVersion.ToNormalizedString()));
        }

        // Delete file if verification fails
        try
        {
            await VerifySigning(nupkgPath, repository, cancellationToken);
        }
        catch (NuGetPackageInstallerException)
        {
            File.Delete(nupkgPath);
            throw;
        }

        return nupkgPath;
    }

    private bool VerbosityGreaterThanMinimal() =>
        _verbosityOptions != VerbosityOptions.quiet && _verbosityOptions != VerbosityOptions.q &&
        _verbosityOptions != VerbosityOptions.minimal && _verbosityOptions != VerbosityOptions.m;

    private bool DiagnosticVerbosity() => _verbosityOptions == VerbosityOptions.diag || _verbosityOptions == VerbosityOptions.diagnostic;

    /// <summary>
    /// Verifies the NuGet package signature of a downloaded <c>.nupkg</c> file.
    /// </summary>
    /// <remarks>
    /// <para>This method is called after every package download. When <c>_verifySignatures</c> is
    /// <see langword="false"/>, it logs a skip message (once) and returns immediately.</para>
    /// <para>When verification is enabled, there are two modes selected by <c>_shouldUsePackageSourceMapping</c>:</para>
    /// <list type="bullet">
    ///   <item><b>Without package source mapping</b> (default workload path): calls
    ///     <see cref="IFirstPartyNuGetPackageSigningVerifier.Verify"/> which requires the NuGet signature
    ///     to be valid AND the signing certificate to match known Microsoft first-party thumbprints.
    ///     This is the stricter check — it rejects third-party signed packages.</item>
    ///   <item><b>With package source mapping</b>: calls
    ///     <see cref="FirstPartyNuGetPackageSigningVerifier.NuGetVerify"/> which only requires a valid
    ///     NuGet signature (via <c>dotnet nuget verify --all</c>). Any trusted signer is accepted.
    ///     The rationale is that package source mapping already constrains which feeds are used,
    ///     so the first-party requirement can be relaxed.</item>
    /// </list>
    /// <para>Verification only runs when the repository reports <c>AllRepositorySigned == true</c>.
    /// If the repository does not require signing, the package is accepted without signature checks.</para>
    /// </remarks>
    /// <param name="nupkgPath">Full path to the downloaded <c>.nupkg</c> file.</param>
    /// <param name="repository">The NuGet source repository the package was downloaded from.</param>
    private async Task VerifySigning(string nupkgPath, SourceRepository repository, CancellationToken cancellationToken)
    {
        if (!_verifySignatures && !_validationMessagesDisplayed)
        {
            if (VerbosityGreaterThanMinimal())
            {
                _reporter.WriteLine(CliStrings.NuGetPackageSignatureVerificationSkipped);
            }
            _validationMessagesDisplayed = true;
        }

        if (!_verifySignatures)
        {
            return;
        }

        if (repository is not null &&
            await repository.GetResourceAsync<RepositorySignatureResource>(cancellationToken).ConfigureAwait(false) is RepositorySignatureResource resource &&
            resource.AllRepositorySigned)
        {
            string commandOutput;

            // Two verification modes based on whether package source mapping is in use:
            //
            // Without source mapping: Verify() = valid NuGet signature + Microsoft first-party cert
            //   -> Rejects packages not signed by Microsoft (stricter).
            //
            // With source mapping:    NuGetVerify() = valid NuGet signature (any trusted signer)
            //   -> Package source mapping already constrains feeds, so first-party requirement is relaxed.
            if ((!_shouldUsePackageSourceMapping && !_firstPartyNuGetPackageSigningVerifier.Verify(new FilePath(nupkgPath), cancellationToken, out commandOutput)) ||
                (_shouldUsePackageSourceMapping && !FirstPartyNuGetPackageSigningVerifier.NuGetVerify(new FilePath(nupkgPath), cancellationToken, out commandOutput, _currentWorkingDirectory)))
            {
                throw new NuGetPackageInstallerException(string.Format(CliStrings.FailedToValidatePackageSigning, commandOutput));
            }

            if (DiagnosticVerbosity())
            {
                _reporter.WriteLine(CliStrings.VerifyingNuGetPackageSignature, Path.GetFileNameWithoutExtension(nupkgPath));
            }
        }
        else if (DiagnosticVerbosity())
        {
            // Repository does not require signing — no verification performed.
            _reporter.WriteLine(CliStrings.NuGetPackageShouldNotBeSigned, Path.GetFileNameWithoutExtension(nupkgPath));
        }
    }

    public async Task<string> GetPackageUrl(PackageId packageId,
        CancellationToken cancellationToken,
        NuGetVersion packageVersion = null,
        PackageSourceLocation packageSourceLocation = null,
        bool includePreview = false)
    {
        (var source, var resolvedPackageVersion) = await GetPackageSourceAndVersion(packageId, cancellationToken, packageVersion, packageSourceLocation, includePreview).ConfigureAwait(false);

        SourceRepository repository = GetSourceRepository(source);
        if (repository.PackageSource.IsLocal)
        {
            return Path.Combine(
                repository.PackageSource.Source,
                new VersionFolderPathResolver(repository.PackageSource.Source).GetPackageFileName(packageId.ToString(), resolvedPackageVersion)
            );
        }

        ServiceIndexResourceV3 serviceIndexResource = await repository.GetResourceAsync<ServiceIndexResourceV3>(cancellationToken).ConfigureAwait(false);
        IReadOnlyList<Uri> packageBaseAddress =
            serviceIndexResource?.GetServiceEntryUris(ServiceTypes.PackageBaseAddress);

        return GetNupkgUrl(packageBaseAddress[0].ToString(), packageId, resolvedPackageVersion);
    }

    public async Task<IEnumerable<string>> ExtractPackageAsync(
        string packagePath,
        DirectoryPath targetFolder,
        CancellationToken cancellationToken)
    {
        await using FileStream packageStream = File.OpenRead(packagePath);
        PackageFolderReader packageReader = new(targetFolder.Value);
        PackageExtractionContext packageExtractionContext = new(
            PackageSaveMode.Defaultv3,
            XmlDocFileSaveMode.None,
            null,
            _verboseLogger);
        NuGetPackagePathResolver packagePathResolver = new(targetFolder.Value);
        var allFilesInPackage = await PackageExtractor.ExtractPackageAsync(
            targetFolder.Value,
            packageStream,
            packagePathResolver,
            packageExtractionContext,
            cancellationToken);

        if (!OperatingSystem.IsWindows())
        {
            string workloadUnixFilePermissions = allFilesInPackage.SingleOrDefault(p =>
                Path.GetRelativePath(targetFolder.Value, p).Equals("data/UnixFilePermissions.xml",
                    StringComparison.OrdinalIgnoreCase));

            if (workloadUnixFilePermissions != default)
            {
                var permissionList = FileList.Deserialize(workloadUnixFilePermissions);
                foreach (var fileAndPermission in permissionList.File)
                {
                    string fullPath = Path.GetFullPath(Path.Combine(targetFolder.Value, fileAndPermission.Path));

                    // Because packages are assumed fully trusted, this check exists to prevent improperly authored packages
                    // from accidentally modifying files they may not have intended to modify. It is not intended to police
                    // the set of capabilities available to the package.
                    if (!fullPath.StartsWith(Path.GetFullPath(targetFolder.Value) + Path.DirectorySeparatorChar))
                    {
                        throw new GracefulException(string.Format(CliStrings.ResolvedPathEscapesTargetDirectory, fullPath, targetFolder.Value));
                    }

                    _filePermissionSetter
                        .SetPermission(
                            fullPath,
                            fileAndPermission.Permission,
                            cancellationToken);
                }
            }
        }

        return allFilesInPackage;
    }

    public async Task<IEnumerable<IPackageSearchMetadata>> GetLatestVersionsOfPackage(
        string packageId,
        bool includePreview,
        int numberOfResults,
        CancellationToken cancellationToken)
    {
        IEnumerable<PackageSource> packageSources = LoadNuGetSources(new PackageId(packageId), null, null);
        return (await GetLatestVersionsInternalAsync(packageId, packageSources, includePreview, cancellationToken, numberOfResults)).Select(result => result.Item2);
    }

    private async Task<(PackageSource, NuGetVersion)> GetPackageSourceAndVersion(PackageId packageId,
         CancellationToken cancellationToken,
         NuGetVersion packageVersion = null,
         PackageSourceLocation packageSourceLocation = null,
         bool includePreview = false,
         bool includeUnlisted = false,
         PackageSourceMapping packageSourceMapping = null)
    {
        IPackageSearchMetadata packageMetadata;

        IEnumerable<PackageSource> packagesSources = LoadNuGetSources(packageId, packageSourceLocation, packageSourceMapping);
        PackageSource source;

        if (packageVersion is null)
        {
            (source, packageMetadata) = await GetLatestVersionInternalAsync(packageId.ToString(), packagesSources,
                includePreview, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            packageVersion = new NuGetVersion(packageVersion);
            (source, packageMetadata) =
                await GetPackageMetadataAsync(packageId.ToString(), packageVersion, packagesSources,
                    cancellationToken, includeUnlisted).ConfigureAwait(false);
        }

        packageVersion = packageMetadata.Identity.Version;

        return (source, packageVersion);
    }

    private static string GetNupkgUrl(string baseUri, PackageId id, NuGetVersion version) => baseUri + id.ToString() + "/" + version.ToNormalizedString() + "/" + id.ToString() +
        "." + version.ToNormalizedString().ToLowerInvariant() + ".nupkg";

    internal IEnumerable<FilePath> FindAllFilesNeedExecutablePermission(IEnumerable<string> files,
        string targetPath)
    {
        if (!PackageIsInAllowList(files))
        {
            return [];
        }

        bool FileUnderToolsWithoutSuffix(string p)
        {
            return Path.GetRelativePath(targetPath, p).StartsWith("tools" + Path.DirectorySeparatorChar) &&
                   (Path.GetFileName(p) == Path.GetFileNameWithoutExtension(p));
        }

        return files
            .Where(FileUnderToolsWithoutSuffix)
            .Select(f => new FilePath(f));
    }

    private static bool PackageIsInAllowList(IEnumerable<string> files)
    {
        var allowListOfPackage = new string[] {
            "microsoft.android.sdk.darwin",
            "Microsoft.MacCatalyst.Sdk",
            "Microsoft.iOS.Sdk",
            "Microsoft.macOS.Sdk",
            "Microsoft.tvOS.Sdk"};

        var allowListNuspec = allowListOfPackage.Select(s => s + ".nuspec");

        if (!files.Any(f =>
            allowListNuspec.Contains(Path.GetFileName(f), comparer: StringComparer.OrdinalIgnoreCase)))
        {
            return false;
        }

        return true;
    }

    private IEnumerable<PackageSource> LoadOverrideSources(PackageSourceLocation packageSourceLocation = null)
    {
        foreach (string source in packageSourceLocation?.SourceFeedOverrides)
        {
            if (string.IsNullOrWhiteSpace(source))
            {
                continue;
            }

            PackageSource packageSource = new(source);
            if (packageSource.TrySourceAsUri == null)
            {
                _verboseLogger.LogWarning(string.Format(
                    CliStrings.FailedToLoadNuGetSource,
                    source));
                continue;
            }

            yield return packageSource;
        }

    }

    private void ValidateSourceMappingCompatibility(PackageSourceLocation sourceLocation, PackageSourceMapping mapping)
    {
        // When mapping feature is active and user specified extra feeds via CLI, this creates a conflict
        // because the extra feeds won't be in the mapping configuration
        if (mapping?.IsEnabled != true)
        {
            return;
        }

        var extraFeeds = sourceLocation?.AdditionalSourceFeed;
        if (extraFeeds == null || extraFeeds.Length == 0)
        {
            return;
        }

        // Found both mapping and CLI-added feeds - this combination won't work
        throw new NuGetPackageInstallerException(CliStrings.CannotUseAddSourceWithSourceMapping);
    }

    private List<PackageSource> LoadDefaultSources(PackageId packageId, PackageSourceLocation packageSourceLocation = null, PackageSourceMapping packageSourceMapping = null)
    {
        List<PackageSource> defaultSources = [];
        string currentDirectory = _currentWorkingDirectory ?? Directory.GetCurrentDirectory();
        ISettings settings;
        if (packageSourceLocation?.NugetConfig != null)
        {
            string nugetConfigParentDirectory =
                packageSourceLocation.NugetConfig.Value.GetDirectoryPath().Value;
            string nugetConfigFileName = Path.GetFileName(packageSourceLocation.NugetConfig.Value.Value);
            settings = Settings.LoadSpecificSettings(nugetConfigParentDirectory,
                nugetConfigFileName);
        }
        else
        {
            settings = Settings.LoadDefaultSettings(
                packageSourceLocation?.RootConfigDirectory?.Value ?? currentDirectory);
        }

        PackageSourceProvider packageSourceProvider = new(settings);
        defaultSources = [.. packageSourceProvider.LoadPackageSources().Where(source => source.IsEnabled)];

        packageSourceMapping ??= PackageSourceMapping.GetPackageSourceMapping(settings);

        // Ensure compatibility between source mapping configuration and CLI options
        if (_shouldUsePackageSourceMapping)
        {
            ValidateSourceMappingCompatibility(packageSourceLocation, packageSourceMapping);
        }

        // filter package patterns if enabled
        if (_shouldUsePackageSourceMapping && packageSourceMapping?.IsEnabled == true)
        {
            IReadOnlyList<string> sources = packageSourceMapping.GetConfiguredPackageSources(packageId.ToString());

            if (sources.Count == 0)
            {
                throw new NuGetPackageInstallerException(string.Format(CliStrings.FailedToFindSourceUnderPackageSourceMapping, packageId));
            }
            defaultSources = [.. defaultSources.Where(source => sources.Contains(source.Name, StringComparer.OrdinalIgnoreCase))];
            if (defaultSources.Count == 0)
            {
                throw new NuGetPackageInstallerException(string.Format(CliStrings.FailedToMapSourceUnderPackageSourceMapping, packageId));
            }
        }

        if (packageSourceLocation?.AdditionalSourceFeed?.Any() ?? false)
        {
            foreach (string source in packageSourceLocation?.AdditionalSourceFeed)
            {
                if (string.IsNullOrWhiteSpace(source))
                {
                    continue;
                }

                PackageSource packageSource = new(source);
                if (packageSource.TrySourceAsUri == null)
                {
                    _verboseLogger.LogWarning(string.Format(
                        CliStrings.FailedToLoadNuGetSource,
                        source));
                    continue;
                }

                if (defaultSources.Any(defaultSource => defaultSource.SourceUri == packageSource.SourceUri))
                {
                    continue;
                }

                defaultSources.Add(packageSource);
            }
        }

        return defaultSources;
    }

    public IEnumerable<PackageSource> LoadNuGetSources(PackageId packageId, PackageSourceLocation packageSourceLocation = null, PackageSourceMapping packageSourceMapping = null)
    {
        if (packageSourceLocation?.PackageSourceOverrides?.Any() ?? false)
        {
            return packageSourceLocation.PackageSourceOverrides;
        }

        var sources = (packageSourceLocation?.SourceFeedOverrides.Any() ?? false) ?
            LoadOverrideSources(packageSourceLocation) :
            LoadDefaultSources(packageId, packageSourceLocation, packageSourceMapping);

        // When using override sources, additional sources should still be appended
        if ((packageSourceLocation?.SourceFeedOverrides.Any() ?? false) &&
            (packageSourceLocation?.AdditionalSourceFeed?.Any() ?? false))
        {
            var sourceList = sources.ToList();
            var existingUris = new HashSet<Uri>(sourceList.Where(s => s.SourceUri != null).Select(s => s.SourceUri));

            foreach (string additionalSource in packageSourceLocation.AdditionalSourceFeed)
            {
                if (string.IsNullOrWhiteSpace(additionalSource))
                {
                    continue;
                }

                PackageSource newSource = new(additionalSource);
                if (newSource.TrySourceAsUri == null)
                {
                    _verboseLogger.LogWarning(string.Format(
                        CliStrings.FailedToLoadNuGetSource,
                        additionalSource));
                    continue;
                }

                // Skip if already present (matches existing pattern in LoadDefaultSources)
                if (newSource.SourceUri != null && existingUris.Contains(newSource.SourceUri))
                {
                    continue;
                }

                sourceList.Add(newSource);
                if (newSource.SourceUri != null)
                {
                    existingUris.Add(newSource.SourceUri);
                }
            }
            sources = sourceList;
        }

        if (!sources.Any())
        {
            throw new NuGetPackageInstallerException("No NuGet sources are defined or enabled");
        }

        CheckHttpSources(sources);
        return sources;
    }

    private void CheckHttpSources(IEnumerable<PackageSource> packageSources)
    {
        foreach (var packageSource in packageSources)
        {
            if (packageSource.IsHttp && !packageSource.IsHttps && !packageSource.AllowInsecureConnections)
            {
                throw new NuGetPackageInstallerException(string.Format(CliStrings.Error_NU1302_HttpSourceUsed, packageSource.Source));
            }
        }
    }

    private async Task<(PackageSource, IPackageSearchMetadata)> GetMatchingVersionInternalAsync(
        string packageIdentifier, IEnumerable<PackageSource> packageSources, VersionRange versionRange,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(packageSources);

        if (string.IsNullOrWhiteSpace(packageIdentifier))
        {
            throw new ArgumentException($"{nameof(packageIdentifier)} cannot be null or empty",
                nameof(packageIdentifier));
        }

        (PackageSource source, IEnumerable<IPackageSearchMetadata> foundPackages)[] foundPackagesBySource;

        if (_restoreActionConfig.DisableParallel)
        {
            foundPackagesBySource = await GetPackageMetadataSequentiallyAsync(packageSources, packageIdentifier, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            foundPackagesBySource =
                await Task.WhenAll(
                        packageSources.Select(source => GetPackageMetadataAsync(source, packageIdentifier,
                            true, false, cancellationToken)))
                    .ConfigureAwait(false);
        }

        IEnumerable<(PackageSource source, IPackageSearchMetadata package)> accumulativeSearchResults =
            foundPackagesBySource
                .SelectMany(result => result.foundPackages.Select(package => (result.source, package)));

        var availableVersions = accumulativeSearchResults.Select(t => t.package.Identity.Version).ToList();
        var bestVersion = versionRange.FindBestMatch(availableVersions);
        if (bestVersion != null)
        {
            var bestResult = accumulativeSearchResults.First(t => t.package.Identity.Version == bestVersion);
            return bestResult;
        }
        else
        {
            throw new NuGetPackageNotFoundException(
                string.Format(
                    CliStrings.IsNotFoundInNuGetFeeds,
                    GenerateVersionRangeErrorDescription(packageIdentifier, versionRange),
                    string.Join(", ", packageSources.Select(source => source.Source))));
        }
    }

    private static string GenerateVersionRangeErrorDescription(string packageIdentifier, VersionRange versionRange)
    {
        if (!string.IsNullOrEmpty(versionRange.OriginalString) && versionRange.OriginalString == "*")
        {
            return $"{packageIdentifier}";
        }
        else if (versionRange.HasLowerAndUpperBounds && versionRange.MinVersion == versionRange.MaxVersion)
        {
            return string.Format(CliStrings.PackageVersionDescriptionForExactVersionMatch,
                versionRange.MinVersion, packageIdentifier);
        }
        else if (versionRange.HasLowerAndUpperBounds)
        {
            return string.Format(CliStrings.PackageVersionDescriptionForVersionWithLowerAndUpperBounds,
                versionRange.MinVersion, versionRange.MaxVersion, packageIdentifier);
        }
        else if (versionRange.HasLowerBound)
        {
            return string.Format(CliStrings.PackageVersionDescriptionForVersionWithLowerBound,
                versionRange.MinVersion, packageIdentifier);
        }
        else if (versionRange.HasUpperBound)
        {
            return string.Format(CliStrings.PackageVersionDescriptionForVersionWithUpperBound,
                versionRange.MaxVersion, packageIdentifier);
        }

        // Default message if the format doesn't match any of the expected cases
        return string.Format(CliStrings.PackageVersionDescriptionDefault, versionRange, packageIdentifier);
    }

    private async Task<(PackageSource, IPackageSearchMetadata)> GetLatestVersionInternalAsync(
    string packageIdentifier, IEnumerable<PackageSource> packageSources, bool includePreview,
    CancellationToken cancellationToken)
    {
        return (await GetLatestVersionsInternalAsync(packageIdentifier, packageSources, includePreview, cancellationToken, 1)).First();
    }

    private async Task<IEnumerable<(PackageSource, IPackageSearchMetadata)>> GetLatestVersionsInternalAsync(
        string packageIdentifier, IEnumerable<PackageSource> packageSources, bool includePreview, CancellationToken cancellationToken, int numberOfResults)
    {
        ArgumentNullException.ThrowIfNull(packageSources);
        if (string.IsNullOrWhiteSpace(packageIdentifier))
        {
            throw new ArgumentException($"{nameof(packageIdentifier)} cannot be null or empty",
                nameof(packageIdentifier));
        }

        (PackageSource source, IEnumerable<IPackageSearchMetadata> foundPackages)[] foundPackagesBySource;

        if (_restoreActionConfig.DisableParallel)
        {
            foundPackagesBySource = await GetPackageMetadataSequentiallyAsync(packageSources, packageIdentifier, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            foundPackagesBySource =
                await Task.WhenAll(
                        packageSources.Select(source => GetPackageMetadataAsync(source, packageIdentifier,
                            true, false, cancellationToken)))
                    .ConfigureAwait(false);
        }

        if (foundPackagesBySource.Length == 0)
        {
            throw new NuGetPackageNotFoundException(
                string.Format(CliStrings.IsNotFoundInNuGetFeeds, packageIdentifier, packageSources.Select(s => s.Source)));
        }

        IEnumerable<(PackageSource source, IPackageSearchMetadata package)> accumulativeSearchResults =
            foundPackagesBySource
                .SelectMany(result => result.foundPackages.Select(package => (result.source, package)))
                .Distinct();

        if (!accumulativeSearchResults.Any())
        {
            throw new NuGetPackageNotFoundException(
                string.Format(
                    CliStrings.IsNotFoundInNuGetFeeds,
                    packageIdentifier,
                    string.Join(", ", packageSources.Select(source => source.Source))));
        }

        if (!includePreview)
        {
            var stableVersions = accumulativeSearchResults
                .Where(r => !r.package.Identity.Version.IsPrerelease);

            if (stableVersions.Any())
            {
                var results = stableVersions.OrderByDescending(r => r.package.Identity.Version);
                return TakeRequestedResults(results, numberOfResults);
            }
        }

        IEnumerable<(PackageSource, IPackageSearchMetadata)> latestVersions = accumulativeSearchResults
            .OrderByDescending(r => r.package.Identity.Version);
        return TakeRequestedResults(latestVersions, numberOfResults);
    }

    private static IEnumerable<T> TakeRequestedResults<T>(IEnumerable<T> results, int numberOfResults)
        => numberOfResults > 0 ? results.Take(numberOfResults) : results;

    public async Task<NuGetVersion> GetBestPackageVersionAsync(PackageId packageId,
        VersionRange versionRange,
        CancellationToken cancellationToken,
         PackageSourceLocation packageSourceLocation = null)
    {
        if (versionRange.MinVersion != null && versionRange.MaxVersion != null && versionRange.MinVersion == versionRange.MaxVersion)
        {
            return versionRange.MinVersion;
        }

        return (await GetBestPackageVersionAndSourceAsync(packageId, versionRange, cancellationToken, packageSourceLocation)
            .ConfigureAwait(false))
            .version;
    }

    public async Task<(NuGetVersion version, PackageSource source)> GetBestPackageVersionAndSourceAsync(PackageId packageId,
        VersionRange versionRange,
        CancellationToken cancellationToken,
        PackageSourceLocation packageSourceLocation = null)
    {
        IPackageSearchMetadata packageMetadata;

        IEnumerable<PackageSource> packagesSources = LoadNuGetSources(packageId, packageSourceLocation);
        (var source, packageMetadata) = await GetMatchingVersionInternalAsync(packageId.ToString(), packagesSources,
                versionRange, cancellationToken).ConfigureAwait(false);

        return (packageMetadata.Identity.Version, source);
    }

    private async Task<(PackageSource, IPackageSearchMetadata)> GetPackageMetadataAsync(string packageIdentifier,
        NuGetVersion packageVersion, IEnumerable<PackageSource> sources, CancellationToken cancellationToken, bool includeUnlisted = false)
    {
        if (string.IsNullOrWhiteSpace(packageIdentifier))
        {
            throw new ArgumentException($"{nameof(packageIdentifier)} cannot be null or empty",
                nameof(packageIdentifier));
        }

        ArgumentNullException.ThrowIfNull(packageVersion);
        ArgumentNullException.ThrowIfNull(sources);

        bool atLeastOneSourceValid = false;
        using CancellationTokenSource linkedCts =
            CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        List<Task<(PackageSource source, IEnumerable<IPackageSearchMetadata> foundPackages)>> tasks = [.. sources
            .Select(source =>
                GetPackageMetadataAsync(source, packageIdentifier, true, includeUnlisted, linkedCts.Token))];

        bool TryGetPackageMetadata(
            (PackageSource source, IEnumerable<IPackageSearchMetadata> foundPackages) sourceAndFoundPackages,
            out (PackageSource, IPackageSearchMetadata) packageMetadataAsync)
        {
            packageMetadataAsync = default;
            if (sourceAndFoundPackages.foundPackages == null)
            {
                return false;
            }

            atLeastOneSourceValid = true;
            IPackageSearchMetadata matchedVersion =
                sourceAndFoundPackages.foundPackages.FirstOrDefault(package =>
                    package.Identity.Version == packageVersion);
            if (matchedVersion != null)
            {
                linkedCts.Cancel();
                {
                    packageMetadataAsync = (sourceAndFoundPackages.source, matchedVersion);
                    return true;
                }
            }

            return false;
        }

        if (_restoreActionConfig.DisableParallel)
        {
            foreach (Task<(PackageSource source, IEnumerable<IPackageSearchMetadata> foundPackages)> task in tasks)
            {
                var result = await task.ConfigureAwait(false);
                if (TryGetPackageMetadata(result, out (PackageSource, IPackageSearchMetadata) packageMetadataAsync))
                {
                    return packageMetadataAsync;
                }
            }
        }
        else
        {
            while (tasks.Any())
            {
                Task<(PackageSource source, IEnumerable<IPackageSearchMetadata> foundPackages)> finishedTask =
                    await Task.WhenAny(tasks).ConfigureAwait(false);
                tasks.Remove(finishedTask);
                (PackageSource source, IEnumerable<IPackageSearchMetadata> foundPackages) result =
                    await finishedTask.ConfigureAwait(false);
                if (TryGetPackageMetadata(result, out (PackageSource, IPackageSearchMetadata) packageMetadataAsync))
                {
                    return packageMetadataAsync;
                }
            }
        }

        if (!atLeastOneSourceValid)
        {
            throw new NuGetPackageInstallerException(string.Format(CliStrings.FailedToLoadNuGetSource,
                string.Join(";", sources.Select(s => s.Source))));
        }

        throw new NuGetPackageNotFoundException(string.Format(CliStrings.IsNotFoundInNuGetFeeds,
                                    GenerateVersionRangeErrorDescription(packageIdentifier, new VersionRange(minVersion: packageVersion, maxVersion: packageVersion, includeMaxVersion: true)),
                                    string.Join(";", sources.Select(s => s.Source))));
    }

    private async Task<(PackageSource source, IEnumerable<IPackageSearchMetadata> foundPackages)[]>
        GetPackageMetadataSequentiallyAsync(IEnumerable<PackageSource> packageSources, string packageIdentifier, CancellationToken cancellationToken)
    {
        var results = new List<(PackageSource source, IEnumerable<IPackageSearchMetadata> foundPackages)>();
        foreach (PackageSource source in packageSources)
        {
            results.Add(await GetPackageMetadataAsync(source, packageIdentifier, true, false, cancellationToken).ConfigureAwait(false));
        }

        return [.. results];
    }

    private async Task<(PackageSource source, IEnumerable<IPackageSearchMetadata> foundPackages)>
        GetPackageMetadataAsync(PackageSource source, string packageIdentifier, bool includePrerelease = false, bool includeUnlisted = false,
            CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(packageIdentifier))
        {
            throw new ArgumentException($"{nameof(packageIdentifier)} cannot be null or empty",
                nameof(packageIdentifier));
        }

        _ = source ?? throw new ArgumentNullException(nameof(source));

        IEnumerable<IPackageSearchMetadata> foundPackages;

        try
        {
            SourceRepository repository = GetSourceRepository(source);
            DefaultCredentialServiceUtility.SetupDefaultCredentialService(new NuGetConsoleLogger(), !_restoreActionConfig.Interactive);
            PackageMetadataResource resource = await repository
                .GetResourceAsync<PackageMetadataResource>(cancellationToken).ConfigureAwait(false);

            foundPackages = await resource.GetMetadataAsync(
                packageIdentifier,
                includePrerelease,
                includeUnlisted,
                _cacheSettings,
                _verboseLogger,
                cancellationToken).ConfigureAwait(false);
        }
        catch (FatalProtocolException e) when (_restoreActionConfig.IgnoreFailedSources)
        {
            _verboseLogger.LogWarning(e.ToString());
            foundPackages = Enumerable.Empty<PackageSearchMetadata>();
        }
        catch (FatalProtocolException e)
        {
            throw new NuGetPackageInstallerException($"{string.Format(CliStrings.FailedToLoadNuGetSource, source.Source)}: {e.Message}", e);
        }

        return (source, foundPackages);
    }

    public async Task<NuGetVersion> GetLatestPackageVersion(PackageId packageId,
         CancellationToken cancellationToken,
         PackageSourceLocation packageSourceLocation = null,
         bool includePreview = false)
    {
        return (await GetLatestPackageVersions(packageId, numberOfResults: 1, cancellationToken, packageSourceLocation, includePreview)).First();
    }

    public async Task<IEnumerable<NuGetVersion>> GetLatestPackageVersions(
        PackageId packageId,
        int numberOfResults,
        CancellationToken cancellationToken,
        PackageSourceLocation packageSourceLocation = null,
        bool includePreview = false)
    {
        IEnumerable<PackageSource> packagesSources = LoadNuGetSources(packageId, packageSourceLocation);

        return (await GetLatestVersionsInternalAsync(packageId.ToString(), packagesSources,
            includePreview, cancellationToken, numberOfResults).ConfigureAwait(false)).Select(result =>
            result.Item2.Identity.Version);
    }

    public async Task<IEnumerable<string>> GetPackageIdsAsync(string idStem, bool allowPrerelease, PackageSourceLocation packageSourceLocation = null, CancellationToken cancellationToken = default)
    {
        // grab allowed sources for the package in question
        PackageId packageId = new(idStem);
        IEnumerable<PackageSource> packagesSources = LoadNuGetSources(packageId, packageSourceLocation);
        var autoCompletes = await Task.WhenAll(packagesSources.Select(async (source) => await GetAutocompleteAsync(source, cancellationToken).ConfigureAwait(false))).ConfigureAwait(false);
        // filter down to autocomplete endpoints (not all sources support this)
        var validAutoCompletes = autoCompletes.SelectMany(x => x);
        // get versions valid for this source
        var packageIdTasks = validAutoCompletes.Select(autocomplete => GetPackageIdsForSource(autocomplete, packageId, allowPrerelease, cancellationToken)).ToArray();
        var packageIdLists = await Task.WhenAll(packageIdTasks).ConfigureAwait(false);
        // sources may have the same versions, so we have to dedupe.
        return packageIdLists.SelectMany(v => v).Distinct().OrderDescending();
    }

    public async Task<IEnumerable<NuGetVersion>> GetPackageVersionsAsync(PackageId packageId, string versionPrefix = null, bool allowPrerelease = false, PackageSourceLocation packageSourceLocation = null, CancellationToken cancellationToken = default)
    {
        // grab allowed sources for the package in question
        IEnumerable<PackageSource> packagesSources = LoadNuGetSources(packageId, packageSourceLocation);
        var autoCompletes = await Task.WhenAll(packagesSources.Select(async (source) => await GetAutocompleteAsync(source, cancellationToken).ConfigureAwait(false))).ConfigureAwait(false);
        // filter down to autocomplete endpoints (not all sources support this)
        var validAutoCompletes = autoCompletes.SelectMany(x => x);
        // get versions valid for this source
        var versionTasks = validAutoCompletes.Select(autocomplete => GetPackageVersionsForSource(autocomplete, packageId, versionPrefix, allowPrerelease, cancellationToken)).ToArray();
        var versions = await Task.WhenAll(versionTasks).ConfigureAwait(false);
        // sources may have the same versions, so we have to dedupe.
        return versions.SelectMany(v => v).Distinct().OrderDescending();
    }

    private async Task<IEnumerable<AutoCompleteResource>> GetAutocompleteAsync(PackageSource source, CancellationToken cancellationToken)
    {
        SourceRepository repository = GetSourceRepository(source);
        if (await repository.GetResourceAsync<AutoCompleteResource>(cancellationToken).ConfigureAwait(false) is var resource)
        {
            return [resource];
        }
        else return [];
    }

    // only exposed for testing
    internal static TimeSpan CliCompletionsTimeout { get; set; } = TimeSpan.FromMilliseconds(500);

    private async Task<IEnumerable<NuGetVersion>> GetPackageVersionsForSource(AutoCompleteResource autocomplete, PackageId packageId, string versionPrefix, bool allowPrerelease, CancellationToken cancellationToken)
    {
        try
        {
            var timeoutCts = new CancellationTokenSource(CliCompletionsTimeout);
            var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);
            // we use the NullLogger because we don't want to log to stdout for completions - they interfere with the completions mechanism of the shell program.
            return await autocomplete.VersionStartsWith(packageId.ToString(), versionPrefix: versionPrefix ?? "", includePrerelease: allowPrerelease, sourceCacheContext: _cacheSettings, log: NullLogger.Instance, token: linkedCts.Token);
        }
        catch (FatalProtocolException)  // this most often means that the source didn't actually have a SearchAutocompleteService
        {
            return [];
        }
        catch (Exception) // any errors (i.e. auth) should just be ignored for completions
        {
            return [];
        }
    }

    private static async Task<IEnumerable<string>> GetPackageIdsForSource(AutoCompleteResource autocomplete, PackageId packageId, bool allowPrerelease, CancellationToken cancellationToken)
    {
        try
        {
            var timeoutCts = new CancellationTokenSource(CliCompletionsTimeout);
            var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);
            // we use the NullLogger because we don't want to log to stdout for completions - they interfere with the completions mechanism of the shell program.
            return await autocomplete.IdStartsWith(packageId.ToString(), includePrerelease: allowPrerelease, log: NullLogger.Instance, token: linkedCts.Token);
        }
        catch (FatalProtocolException)  // this most often means that the source didn't actually have a SearchAutocompleteService
        {
            return [];
        }
        catch (Exception) // any errors (i.e. auth) should just be ignored for completions
        {
            return [];
        }
    }

    private SourceRepository GetSourceRepository(PackageSource source)
    {
        if (!_sourceRepositories.TryGetValue(source, out SourceRepository value))
        {
            value = Repository.Factory.GetCoreV3(source);
            _sourceRepositories.AddOrUpdate(source, _ => value, (_, _) => value);
        }

        return value;
    }
}
