// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.Deployment.DotNet.Releases;

namespace Microsoft.Dotnet.Installation.Internal;

/// <summary>
/// A downloadable unit of installation. <see cref="Prepare"/> acquires the artifact (downloads may run
/// concurrently) and <see cref="Commit"/> lays it down on the machine (commits run sequentially).
/// </summary>
internal interface IInstallArtifact : IDisposable
{
    /// <summary>Downloads and verifies the artifact without modifying the installation.</summary>
    void Prepare();

    /// <summary>Installs the prepared artifact. <see cref="Prepare"/> must have completed first.</summary>
    void Commit();

    /// <summary>
    /// Whether the installed payload should be validated after <see cref="Commit"/> returns.
    /// </summary>
    bool RequiresPostInstallValidation { get; }

    /// <summary>The payload's on-disk version, when it differs from the requested build identity.</summary>
    ReleaseVersion? ProductVersion => null;

    /// <summary>The subcomponents laid down by the last <see cref="Commit"/> call, for manifest tracking.</summary>
    IReadOnlyList<string> ExtractedSubcomponents { get; }

    /// <summary>Size of the downloaded file once <see cref="Prepare"/> has completed, if known.</summary>
    long? DownloadedBytes => null;

    /// <summary>Exit code of the last successful native installer run, for artifacts that run one.</summary>
    int? InstallerExitCode => null;

    /// <summary>
    /// Throws when an existing folder the artifact would install into holds a different build, since installing keeps existing folders.
    /// </summary>
    void ThrowIfExistingLayoutDiffers() { }

    /// <summary>
    /// Repairs a committed artifact whose files are missing after <see cref="Commit"/> reported success.
    /// Returns <c>false</c> when the artifact cannot be repaired.
    /// </summary>
    bool TryRepair() => false;

    /// <summary>Marks the commit's progress complete once the installed payload has been validated.</summary>
    void CompleteCommitProgress() { }
}
