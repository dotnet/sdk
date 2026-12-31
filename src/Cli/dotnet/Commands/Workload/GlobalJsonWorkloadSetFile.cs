// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#nullable disable

using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.NET.Sdk.WorkloadManifestReader;

namespace Microsoft.DotNet.Cli.Commands.Workload;

/// <param name="getDriveType">
///  Returns the <see cref="DriveType"/> of a Windows drive root such as <c>C:\</c>. Defaults to
///  <see cref="DriveInfo.DriveType"/>; tests can replace it to simulate mapped network drives.
/// </param>
internal class GlobalJsonWorkloadSetsFile(SdkFeatureBand sdkFeatureBand, string dotnetDir, Func<string, DriveType> getDriveType = null)
{
    private readonly Func<string, DriveType> _getDriveType = getDriveType ?? (root => new DriveInfo(root).DriveType);

    public string Path { get; } = System.IO.Path.Combine(WorkloadInstallType.GetInstallStateFolder(sdkFeatureBand, dotnetDir), "globaljsonworkloadsets.json");

    public void RecordWorkloadSetInGlobalJson(string globalJsonPath, string workloadSetVersion)
    {
        //  Create install state folder if needed
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path));

        using (var fileStream = File.Open(Path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            Dictionary<string, string> globalJsonWorkloadSetVersions;
            if (fileStream.Length > 0)
            {
                globalJsonWorkloadSetVersions = JsonSerializer.Deserialize(fileStream, GlobalJsonWorkloadSetsJsonSerializerContext.Default.DictionaryStringString);
            }
            else
            {
                globalJsonWorkloadSetVersions = [];
            }
            globalJsonWorkloadSetVersions[globalJsonPath] = workloadSetVersion;
            fileStream.SetLength(0);
            JsonSerializer.Serialize(fileStream, globalJsonWorkloadSetVersions, GlobalJsonWorkloadSetsJsonSerializerContext.Default.DictionaryStringString);
        }
    }

    /// <param name="accessTrackedPaths">
    /// Runs inspection and reading exactly once, synchronously, under the caller's identity.
    /// Null uses the current identity. The MSI broker supplies its pipe-client impersonation scope.
    /// </param>
    public Dictionary<string, string> GetGlobalJsonWorkloadSetVersions(Action<Action> accessTrackedPaths = null)
    {
        //  If the file doesn't exist, we don't need to create it
        FileStream OpenFile()
        {
            try
            {
                return File.Open(Path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            }
            catch (FileNotFoundException)
            {
                return null;
            }
            catch (DirectoryNotFoundException)
            {
                return null;
            }
        }

        using (var fileStream = OpenFile())
        {
            if (fileStream == null)
            {
                return [];
            }

            var globalJsonWorkloadSetVersions = JsonSerializer.Deserialize(fileStream, GlobalJsonWorkloadSetsJsonSerializerContext.Default.DictionaryStringString);

            bool updated = false;

            void ReadTrackedPaths()
            {
                foreach (var globalJsonPath in globalJsonWorkloadSetVersions.Keys)
                {
                    if (!ResolvesToLocalPath(globalJsonPath, _getDriveType, GetLinkTarget))
                    {
                        throw new InvalidDataException(string.Format(CliCommandStrings.WorkloadSetGlobalJsonPathNotLocal, Path, globalJsonPath));
                    }
                }

                //  Create copy of dictionary for iteration so we can modify the original in the loop
                foreach (var kvp in new Dictionary<string, string>(globalJsonWorkloadSetVersions))
                {
                    var updatedVersion = GetWorkloadVersionFromGlobalJson(kvp.Key);
                    //  If the version in global.json has changed, we remove it from the GC root file rather than updating it.
                    //  This avoids having workload sets in the GC Root file which may not be installed, which makes
                    //  garbage collection easier
                    if (updatedVersion == null || updatedVersion != kvp.Value)
                    {
                        updated = true;
                        globalJsonWorkloadSetVersions.Remove(kvp.Key);
                    }
                }
            }

            // A directory can be replaced between inspections or before the read. In the MSI broker, keep all
            // tracked-path access under the pipe client's identity, not just validation. The GC-roots file stays
            // open outside impersonation so machine-owned state is read and updated with the server's permissions.
            if (accessTrackedPaths == null)
            {
                ReadTrackedPaths();
            }
            else
            {
                accessTrackedPaths(ReadTrackedPaths);
            }

            if (updated)
            {
                fileStream.SetLength(0);
                JsonSerializer.Serialize(fileStream, globalJsonWorkloadSetVersions, GlobalJsonWorkloadSetsJsonSerializerContext.Default.DictionaryStringString);
            }

            return globalJsonWorkloadSetVersions;
        }
    }

    /// <summary>
    ///  Determines whether <paramref name="path"/> is a fully qualified path on a local drive. On Windows only
    ///  drive-letter paths (for example <c>C:\repo\global.json</c>) on a non-network drive are accepted, which
    ///  excludes UNC, WebDAV, device (<c>\\?\</c>, <c>\\.\</c>), relative, drive-relative, and root-relative paths.
    ///  On other platforms the path must be absolute.
    /// </summary>
    internal static bool IsLocalFullyQualifiedPath(string path, Func<string, DriveType> getDriveType)
    {
        if (string.IsNullOrEmpty(path) || path.Contains('\0'))
        {
            return false;
        }

        if (!OperatingSystem.IsWindows())
        {
            return path[0] == '/';
        }

        //  Require "X:\" or "X:/". A colon anywhere else denotes a URI scheme or an alternate data stream.
        if (path.Length < 3 ||
            !char.IsAsciiLetter(path[0]) ||
            path[1] != ':' ||
            (path[2] != '\\' && path[2] != '/') ||
            path.IndexOf(':', 2) >= 0)
        {
            return false;
        }

        //  A mapped network drive cannot be detected from the string alone.
        return getDriveType(path.Substring(0, 2) + "\\") != DriveType.Network;
    }

    private const int MaxLinkHops = 32;

    /// <summary>
    ///  Determines whether <paramref name="path"/> and every symbolic link or junction along it resolve to a local
    ///  path accepted by <see cref="IsLocalFullyQualifiedPath"/>. Each existing component is inspected from the
    ///  root down. This is a best-effort locality check, not protection against concurrent directory replacement.
    ///  The MSI broker must impersonate the caller throughout inspection and reading.
    /// </summary>
    /// <param name="getLinkTarget">
    ///  Returns the raw target of the link at a path, or <see langword="null"/> when the path does not exist or is not
    ///  a link. It must not follow the link.
    /// </param>
    internal static bool ResolvesToLocalPath(string path, Func<string, DriveType> getDriveType, Func<string, string> getLinkTarget)
    {
        for (int hop = 0; hop <= MaxLinkHops; hop++)
        {
            if (!IsLocalFullyQualifiedPath(path, getDriveType))
            {
                return false;
            }

            string fullPath = System.IO.Path.GetFullPath(path);
            string root = System.IO.Path.GetPathRoot(fullPath);
            string[] segments = fullPath.Substring(root.Length).Split(
                [System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);

            string redirectedPath = null;
            string current = root;
            for (int i = 0; i < segments.Length; i++)
            {
                current = System.IO.Path.Combine(current, segments[i]);
                string target = getLinkTarget(current);
                if (target == null)
                {
                    continue;
                }

                //  Relative link targets are relative to the directory that contains the link.
                string resolvedTarget = System.IO.Path.IsPathRooted(target)
                    ? target
                    : System.IO.Path.Combine(System.IO.Path.GetDirectoryName(current), target);

                string[] redirectedSegments = new string[segments.Length - i];
                redirectedSegments[0] = resolvedTarget;
                Array.Copy(segments, i + 1, redirectedSegments, 1, segments.Length - i - 1);
                redirectedPath = System.IO.Path.Combine(redirectedSegments);
                break;
            }

            if (redirectedPath == null)
            {
                return true;
            }

            path = redirectedPath;
        }

        //  Too many links, possibly a cycle.
        return false;
    }

    private static string GetLinkTarget(string path)
    {
        FileAttributes attributes;
        try
        {
            // Inspect the component itself. An ancestor could have changed since inspection, so the broker
            // must also use the caller's identity for this operation.
            attributes = File.GetAttributes(path);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }

        if ((attributes & FileAttributes.ReparsePoint) == 0)
        {
            return null;
        }

        //  LinkTarget reads the link's own reparse data and returns null for reparse points that are not links,
        //  such as cloud-synced placeholder files.
        FileSystemInfo info = (attributes & FileAttributes.Directory) != 0 ? new DirectoryInfo(path) : new FileInfo(path);
        return info.LinkTarget;
    }

    private static string GetWorkloadVersionFromGlobalJson(string globalJsonPath)
    {
        try
        {
            return SdkDirectoryWorkloadManifestProvider.GlobalJsonReader.GetWorkloadVersionFromGlobalJson(globalJsonPath, out _);
        }
        catch (SdkDirectoryWorkloadManifestProvider.JsonFormatException)
        {
            //  If Json file is malformed then treat it as if it doesn't specify a workload set version
            return null;
        }
    }
}

[JsonSourceGenerationOptions(
    WriteIndented = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(Dictionary<string, string>))]
internal partial class GlobalJsonWorkloadSetsJsonSerializerContext : JsonSerializerContext;
