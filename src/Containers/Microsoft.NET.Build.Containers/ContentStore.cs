// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.NET.Build.Containers.Resources;
using OrasProject.Oras.Oci;

namespace Microsoft.NET.Build.Containers;

internal static class ContentStore
{
    private static readonly ConcurrentDictionary<string, byte> s_sweptStagingDirectories = new();
    private const string StagingDirectoryName = "tmp";

    public static string ArtifactRoot { get; set; } = EnsureCacheDirectory();
    public static string ContentRoot
    {
        get
        {
            string contentPath = Path.Join(ArtifactRoot, "Content");
            CreateCacheDirectory(contentPath);
            return contentPath;
        }
    }

    public static string TempPath { get; } = Directory.CreateTempSubdirectory().FullName;

    public static string PathForDescriptor(Descriptor descriptor, string? contentRoot = null)
    {
        string digestString = descriptor.Digest;
        string digestValue = DigestUtils.GetEncoded(digestString);

        string extension = descriptor.MediaType switch
        {
            "application/vnd.docker.image.rootfs.diff.tar.gzip"
            or "application/vnd.oci.image.layer.v1.tar+gzip"
            or "application/vnd.docker.image.rootfs.foreign.diff.tar.gzip"
                => ".tar.gz",
            "application/vnd.docker.image.rootfs.diff.tar"
            or "application/vnd.oci.image.layer.v1.tar"
                => ".tar",
            _ => throw new ArgumentException(Resource.FormatString(nameof(Strings.UnrecognizedMediaType), descriptor.MediaType))
        };

        string descriptorPath = Path.Combine(contentRoot ?? ContentRoot, digestValue) + extension;
        return descriptorPath;
    }

    internal static void CommitBlob(string temporaryPath, string destinationPath, string digest, CancellationToken cancellationToken = default,
        Action? onSharingViolation = null, TimeSpan? retryTimeout = null)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporaryPath, destinationPath, overwrite: true);
        }
        catch (Exception ex) when ((ex is IOException or UnauthorizedAccessException) && File.Exists(destinationPath))
        {
            // Another publisher may have committed this content while a Windows reader holds it open.
            // Only accept that winner after verifying the complete content.
            using FileStream stream = OpenCommittedBlob(destinationPath, cancellationToken, onSharingViolation, retryTimeout ?? TimeSpan.FromSeconds(1));
            using System.Security.Cryptography.IncrementalHash hash = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
            byte[] buffer = new byte[81920];
            int read;
            while ((read = stream.Read(buffer, 0, buffer.Length)) != 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                hash.AppendData(buffer, 0, read);
            }
            cancellationToken.ThrowIfCancellationRequested();
            byte[] actual = hash.GetHashAndReset();
            InvalidDigestException.ThrowIfMismatched(DigestUtils.GetEncodedValue(digest), actual);
        }
        finally
        {
            File.Delete(temporaryPath);
        }
    }

    private static FileStream OpenCommittedBlob(string path, CancellationToken cancellationToken, Action? onSharingViolation, TimeSpan retryTimeout)
    {
        long started = Stopwatch.GetTimestamp();
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                return File.OpenRead(path);
            }
            catch (IOException error) when (OperatingSystem.IsWindows()
                && error.HResult == unchecked((int)0x80070020)
                && Stopwatch.GetElapsedTime(started) < retryTimeout)
            {
                // A competing atomic replacement can briefly deny read handles too.
                // Retry only that sharing violation; a permanently locked file still fails.
                onSharingViolation?.Invoke();
                onSharingViolation = null;
                cancellationToken.WaitHandle.WaitOne(10);
            }
        }
    }

    internal static string GetBlobTemporaryPath(string? contentRoot = null)
    {
        string directory = Path.GetFullPath(Path.Combine(contentRoot ?? ContentRoot, StagingDirectoryName, Environment.MachineName));
        CreateCacheDirectory(directory);
        if (s_sweptStagingDirectories.TryAdd(directory, 0))
        {
            SweepStaleStagingFiles(directory);
        }
        return Path.Combine(directory, $"{Environment.ProcessId}-{Guid.NewGuid():N}.tmp");
    }

    private static void SweepStaleStagingFiles(string directory)
    {
        DateTime cutoff = DateTime.UtcNow.AddDays(-1);
        try
        {
            foreach (string path in Directory.EnumerateFiles(directory, "*.tmp"))
            {
                string name = Path.GetFileNameWithoutExtension(path);
                int separator = name.IndexOf('-');
                if (separator <= 0 || !int.TryParse(name.AsSpan(0, separator), out int processId) || processId <= 0
                    || !Guid.TryParseExact(name.AsSpan(separator + 1), "N", out _))
                {
                    continue;
                }

                try
                {
                    if (File.GetLastWriteTimeUtc(path) < cutoff && !IsProcessRunning(processId))
                    {
                        File.Delete(path);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Cleanup is best effort. A concurrent sweep may have removed the file.
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Staging should continue when the sweep cannot enumerate the directory.
        }
    }

    private static bool IsProcessRunning(int processId)
    {
        try
        {
            using Process process = Process.GetProcessById(processId);
            return !process.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // Leave the file alone if the owning process cannot be inspected.
            return true;
        }
    }

    public static string GetTempFile() => Path.Join(TempPath, Path.GetRandomFileName());

    /// <summary>
    /// Gets the path to the user cache directory for SDK container builds, creating it if it does
    /// not already exist.
    /// </summary>
    private static string EnsureCacheDirectory()
    {
        string userCacheDir = GetUserCacheDirectoryPath();
        CreateCacheDirectory(userCacheDir);

        string dotnetCacheDir = Path.Join(userCacheDir, "dotnet");
        CreateCacheDirectory(dotnetCacheDir);

        string containersCacheDir = Path.Join(dotnetCacheDir, "Containers");
        CreateCacheDirectory(containersCacheDir);

        return containersCacheDir;
    }

    /// <summary>
    /// Creates a cache directory with user-scoped permissions based on the OS.
    /// </summary>
    /// <remarks>
    /// Permissions are only set for the leaf directory. The caller is expected to handle
    /// permissions for intermediate directories.
    /// </remarks>
    private static void CreateCacheDirectory(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(path);
        }
        else
        {
            // Per XDG_CACHE_HOME spec: if the cache directory doesn't exist, try to create it with
            // permissions 0700. If it already exists, don't try to change the permissions.
            // See https://specifications.freedesktop.org/basedir/latest/#referencing
            Directory.CreateDirectory(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    /// <summary>
    /// Gets the user-scoped cache directory, accounting for OS differences.
    /// </summary>
    private static string GetUserCacheDirectoryPath()
    {
        if (OperatingSystem.IsLinux())
        {
            // See "XDG Base Directory Specification":
            // https://specifications.freedesktop.org/basedir/latest/
            string? xdgCacheHome = Environment.GetEnvironmentVariable("XDG_CACHE_HOME");
            if (!string.IsNullOrEmpty(xdgCacheHome) && Path.IsPathFullyQualified(xdgCacheHome))
            {
                return xdgCacheHome;
            }

            // From the spec, if XDG_CACHE_HOME is not set then fall back to ~/.cache
            string userHomeDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return Path.Join(userHomeDirectory, ".cache");
        }

        if (OperatingSystem.IsMacOS())
        {
            // See "macOS Library Directory Details":
            // https://developer.apple.com/library/archive/documentation/FileManagement/Conceptual/FileSystemProgrammingGuide/MacOSXDirectories/MacOSXDirectories.html
            string userHomeDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return Path.Join(userHomeDirectory, "Library", "Caches");
        }

        // On other platforms, use the local application data folder.
        string localAppData = Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolderOption.DoNotVerify);

        return localAppData;
    }
}
