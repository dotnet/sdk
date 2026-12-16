// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using Microsoft.Deployment.DotNet.Releases;
using Microsoft.Dotnet.Installation.Internal;

namespace Microsoft.DotNet.Tools.Bootstrapper.WindowsInstaller;

/// <summary>
/// Installs a .NET component by downloading its official Windows installer bundle (.exe), verifying it,
/// and running it. The bundle owns the destination (the shared Program Files folder), so dotnetup
/// lays down no files itself and tracks no subcomponents.
/// </summary>
internal sealed class WindowsBundleArtifact : IInstallArtifact
{
    /// <summary>Per-machine install with progress UI that never restarts the computer.</summary>
    internal static IReadOnlyList<string> InstallArguments { get; } = ["/install", "/passive", "/norestart"];

    /// <summary>Repair with progress UI that never restarts the computer.</summary>
    internal static IReadOnlyList<string> RepairArguments { get; } = ["/repair", "/passive", "/norestart"];

    private readonly DotnetInstallRequest _request;
    private readonly ReleaseVersion _version;
    private readonly IArtifactDownloader _downloader;
    private readonly IInstallerSignatureVerifier _signatureVerifier;
    private readonly IBundleProcessRunner _processRunner;
    private readonly ExtractorProgressTracker _progress;
    private readonly InstallBatchContext _batchContext;
    private readonly TextWriter _notices;
    private VerifiedDownload? _download;
    private IProgressTask? _installTask;

    // Denies write and delete access from the moment the bundle is verified until this artifact is
    // disposed, so the file that was verified is the file that runs.
    private FileStream? _lockedBundle;

    public WindowsBundleArtifact(
        DotnetInstallRequest request,
        ReleaseVersion version,
        InstallBatchContext batchContext,
        IArtifactDownloader? downloader = null,
        IInstallerSignatureVerifier? signatureVerifier = null,
        IBundleProcessRunner? processRunner = null,
        TextWriter? notices = null,
        ReleaseManifest? releaseManifest = null,
        DotnetupPolicy? policy = null)
    {
        // Installer bundles are only trusted through the signed releases.json manifest.
        _request = request with { Options = request.Options with { RequireReleasesJsonSignature = true } };
        _version = version;
        _signatureVerifier = signatureVerifier ?? CreateDefaultSignatureVerifier();
        _processRunner = processRunner ?? new BundleProcessRunner();
        _notices = notices ?? Console.Error;
        _batchContext = batchContext;
        _progress = new ExtractorProgressTracker(batchContext.Reporter, request.Component, version.ToString());

        ScratchDirectory = Directory.CreateTempSubdirectory().FullName;
        _downloader = downloader ?? new DotnetDownloader(releaseManifest ?? ReleaseManifest.Default, policy: policy);
    }

    /// <summary>
    /// Download directory for the bundle. Exposed for testing. The lock taken in <see cref="Prepare"/> protects the
    /// bundle itself until installation finishes.
    /// </summary>
    internal string ScratchDirectory { get; }

    /// <summary>The downloaded bundle path once <see cref="Prepare"/> has completed. Exposed for testing.</summary>
    internal string? BundlePath => _download?.Path;

    public bool RequiresPostInstallValidation { get; private set; } = true;

    public ReleaseVersion? ProductVersion => _download?.ProductVersion;

    public IReadOnlyList<string> ExtractedSubcomponents => [];

    public long? DownloadedBytes { get; private set; }

    public int? InstallerExitCode { get; private set; }

    public void Prepare()
    {
        var (reporter, downloadTask) = _progress.BeginDownload();
        // ScratchDirectory is unique to this artifact, so neither this name nor the bundle's published name can collide.
        string basePath = Path.Combine(ScratchDirectory, BlobFeedUrlBuilder.GetArchiveFileName(
            _request.Component, _version, DotnetupUtilities.GetRuntimeIdentifier(_request.InstallRoot.Architecture), extension: string.Empty));
        VerifiedDownload download = Download(basePath, reporter);
        EnsureInstallerExtension(download.Path);
        download = RenameToOriginalFileName(download);

        FileStream lockedBundle = OpenLocked(download.Path);
        try
        {
            EnsureMatchesVerifiedHash(lockedBundle, download.ExpectedHash);
        }
        catch
        {
            lockedBundle.Dispose();
            throw;
        }

        _lockedBundle = lockedBundle;
        _download = download;
        DownloadedBytes = lockedBundle.Length;
        _progress.CompleteDownload(downloadTask, download.Path);
    }

    public void Commit()
    {
        VerifiedDownload download = _download ?? throw new InvalidOperationException("Prepare() must be called before Commit().");
        var installTask = _progress.BeginExtraction();

        EnsureMicrosoftAuthenticodeSignature(download);
        HandleExitCode(RunInstaller(download.Path, InstallArguments));

        _installTask = installTask;
    }

    public void CompleteCommitProgress()
    {
        // Set only after a successful Commit; validation and repair run before the row shows as installed.
        if (_installTask is { } installTask)
        {
            _progress.CompleteExtraction(installTask);
        }
    }

    /// <summary>
    /// Runs the same verified bundle with <c>/repair</c>. The bundle reports success without writing files when
    /// Windows Installer already has its packages registered (for example, by Visual Studio) but the files were
    /// deleted; a repair restores them. The bundle must still be present, so this runs before disposal.
    /// </summary>
    public bool TryRepair()
    {
        // Honor Ctrl+C from the install: start no further installers once the user asked to cancel.
        if (_download is not VerifiedDownload download || _batchContext.IsCancellationRequested)
        {
            return false;
        }

        _notices.WriteLine(Format(Strings.WindowsInstallerRepairingMissingFiles, Describe()));
        HandleExitCode(RunInstaller(download.Path, RepairArguments));
        return true;
    }

    public void Dispose()
    {
        _lockedBundle?.Dispose();
        _lockedBundle = null;
        try
        {
            if (Directory.Exists(ScratchDirectory))
            {
                Directory.Delete(ScratchDirectory, recursive: true);
            }
        }
        catch
        {
        }
    }

    private static IInstallerSignatureVerifier CreateDefaultSignatureVerifier() =>
        OperatingSystem.IsWindowsVersionAtLeast(5, 1, 2600)
            ? new AuthenticodeInstallerSignatureVerifier()
            : UnsupportedPlatformInstallerSignatureVerifier.Instance;

    private VerifiedDownload Download(string basePath, IProgress<DownloadProgress>? reporter)
    {
        try
        {
            return _downloader.DownloadVerifiedArtifact(_request, _version, basePath, reporter);
        }
        catch (DotnetInstallException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw CreateException(
                DotnetInstallErrorCode.DownloadFailed,
                Format(Strings.WindowsInstallerDownloadFailed, _version, ex.Message),
                ex);
        }
    }

    private FileStream OpenLocked(string bundlePath)
    {
        try
        {
            return new FileStream(bundlePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw CreateException(
                DotnetInstallErrorCode.InstallerFailed,
                Format(Strings.WindowsInstallerOpenFailed, Describe(), ex.Message),
                ex);
        }
    }

    private void EnsureInstallerExtension(string bundlePath)
    {
        if (!bundlePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            throw CreateException(
                DotnetInstallErrorCode.WrongInstallerFileExtension,
                Format(Strings.WindowsInstallerWrongFileExtension, Describe(), Path.GetFileName(bundlePath)));
        }
    }

    /// <summary>
    /// Renames the bundle to the file name it was published under, which the installer keeps in the Package Cache.
    /// The name comes from the bundle's own version resource rather than the download URL or the requested version.
    /// The bundle is re-hashed after it is locked, so a file swapped before the rename is still rejected.
    /// </summary>
    private static VerifiedDownload RenameToOriginalFileName(VerifiedDownload download)
    {
        string? originalFileName = GetOriginalFileName(download.Path);
        if (originalFileName is null || string.Equals(originalFileName, Path.GetFileName(download.Path), StringComparison.OrdinalIgnoreCase))
        {
            return download;
        }

        string renamedPath = Path.Combine(Path.GetDirectoryName(download.Path)!, originalFileName);
        try
        {
            File.Move(download.Path, renamedPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return download;
        }

        return download with { Path = renamedPath };
    }

    /// <summary>
    /// Returns the OriginalFilename from the bundle's version resource when it is a plain installer file name, or null otherwise.
    /// </summary>
    private static string? GetOriginalFileName(string bundlePath)
    {
        string? originalFileName = FileVersionInfo.GetVersionInfo(bundlePath).OriginalFilename;
        return IsPlainInstallerFileName(originalFileName) ? originalFileName : null;
    }

    /// <summary>
    /// Returns whether <paramref name="fileName"/> is a plain .exe file name with no directory. Bundles set OriginalFilename
    /// to their published name, but other executables can set descriptions such as ".NET Host".
    /// </summary>
    internal static bool IsPlainInstallerFileName([NotNullWhen(true)] string? fileName) =>
        !string.IsNullOrWhiteSpace(fileName)
            && fileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            && fileName == Path.GetFileName(fileName)
            && fileName.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;

    /// <summary>
    /// Re-hashes the bundle through the locked handle and compares it with the hash the downloader verified,
    /// so a file swapped on disk after the download (in the scratch directory or the hard-linked download
    /// cache) is rejected.
    /// </summary>
    private void EnsureMatchesVerifiedHash(FileStream lockedBundle, string expectedHash)
    {
        if (!DotnetDownloader.IsAcceptedArtifactHash(ComputeHash(lockedBundle), expectedHash))
        {
            throw CreateException(
                DotnetInstallErrorCode.HashMismatch,
                Format(Strings.WindowsInstallerHashMismatch, Describe()));
        }
    }

    private void EnsureMicrosoftAuthenticodeSignature(VerifiedDownload download)
    {
        InstallerSignatureResult result = _signatureVerifier.Verify(download.Path);
        if (result.IsTrusted)
        {
            return;
        }

        throw CreateException(
            DotnetInstallErrorCode.SignatureVerificationFailed,
            Format(Strings.WindowsInstallerSignatureVerificationFailed, Describe(), result.FailureReason));
    }

    private int RunInstaller(string bundlePath, IReadOnlyList<string> arguments)
    {
        try
        {
            return _processRunner.Run(bundlePath, arguments, _batchContext.RequestCancellation);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException or PlatformNotSupportedException)
        {
            throw CreateException(
                DotnetInstallErrorCode.ProcessStartFailed,
                Format(Strings.WindowsInstallerProcessStartFailed, Describe(), ex.Message),
                ex);
        }
    }

    private void HandleExitCode(int exitCode)
    {
        BundleExitOutcome outcome = BundleExitCodes.Classify(exitCode);
        if (outcome == BundleExitOutcome.Success)
        {
            InstallerExitCode = exitCode;
            return;
        }

        if (outcome == BundleExitOutcome.SuccessRestartRequired)
        {
            InstallerExitCode = exitCode;
            RequiresPostInstallValidation = false;
            _notices.WriteLine(Format(Strings.WindowsInstallerRestartRequired, Describe()));
            return;
        }

        if (outcome == BundleExitOutcome.SuccessRestartInitiated)
        {
            InstallerExitCode = exitCode;
            RequiresPostInstallValidation = false;
            _notices.WriteLine(Format(Strings.WindowsInstallerRestartInitiated, Describe()));
            return;
        }

        throw CreateExitCodeException(outcome, exitCode);
    }

    private InstallerExitCodeException CreateExitCodeException(BundleExitOutcome outcome, int exitCode)
    {
        (DotnetInstallErrorCode errorCode, string message) = outcome switch
        {
            BundleExitOutcome.Cancelled => (
                DotnetInstallErrorCode.OperationCancelled,
                Format(Strings.WindowsInstallerCancelled, Describe(), exitCode)),
            BundleExitOutcome.Busy => (
                DotnetInstallErrorCode.InstallerBusy,
                Format(Strings.WindowsInstallerBusy, exitCode)),
            BundleExitOutcome.ElevationRequired => (
                DotnetInstallErrorCode.InstallerFailed,
                Format(Strings.WindowsInstallerElevationRequired, Describe(), exitCode)),
            BundleExitOutcome.NewerVersionInstalled => (
                DotnetInstallErrorCode.NewerVersionInstalled,
                Format(Strings.WindowsInstallerNewerVersionInstalledExitCode, Describe(), exitCode)),
            _ => (
                DotnetInstallErrorCode.InstallerFailed,
                Format(Strings.WindowsInstallerFailed, Describe(), exitCode, exitCode)),
        };

        return new InstallerExitCodeException(errorCode, message, exitCode, _version.ToString(), _request.Component.ToString());
    }

    private string Describe() => $"{_request.Component.GetDisplayName()} {_version}";

    private static string Format(string format, params object?[] args) =>
        string.Format(CultureInfo.CurrentCulture, format, args);

    private DotnetInstallException CreateException(DotnetInstallErrorCode errorCode, string message, Exception? innerException = null) =>
        innerException is null
            ? new(errorCode, message, version: _version.ToString(), component: _request.Component.ToString())
            : new(errorCode, message, innerException, version: _version.ToString(), component: _request.Component.ToString());

    private static string ComputeHash(Stream stream)
    {
        stream.Position = 0;
        return Convert.ToHexStringLower(SHA512.HashData(stream));
    }
}
