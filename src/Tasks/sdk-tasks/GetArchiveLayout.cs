// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Formats.Tar;
using System.IO.Compression;

namespace Microsoft.DotNet.Build.Tasks;

/// <summary>
/// Inventories the files ZIP and tar.gz archives contribute to an SDK layout.
/// </summary>
/// <remarks>
/// Each archive item may specify <c>DestinationDirectory</c> and <c>DirectoriesToCopy</c>
/// metadata. Entries are filtered at directory boundaries and rejected if their resolved
/// destinations escape the specified directory.
/// </remarks>
public sealed class GetArchiveLayout : Task
{
    [Required]
    public ITaskItem[] Archives { get; set; } = [];

    [Output]
    public ITaskItem[] Files { get; private set; } = [];

    public override bool Execute()
    {
        try
        {
            var files = new List<ITaskItem>();
            // Share resolved parent directories across entries, but only within this inventory.
            var resolvedDirectories = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (ITaskItem archive in Archives)
            {
                string sourceArchive = archive.GetMetadata("DownloadDestination");
                if (string.IsNullOrEmpty(sourceArchive))
                {
                    sourceArchive = archive.ItemSpec;
                }

                string destinationDirectory = archive.GetMetadata("DestinationDirectory");
                string[] directoriesToCopy = archive.GetMetadata("DirectoriesToCopy")
                    .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

                if (!File.Exists(sourceArchive))
                {
                    Log.LogError($"Archive '{sourceArchive}' does not exist.");
                    continue;
                }

                if (!Path.IsPathFullyQualified(destinationDirectory))
                {
                    Log.LogError($"Archive destination directory '{destinationDirectory}' must be fully qualified.");
                    continue;
                }

                string fullSourceArchive = Path.GetFullPath(sourceArchive);
                string fullDestinationDirectory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(destinationDirectory));
                string resolvedDestinationDirectory = ResolveExistingPath(fullDestinationDirectory, resolvedDirectories, isDirectory: true);
                string destinationPrefix = Path.EndsInDirectorySeparator(resolvedDestinationDirectory)
                    ? resolvedDestinationDirectory
                    : resolvedDestinationDirectory + Path.DirectorySeparatorChar;
                string extension = Path.GetExtension(sourceArchive);

                if (extension.Equals(".zip", StringComparison.OrdinalIgnoreCase))
                {
                    using ZipArchive zip = ZipFile.OpenRead(sourceArchive);
                    foreach (ZipArchiveEntry entry in zip.Entries)
                    {
                        if (entry.Name.Length > 0 && ShouldInclude(entry.FullName, directoriesToCopy))
                        {
                            AddFile(entry.FullName);
                        }
                    }
                }
                else if (sourceArchive.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase))
                {
                    using FileStream compressedFileStream = File.OpenRead(sourceArchive);
                    using var decompressor = new GZipStream(compressedFileStream, CompressionMode.Decompress);
                    using var reader = new TarReader(decompressor);
                    while (reader.GetNextEntry() is TarEntry entry)
                    {
                        if (entry.EntryType != TarEntryType.Directory)
                        {
                            string entryName = entry.Name.StartsWith("./", StringComparison.Ordinal)
                                ? entry.Name[2..]
                                : entry.Name;
                            if (ShouldInclude(entryName, directoriesToCopy))
                            {
                                AddFile(entryName);
                            }
                        }
                    }
                }
                else
                {
                    Log.LogError($"Archive '{sourceArchive}' must be a .zip or .tar.gz file.");
                }

                void AddFile(string entryPath)
                {
                    string destinationPath = Path.GetFullPath(Path.Combine(fullDestinationDirectory, entryPath));
                    // Existing links can redirect an in-root path outside the layout.
                    string resolvedDestinationPath = ResolveExistingPath(destinationPath, resolvedDirectories, isDirectory: false);
                    StringComparison pathComparison = OperatingSystem.IsWindows()
                        ? StringComparison.OrdinalIgnoreCase
                        : StringComparison.Ordinal;
                    if (!resolvedDestinationPath.StartsWith(destinationPrefix, pathComparison))
                    {
                        Log.LogError($"Archive entry '{entryPath}' resolves outside destination directory '{fullDestinationDirectory}'.");
                        return;
                    }

                    var file = new TaskItem(destinationPath);
                    file.SetMetadata("SourceArchive", fullSourceArchive);
                    file.SetMetadata("ArchiveEntry", entryPath);
                    files.Add(file);
                }
            }

            Files = files.ToArray();
            return !Log.HasLoggedErrors;
        }
        catch (Exception exception)
        {
            Log.LogErrorFromException(exception, showStackTrace: true);
            return false;
        }
    }

    private static string ResolveExistingPath(string path, Dictionary<string, string> resolvedDirectories, bool isDirectory)
    {
        string currentPath = Path.GetPathRoot(path)!;
        string originalPath = currentPath;
        string[] segments = path[currentPath.Length..].Split(
            [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
            StringSplitOptions.RemoveEmptyEntries);
        for (int index = 0; index < segments.Length; index++)
        {
            string segment = segments[index];
            originalPath = Path.Combine(originalPath, segment);
            bool cache = isDirectory || index < segments.Length - 1;
            if (cache && resolvedDirectories.TryGetValue(originalPath, out string? resolvedPath))
            {
                currentPath = resolvedPath;
                continue;
            }

            currentPath = Path.Combine(currentPath, segment);
            HashSet<string>? resolvedLinks = null;
            while (true)
            {
                FileSystemInfo fileSystemInfo = Directory.Exists(currentPath)
                    ? new DirectoryInfo(currentPath)
                    : new FileInfo(currentPath);
                string? linkTarget = fileSystemInfo.LinkTarget;
                if (linkTarget is null)
                {
                    break;
                }

                resolvedLinks ??= new HashSet<string>(StringComparer.Ordinal);
                if (!resolvedLinks.Add(currentPath))
                {
                    throw new IOException($"Archive destination path '{path}' contains a symbolic link loop.");
                }

                currentPath = Path.GetFullPath(Path.IsPathFullyQualified(linkTarget)
                    ? linkTarget
                    : Path.Combine(Path.GetDirectoryName(currentPath)!, linkTarget));
            }

            if (cache)
            {
                resolvedDirectories.Add(originalPath, currentPath);
            }
        }

        return currentPath;
    }

    private static bool ShouldInclude(string path, string[] directoriesToCopy) =>
        directoriesToCopy.Length == 0
        || directoriesToCopy.Any(directory =>
            // Require a separator boundary to exclude similarly prefixed sibling directories.
            path.StartsWith(directory, StringComparison.Ordinal)
            && (path.Length == directory.Length || path[directory.Length] == '/'));
}
