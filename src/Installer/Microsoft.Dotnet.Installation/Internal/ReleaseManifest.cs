// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Net;
using Microsoft.Deployment.DotNet.Releases;
using Microsoft.Dotnet.Installation.Internal.Signing;

namespace Microsoft.Dotnet.Installation.Internal;

/// <summary>
/// Outcome of <see cref="ReleaseManifest.TryFindReleaseFile"/>.
/// </summary>
internal enum FindReleaseFileStatus
{
    /// <summary>The release was found and a matching archive for the platform exists.</summary>
    Found,

    /// <summary>The release exists in the manifest but has no archive for the requested RID/extension.</summary>
    NoMatchingFile,

    /// <summary>
    /// The release publishes artifacts for the requested RID, but none of them is a
    /// user-installable archive (no .tar.gz, and on Windows no .zip) — e.g. only .exe
    /// installers. User-actionable: choose a different version or install at the system level.
    /// </summary>
    NoUserInstallableArtifact,

    /// <summary>No product (major.minor) for the version was found in the manifest.</summary>
    ProductNotFound,

    /// <summary>The product was found, but the specific version is not listed under it.</summary>
    ReleaseNotFound,
}

/// <summary>
/// Result of looking up a release file in the manifest.
/// </summary>
internal readonly record struct FindReleaseFileResult(FindReleaseFileStatus Status, ReleaseFile? File)
{
    public static FindReleaseFileResult FromFile(ReleaseFile? file) =>
        new(file is null ? FindReleaseFileStatus.NoMatchingFile : FindReleaseFileStatus.Found, file);

    public static FindReleaseFileResult ProductNotFound { get; } = new(FindReleaseFileStatus.ProductNotFound, null);
    public static FindReleaseFileResult ReleaseNotFound { get; } = new(FindReleaseFileStatus.ReleaseNotFound, null);
    public static FindReleaseFileResult NoUserInstallableArtifact { get; } = new(FindReleaseFileStatus.NoUserInstallableArtifact, null);
}

/// <summary>
/// Handles downloading and parsing .NET release manifests to find the correct installer/archive for a given installation.
///
/// <para>
/// Use <see cref="Default"/> rather than constructing instances directly. Sharing a single
/// instance is what keeps signature verification at one verify per JSON per process —
/// distinct instances would each run their own download + verify and grow their own caches.
/// </para>
/// </summary>
internal class ReleaseManifest
{
    // Process-wide default. Lazy because TrustedRootsLoader / DefaultHttpClient construction
    // shouldn't run unless someone actually queries the manifest. ExecutionAndPublication is
    // the Lazy<T> default — guarantees single-instantiation under the orchestrator's
    // Parallel.ForEach without explicit locking.
    private static Lazy<ReleaseManifest> s_default = new(() => new ReleaseManifest());

    /// <summary>
    /// The process-wide <see cref="ReleaseManifest"/> shared by version resolution, the install
    /// orchestrator, and any other consumer. Using the same instance everywhere is what keeps
    /// signature verification at one verify per JSON per process.
    /// </summary>
    public static ReleaseManifest Default => s_default.Value;

    /// <summary>
    /// Test seam — replaces the process-wide instance with one backed by the supplied loader
    /// (typically a fake that reads fixtures from disk). Tests MUST call <see cref="ResetDefault"/>
    /// in teardown so subsequent tests get a clean instance.
    /// </summary>
    internal static void SetDefaultForTesting(ReleaseManifest replacement)
    {
        ArgumentNullException.ThrowIfNull(replacement);
        s_default = new Lazy<ReleaseManifest>(() => replacement);
    }

    /// <summary>Restores the production default. Call from test teardown.</summary>
    internal static void ResetDefault() =>
        s_default = new Lazy<ReleaseManifest>(() => new ReleaseManifest());

    // Lazy index: parallel PrepareInstall calls would otherwise race on _productCollection,
    // each kicking off an independent download + signature verification of releases-index.json.
    // ExecutionAndPublication (the Lazy<T> default) guarantees single-instantiation. Reset
    // when the underlying loader is replaced via the test seam.
    private readonly Lazy<ProductCollection> _productCollection;

    // Per-product release cache. Wrapping the value in Lazy<T> with ExecutionAndPublication
    // is required: ConcurrentDictionary.GetOrAdd does NOT guarantee single-invocation of the
    // value factory under concurrent access. Without Lazy<T>, two PrepareInstall threads asking
    // for the same channel could each download + verify the same JSON.
    private readonly ConcurrentDictionary<string, Lazy<ReadOnlyCollection<ProductRelease>?>> _releaseCache = new(StringComparer.Ordinal);

    // Lazy<T>'s default mode is ExecutionAndPublication, so the orchestrator's parallel
    // PrepareConcurrent calls cannot double-instantiate the loader.
    //
    // We don't dispose the loader explicitly: ReleaseManifest is reached via the static
    // Default singleton, so its lifetime is the process. The loader registers an
    // AppDomain.ProcessExit handler to remove its temp directory on normal shutdown, and
    // each verified JSON is deleted from disk in finally as soon as the deployment library
    // finishes parsing it (see SignedReleaseManifestLoader.GetVerified*). Windows does not
    // auto-purge %LOCALAPPDATA%\Temp, so without the ProcessExit hook the directory would
    // accumulate across runs.
    private readonly Lazy<SignedReleaseManifestLoader> _loader;

    public ReleaseManifest()
    {
        _loader = new Lazy<SignedReleaseManifestLoader>(() => new SignedReleaseManifestLoader(
            DefaultHttpClient.Instance,
            DefaultSignatureOptions.Instance,
            indexUrl: ProductCollection.ReleasesIndexDefaultUrl));
        // Method-group form satisfies IDE0200. The instance expression `_loader.Value` is
        // evaluated eagerly when the method group is bound (here in the constructor), which
        // forces the loader Lazy. That's fine: constructing SignedReleaseManifestLoader is
        // a cheap field-store; the expensive network + verify lives inside
        // GetVerifiedReleasesIndex, which still defers until _productCollection.Value fires.
        _productCollection = new Lazy<ProductCollection>(_loader.Value.GetVerifiedReleasesIndex);
    }

    /// <summary>
    /// Test seam — inject a fake loader (e.g. one that reads fixture JSON+sig from disk).
    /// </summary>
    internal ReleaseManifest(SignedReleaseManifestLoader loader)
    {
        ArgumentNullException.ThrowIfNull(loader);
        // Already-constructed value — use the value-taking Lazy ctor (publishes the value
        // directly, no factory). Satisfies IDE0200.
        _loader = new Lazy<SignedReleaseManifestLoader>(loader);
        _productCollection = new Lazy<ProductCollection>(_loader.Value.GetVerifiedReleasesIndex);
    }

    /// <summary>
    /// Attempts to find the appropriate release file for the given installation.
    /// Returns a <see cref="FindReleaseFileResult"/> indicating whether the
    /// product/release/file was found. Network and parse failures are still
    /// thrown as <see cref="DotnetInstallException"/>.
    /// </summary>
    public virtual FindReleaseFileResult TryFindReleaseFile(DotnetInstallRequest installRequest, ReleaseVersion resolvedVersion)
    {
        try
        {
            var releases = GetReleases(resolvedVersion.Major, resolvedVersion.Minor);
            if (releases is null)
            {
                return FindReleaseFileResult.ProductNotFound;
            }

            // Both direct major/minor lookup and index fallback route through GetReleases,
            // ensuring the per-channel JSON is signature-verified and process-cached before
            // its contents select an archive.
            var release = FindSpecificRelease(releases, resolvedVersion, installRequest.Component);
            if (release is null)
            {
                return FindReleaseFileResult.ReleaseNotFound;
            }
            return ResolveReleaseFile(release, installRequest);
        }
        catch (DotnetInstallException)
        {
            // Preserve signature-verification and other typed failures thrown from the signed
            // loader; the generic catch below would otherwise re-wrap them as Unknown.
            throw;
        }
        catch (HttpRequestException ex)
        {
            throw new DotnetInstallException(
                DotnetInstallErrorCode.ManifestFetchFailed,
                $"Failed to fetch release manifest: {ex.Message}",
                ex,
                version: resolvedVersion.ToString(),
                component: installRequest.Component.ToString());
        }
        catch (System.Text.Json.JsonException ex)
        {
            throw new DotnetInstallException(
                DotnetInstallErrorCode.ManifestParseFailed,
                $"Failed to parse release manifest: {ex.Message}",
                ex,
                version: resolvedVersion.ToString(),
                component: installRequest.Component.ToString());
        }
        catch (Exception ex)
        {
            throw new DotnetInstallException(
                DotnetInstallErrorCode.ReleaseLookupFailed,
                $"Failed to find an available release for install {installRequest}: {ex.Message}",
                ex,
                version: resolvedVersion.ToString(),
                component: installRequest.Component.ToString());
        }
    }

    /// <summary>
    /// Gets or loads the ProductCollection. Backed by a <see cref="Lazy{T}"/> so concurrent
    /// callers (the orchestrator's parallel PrepareInstall path) cannot race on the
    /// download + signature verify — ExecutionAndPublication mode guarantees one verify per
    /// process for the index JSON, matching the per-product cache contract below.
    /// TODO: Caching of the manifest or product collection after the program exits would be ideal.
    /// </summary>
    public virtual ProductCollection GetReleasesIndex() => _productCollection.Value;

    /// <summary>
    /// Returns releases for a product. Downloaded + signature-verified once per process per
    /// product, then served from <see cref="_releaseCache"/>. <see cref="Lazy{T}"/> guarantees the
    /// verify runs exactly once even under concurrent <see cref="GetReleases(Product)"/> calls.
    ///
    /// <para>
    /// On failure, the cache entry is removed so a retry within the same process gets a fresh
    /// attempt. Without this, <see cref="Lazy{T}"/>'s exception memoization would permanently
    /// block recovery from transient errors (503, network blips) for the rest of the process.
    /// </para>
    /// </summary>
    public virtual ReadOnlyCollection<ProductRelease> GetReleases(Product product)
    {
        ArgumentNullException.ThrowIfNull(product);
        ReadOnlyCollection<ProductRelease>? releases = GetCachedReleases(
            product.ProductVersion, () => _loader.Value.GetVerifiedReleases(product));
        // A concurrent numeric lookup may have cached "product not found" before this
        // caller supplied the Product. Use its signed URL rather than retrying that race.
        if (releases is null)
        {
            releases = _loader.Value.GetVerifiedReleases(product);
            _releaseCache.TryAdd(product.ProductVersion, new Lazy<ReadOnlyCollection<ProductRelease>?>(releases));
        }
        return releases;
    }

    /// <summary>
    /// Returns releases for a known major/minor product without loading the release index.
    /// A missing direct endpoint falls back through the signed index for compatibility with
    /// mirrors that do not expose the standard release-metadata directory layout.
    /// </summary>
    public virtual ReadOnlyCollection<ProductRelease>? GetReleases(int major, int minor)
    {
        string productVersion = $"{major}.{minor}";
        return GetCachedReleases(productVersion, () =>
        {
            try
            {
                return _loader.Value.GetVerifiedReleases(major, minor);
            }
            catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
            {
                Product? product = FindProduct(GetReleasesIndex(), productVersion);
                // null means the signed index confirms the product doesn't exist; ChannelVersionResolver may fall back
                // to unsigned daily builds only on this result, so never return null for other failures.
                return product is null ? null : _loader.Value.GetVerifiedReleases(product);
            }
        });
    }

    private ReadOnlyCollection<ProductRelease>? GetCachedReleases(
        string productVersion,
        Func<ReadOnlyCollection<ProductRelease>?> valueFactory)
    {
        var lazy = _releaseCache.GetOrAdd(productVersion, _ =>
            new Lazy<ReadOnlyCollection<ProductRelease>?>(
                valueFactory,
                LazyThreadSafetyMode.ExecutionAndPublication));
        try
        {
            ReadOnlyCollection<ProductRelease>? releases = lazy.Value;
            if (releases is null)
            {
                // The direct endpoint returned 404 and the signed index has no matching
                // product. Do not cache absence: a caller with a Product can still load it.
                _releaseCache.TryRemove(new KeyValuePair<string, Lazy<ReadOnlyCollection<ProductRelease>?>>(productVersion, lazy));
            }
            return releases;
        }
        catch
        {
            // Atomic compare-and-remove: only remove the failed Lazy, not a replacement another
            // thread may have installed after observing the same failure.
            _releaseCache.TryRemove(new KeyValuePair<string, Lazy<ReadOnlyCollection<ProductRelease>?>>(productVersion, lazy));
            throw;
        }
    }

    /// <summary>
    /// Finds the product matching a major/minor product-version identifier.
    /// </summary>
    private static Product? FindProduct(ProductCollection productCollection, string productVersion) =>
        productCollection.FirstOrDefault(p => p.ProductVersion == productVersion);

    /// <summary>
    /// Determines whether a runtime component's display name matches the requested install component type.
    /// This is used to filter <see cref="ProductRelease.Runtimes"/> to find the correct component.
    /// </summary>
    /// <remarks>
    /// Known component names from the releases library:
    /// - ".NET Core Runtime" or ".NET Runtime" for the base runtime
    /// - "ASP.NET Core Runtime" for ASP.NET Core
    /// - "Desktop Runtime" for Windows Desktop
    /// The filters must be specific enough that ordering of Runtimes does not affect which component is selected.
    /// </remarks>
    internal static bool IsMatchingRuntimeComponent(string componentName, InstallComponent component)
    {
        return component switch
        {
            InstallComponent.ASPNETCore => componentName.Contains("ASP", StringComparison.OrdinalIgnoreCase),
            InstallComponent.WindowsDesktop => componentName.Contains("Desktop", StringComparison.OrdinalIgnoreCase),
            _ => !componentName.Contains("ASP.NET", StringComparison.OrdinalIgnoreCase) &&
                 (componentName.Contains(".NET Runtime", StringComparison.OrdinalIgnoreCase) ||
                  componentName.Contains(".NET Core Runtime", StringComparison.OrdinalIgnoreCase)),
        };
    }

    /// <summary>
    /// Finds the component with the requested version in manifest order.
    /// </summary>
    internal static ReleaseComponent? FindSpecificRelease(
        IEnumerable<ProductRelease>? releases, ReleaseVersion resolvedVersion, InstallComponent component)
        => FindRelease(releases, component, version => version.Equals(resolvedVersion));

    /// <summary>
    /// Finds the first matching component in manifest order.
    /// </summary>
    internal static ReleaseComponent? FindLatestRelease(IEnumerable<ProductRelease>? releases, InstallComponent component)
        => FindRelease(releases, component, _ => true);

    private static ReleaseComponent? FindRelease(
        IEnumerable<ProductRelease>? releases, InstallComponent component, Func<ReleaseVersion, bool> matchesVersion)
    {
        if (releases is null)
        {
            return null;
        }

        foreach (var release in releases)
        {
            if (component == InstallComponent.SDK)
            {
                foreach (var sdk in release.Sdks)
                {
                    if (matchesVersion(sdk.Version))
                    {
                        return sdk;
                    }
                }
            }
            else
            {
                foreach (var runtime in release.Runtimes.Where(r => IsMatchingRuntimeComponent(r.Name, component)))
                {
                    if (matchesVersion(runtime.Version))
                    {
                        return runtime;
                    }
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Finds the matching file in the release for the given installation requirements and
    /// classifies the result. When no user-installable archive exists, distinguishes between
    /// a platform that has no files at all (<see cref="FindReleaseFileStatus.NoMatchingFile"/>)
    /// and one that publishes only non-installable artifacts such as .exe installers
    /// (<see cref="FindReleaseFileStatus.NoUserInstallableArtifact"/>). For
    /// <see cref="InstallMechanism.WindowsInstallerBundle"/> requests the component's .exe installer
    /// bundle is selected instead of an archive.
    /// </summary>
    /// <remarks>
    /// Some components (notably ASP.NET Core) include both regular and composite (AOT) archives
    /// with the same RID and extension. Composite archives contain "composite" in the file name
    /// and are filtered out to avoid selecting the wrong archive.
    /// </remarks>
    internal static FindReleaseFileResult ResolveReleaseFile(ReleaseComponent release, DotnetInstallRequest installRequest)
    {
        var rid = DotnetupUtilities.GetRuntimeIdentifier(installRequest.InstallRoot.Architecture);

        var ridFiles = release.Files
             .Where(f => f.Rid == rid) // TODO: Do we support musl here?
             .Where(f => !IsCompositeArchive(f.Name))
             .Where(f => !IsApphostPackArchive(f.Name))
             .ToList();

        var match = installRequest.Options.InstallMechanism == InstallMechanism.WindowsInstallerBundle
            ? SelectInstallerBundle(ridFiles, installRequest.Component)
            : SelectInstallableArchive(ridFiles);
        if (match is not null)
        {
            return FindReleaseFileResult.FromFile(match);
        }

        // No extractable archive (.tar.gz, or .zip on Windows). If the release lists files for
        // this RID anyway (e.g. older Windows Desktop Runtime releases shipped only .exe
        // installers), the platform is supported but there's nothing dotnetup can install at the
        // user level — a user-actionable condition. Otherwise the platform genuinely has no files.
        return ClassifyArchiveMiss(ridFiles.Select(f => f.Name));
    }

    /// <summary>
    /// Selects the user-installable archive for the platform, preferring .tar.gz and falling
    /// back to .zip on Windows (older .NET versions may not publish a Windows tar.gz). Returns
    /// <c>null</c> when no installable archive is present.
    /// </summary>
    private static ReleaseFile? SelectInstallableArchive(IReadOnlyList<ReleaseFile> ridFiles)
    {
        var tarGz = ridFiles.FirstOrDefault(f => f.Name.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase));
        if (tarGz is not null)
        {
            return tarGz;
        }

        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            return ridFiles.FirstOrDefault(f => f.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase));
        }

        return null;
    }

    /// <summary>
    /// Selects the component's Windows installer bundle (.exe). Bundles are Windows-only, so
    /// returns <c>null</c> on other platforms.
    /// </summary>
    private static ReleaseFile? SelectInstallerBundle(IReadOnlyList<ReleaseFile> ridFiles, InstallComponent component)
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            return null;
        }

        return ridFiles.FirstOrDefault(f => IsInstallerBundleFor(f.Name, component));
    }

    /// <summary>
    /// Determines whether a release file name is the Windows installer bundle for the component,
    /// e.g. <c>dotnet-sdk-win-x64.exe</c>. Requiring the component's own archive prefix excludes
    /// other installers listed alongside it, such as the ASP.NET Core hosting bundle
    /// (<c>dotnet-hosting-win.exe</c>).
    /// </summary>
    internal static bool IsInstallerBundleFor(string fileName, InstallComponent component)
    {
        return fileName.StartsWith(BlobFeedUrlBuilder.GetArchivePrefix(component) + "-", StringComparison.OrdinalIgnoreCase)
            && fileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Classifies a release that has no user-installable archive for the platform. Called only
    /// after <see cref="SelectInstallableArchive"/> returns <c>null</c>. When the release still
    /// lists artifacts for the RID, the miss is user-actionable
    /// (<see cref="FindReleaseFileStatus.NoUserInstallableArtifact"/>); otherwise the platform
    /// has no files at all (<see cref="FindReleaseFileStatus.NoMatchingFile"/>).
    /// </summary>
    internal static FindReleaseFileResult ClassifyArchiveMiss(IEnumerable<string> ridFileNames)
    {
        return ridFileNames.Any()
            ? FindReleaseFileResult.NoUserInstallableArtifact
            : FindReleaseFileResult.FromFile(null);
    }

    /// <summary>
    /// Determines whether a release file name refers to a composite (AOT) archive.
    /// Composite archives such as "aspnetcore-runtime-composite-linux-x64.tar.gz"
    /// should not be selected for standard installs.
    /// </summary>
    internal static bool IsCompositeArchive(string fileName)
    {
        return fileName.Contains("composite", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Determines whether a release file name refers to an apphost-pack archive.
    /// Apphost packs (e.g. "dotnet-apphost-pack-win-x64.zip") contain only NuGet packs
    /// and are not the actual runtime/SDK archives that should be installed.
    /// </summary>
    internal static bool IsApphostPackArchive(string fileName)
    {
        return fileName.Contains("apphost-pack", StringComparison.OrdinalIgnoreCase);
    }
}
