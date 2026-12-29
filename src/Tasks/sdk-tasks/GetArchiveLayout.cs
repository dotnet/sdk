// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Microsoft.DotNet.Build.Tasks;

/// <summary>
/// Inventories the files ZIP and tar.gz archives contribute to an SDK layout.
/// </summary>
/// <remarks>
/// Each archive item may specify <c>DestinationDirectory</c> and <c>DirectoriesToCopy</c>
/// metadata. Entries are filtered at directory boundaries and rejected if their
/// destinations escape the specified directory after resolving symbolic links.
/// </remarks>
public sealed class GetArchiveLayout : Task
{
    [Required]
    public ITaskItem[] Archives { get; set; } = [];

    public string TarInventoryDirectory { get; set; } = string.Empty;

    [Output]
    public ITaskItem[] Files { get; private set; } = [];

    [Output]
    public ITaskItem[] InventoriedArchives { get; private set; } = [];

    public override bool Execute()
    {
        var temporaryTars = new List<string>();
        bool succeeded = false;
        try
        {
            var files = new List<ITaskItem>();
            var inventoriedArchives = new List<ITaskItem>(Archives.Length);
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
                var inventoriedArchive = new TaskItem(archive);
                inventoriedArchive.RemoveMetadata("UncompressedTarFile");
                inventoriedArchives.Add(inventoriedArchive);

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
                    foreach (string entryName in GetTarEntries(fullSourceArchive, temporaryTars, inventoriedArchive))
                    {
                        if (ShouldInclude(entryName, directoriesToCopy))
                        {
                            AddFile(entryName);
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
            InventoriedArchives = inventoriedArchives.ToArray();
            succeeded = !Log.HasLoggedErrors;
            return succeeded;
        }
        catch (Exception exception)
        {
            Log.LogErrorFromException(exception, showStackTrace: true);
            return false;
        }
        finally
        {
            if (!succeeded)
            {
                foreach (string temporaryTar in temporaryTars)
                {
                    try
                    {
                        File.Delete(temporaryTar);
                    }
                    catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                    {
                        Log.LogWarningFromException(exception);
                    }
                }
            }
        }
    }

    private List<string> GetTarEntries(string sourceArchive, List<string> temporaryTars, TaskItem inventoriedArchive)
    {
        using FileStream compressed = File.OpenRead(sourceArchive);
        if (TarInventoryDirectory.Length == 0)
        {
            using var gzip = new GZipStream(compressed, CompressionMode.Decompress);
            return ReadTarEntries(gzip);
        }

        string cacheFile = Path.Combine(TarInventoryDirectory, Hash(sourceArchive) + ".v1");
        string contentHash = Convert.ToHexString(SHA256.HashData(compressed));
        if (File.Exists(cacheFile))
        {
            try
            {
                using StreamReader cached = File.OpenText(cacheFile);
                if (cached.ReadLine() == contentHash)
                {
                    string? entriesHash = cached.ReadLine();
                    string entriesJson = cached.ReadToEnd();
                    // A damaged inventory must not make live archive files look stale.
                    if (entriesHash == Hash(entriesJson)
                        && JsonSerializer.Deserialize(entriesJson, TarInventoryJsonContext.Default.ListString) is { } entries
                        && entries.All(static entry => !string.IsNullOrEmpty(entry)))
                    {
                        return entries;
                    }
                }
            }
            catch (JsonException exception)
            {
                Log.LogMessage(MessageImportance.Low, $"Rebuilding TAR inventory '{cacheFile}': {exception.Message}");
            }
        }

        // A seekable TAR lets inventory skip payloads and extraction reuse the same
        // decompression. Persist only the entry names, never the temporary TAR.
        Directory.CreateDirectory(TarInventoryDirectory);
        string temporaryTar = Path.Combine(TarInventoryDirectory, $"{Guid.NewGuid():N}.tar");
        using var tar = new FileStream(temporaryTar, FileMode.CreateNew, FileAccess.ReadWrite);
        temporaryTars.Add(temporaryTar);
        compressed.Position = 0;
        using (var gzip = new GZipStream(compressed, CompressionMode.Decompress))
        {
            gzip.CopyTo(tar);
        }

        tar.Position = 0;
        List<string> freshEntries = ReadTarEntries(tar);
        string freshEntriesJson = JsonSerializer.Serialize(freshEntries, TarInventoryJsonContext.Default.ListString);
        IncrementalLayoutState.WriteFile(cacheFile, $"{contentHash}\n{Hash(freshEntriesJson)}\n{freshEntriesJson}");
        ((ITaskItem2)inventoriedArchive).SetMetadataValueLiteral("UncompressedTarFile", temporaryTar);
        return freshEntries;

        static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    }

    private static List<string> ReadTarEntries(Stream tar)
    {
        var entries = new List<string>();
        using var reader = new TarReader(tar, leaveOpen: true);
        while (reader.GetNextEntry() is TarEntry entry)
        {
            if (entry.EntryType != TarEntryType.Directory)
            {
                entries.Add(entry.Name.StartsWith("./", StringComparison.Ordinal) ? entry.Name[2..] : entry.Name);
            }
        }

        return entries;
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

            currentPath = ResolvePathComponent(Path.Combine(currentPath, segment), path);

            if (cache)
            {
                resolvedDirectories.Add(originalPath, currentPath);
            }
        }

        return currentPath;
    }

    private static string ResolvePathComponent(string componentPath, string destinationPath, HashSet<string>? activeLinks = null)
    {
        FileSystemInfo info = Directory.Exists(componentPath)
            ? new DirectoryInfo(componentPath)
            : new FileInfo(componentPath);
        if (info.LinkTarget is not string linkTarget)
        {
            return componentPath;
        }

        bool isWindows = OperatingSystem.IsWindows();
        activeLinks ??= new HashSet<string>(isWindows ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        if (!activeLinks.Add(componentPath))
        {
            throw new IOException($"Archive destination path '{destinationPath}' contains a symbolic link loop.");
        }

        // Bound recursion even when every link in the chain is distinct.
        if (activeLinks.Count > 64)
        {
            throw new IOException($"Archive destination path '{destinationPath}' contains too many nested symbolic links.");
        }

        string linkDirectory = Path.GetDirectoryName(componentPath)!;
        // Windows normalizes a relative link target before following it; Unix
        // follows intermediate links before evaluating '..'.
        if (isWindows)
        {
            linkTarget = Path.GetFullPath(linkTarget, linkDirectory);
        }

        string targetRoot = Path.GetPathRoot(linkTarget) ?? string.Empty;
        string resolvedPath = targetRoot.Length == 0 ? linkDirectory : targetRoot;
        foreach (string segment in linkTarget[targetRoot.Length..].Split(
            [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
            StringSplitOptions.RemoveEmptyEntries))
        {
            if (segment == "..")
            {
                resolvedPath = Path.GetDirectoryName(resolvedPath) ?? resolvedPath;
            }
            else if (segment != ".")
            {
                resolvedPath = ResolvePathComponent(Path.Join(resolvedPath, segment), destinationPath, activeLinks);
            }
        }

        activeLinks.Remove(componentPath);
        return resolvedPath;
    }

    private static bool ShouldInclude(string path, string[] directoriesToCopy) =>
        directoriesToCopy.Length == 0
        || directoriesToCopy.Any(directory =>
            // Require a separator boundary to exclude similarly prefixed sibling directories.
            path.StartsWith(directory, StringComparison.Ordinal)
            && (path.Length == directory.Length || path[directory.Length] == '/'));
}

[JsonSerializable(typeof(List<string>))]
internal partial class TarInventoryJsonContext : JsonSerializerContext;
