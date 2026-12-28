// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.CodeAnalysis.Text;
using Microsoft.CodeAnalysis.Tools.Utilities;
using Microsoft.Extensions.Logging;

namespace Microsoft.CodeAnalysis.Tools
{
    /// <summary>
    /// Remembers the exact bytes produced by whitespace formatting in a folder workspace.
    /// Semantic formatting and MSBuild workspaces have dependencies not represented by this cache.
    /// </summary>
    internal sealed class FormatCache : IDisposable
    {
        private const int FormatCacheVersion = 3;
        private static readonly StringComparer s_pathComparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

        private readonly string _cacheFilePath;
        private readonly string _key;
        private readonly FormatOptions _formatOptions;
        private readonly ILogger _logger;
        private readonly ImmutableArray<string> _selectedFilePaths;
        private Dictionary<string, string> _files;
        private bool _dirty;

        private FormatCache(string cacheFilePath, string key, FormatOptions formatOptions, ImmutableArray<string> selectedFilePaths, Dictionary<string, string> files, ILogger logger)
        {
            _cacheFilePath = cacheFilePath;
            _key = key;
            _formatOptions = formatOptions;
            _selectedFilePaths = selectedFilePaths;
            _files = files;
            _logger = logger;
        }

        /// <summary>
        /// Creates a cache only for whitespace-only folder formatting. Explicit paths outside
        /// the folder are excluded because their configuration is not covered by the key.
        /// Literal file-path includes skip the cache entirely because the workspace loader
        /// already avoids walking the folder for them and per-file include lists would only
        /// thrash a cache file shared by the whole workspace.
        /// Verification runs may read the cache, but never write it.
        /// </summary>
        /// <param name="selectedFilePaths">The files selected by the workspace loader. Only the
        /// .editorconfig files that apply to them are part of the key: configuration in an
        /// unrelated directory cannot change the formatting of the selected files.</param>
        public static FormatCache? Create(FormatOptions formatOptions, ILogger logger, ImmutableArray<string> selectedFilePaths)
        {
            if (formatOptions.NoCache || string.IsNullOrWhiteSpace(formatOptions.WorkspaceFilePath) ||
                formatOptions.WorkspaceType != WorkspaceType.Folder || formatOptions.FixCategory != FixCategory.Whitespace ||
                formatOptions.FileMatcher.Include.Any(path => Path.IsPathRooted(path) || path.Split('/', '\\').Contains("..")) ||
                AreAllLiteralFilePaths(formatOptions.FileMatcher.Include) || selectedFilePaths.IsDefaultOrEmpty)
            {
                return null;
            }

            try
            {
                var editorConfigPaths = EditorConfigFinder.GetEditorConfigPathsForFiles(selectedFilePaths);
                var cacheKey = ComputeCacheKey(formatOptions, editorConfigPaths);
                var cacheDirectory = GetCacheDirectory();
                Directory.CreateDirectory(cacheDirectory);
                var workspaceHash = ComputeHash(Encoding.UTF8.GetBytes(Path.GetFullPath(formatOptions.WorkspaceFilePath)));
                var cacheFilePath = Path.Combine(cacheDirectory, $"{workspaceHash}.json");
                var files = new Dictionary<string, string>(s_pathComparer);
                if (File.Exists(cacheFilePath))
                {
                    try
                    {
                        var cacheData = JsonSerializer.Deserialize<FormatCacheData>(File.ReadAllText(cacheFilePath));
                        if (cacheData?.Key == cacheKey && cacheData.Version == FormatCacheVersion && cacheData.Files is not null)
                        {
                            files = new Dictionary<string, string>(cacheData.Files, s_pathComparer);
                        }
                    }
                    catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
                    {
                        logger.LogDebug(Resources.Format_cache_is_corrupt_and_will_be_recreated, cacheFilePath, exception.Message);
                    }
                }

                return new FormatCache(cacheFilePath, cacheKey, formatOptions, selectedFilePaths, files, logger);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                // An unavailable cache or unreadable configuration must not prevent formatting.
                logger.LogDebug("Formatting cache unavailable: {Message}", exception.Message);
                return null;
            }
        }

        /// <summary>
        /// Validates the configuration captured at creation once per document-selection batch.
        /// Recording and publishing independently revalidate the same snapshot so concurrent
        /// configuration edits cannot poison the cache.
        /// </summary>
        public HashSet<string> GetUpToDateFiles(IEnumerable<string> filePaths)
        {
            var result = new HashSet<string>(s_pathComparer);
            if (!ConfigurationIsUnchanged())
            {
                return result;
            }

            foreach (var filePath in filePaths)
            {
                if (_files.TryGetValue(filePath, out var expectedHash) &&
                    !string.IsNullOrEmpty(expectedHash) && ComputeFileHash(filePath) == expectedHash)
                {
                    result.Add(filePath);
                }
            }

            return result;
        }

        /// <summary>
        /// Records only files whose disk bytes match the formatter's expected output, never an
        /// arbitrary post-save disk snapshot. The caller must capture these texts from the
        /// formatted solution before applying changes, including unchanged formattable documents.
        /// </summary>
        public void RecordFormattedFiles(IEnumerable<KeyValuePair<string, SourceText>> formattedFiles, IEnumerable<string> solutionFilePaths)
        {
            if (!_formatOptions.SaveFormattedFiles || !ConfigurationIsUnchanged())
            {
                return;
            }

            var solutionFilePathsSet = new HashSet<string>(solutionFilePaths, s_pathComparer);
            var updatedFiles = new Dictionary<string, string>(s_pathComparer);
            foreach (var entry in _files)
            {
                if (solutionFilePathsSet.Contains(entry.Key))
                {
                    updatedFiles[entry.Key] = entry.Value;
                }
            }

            foreach (var (filePath, text) in formattedFiles)
            {
                // Remove any stale entry even when the save failed or the file was edited.
                updatedFiles.Remove(filePath);
                if (!solutionFilePathsSet.Contains(filePath) || text.Encoding is null)
                {
                    continue;
                }

                using var stream = new MemoryStream();
                using (var writer = new StreamWriter(stream, text.Encoding, leaveOpen: true))
                {
                    text.Write(writer);
                }

                var expectedHash = ComputeHash(stream.ToArray());
                if (ComputeFileHash(filePath) == expectedHash)
                {
                    updatedFiles[filePath] = expectedHash;
                }
            }

            _dirty |= _files.Count != updatedFiles.Count ||
                _files.Any(entry => !updatedFiles.TryGetValue(entry.Key, out var value) || value != entry.Value);
            _files = updatedFiles;
        }

        public void Dispose()
        {
            if (!_formatOptions.SaveFormattedFiles || !_dirty || !ConfigurationIsUnchanged())
            {
                return;
            }

            var tempFilePath = $"{_cacheFilePath}.{Guid.NewGuid():N}.tmp";
            try
            {
                var json = JsonSerializer.Serialize(new FormatCacheData(FormatCacheVersion, _key, _files));
                using (var stream = new FileStream(tempFilePath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                using (var writer = new StreamWriter(stream))
                {
                    writer.Write(json);
                }

                File.Move(tempFilePath, _cacheFilePath, overwrite: true);
                _logger.LogDebug(Resources.Formatting_cache_saved_to_0, _cacheFilePath);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                _logger.LogDebug(Resources.Failed_to_save_the_formatting_cache_to_0_with_1, _cacheFilePath, exception.Message);
            }
            finally
            {
                try
                {
                    File.Delete(tempFilePath);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException)
                {
                    _logger.LogDebug(Resources.Failed_to_save_the_formatting_cache_to_0_with_1, tempFilePath, exception.Message);
                }
            }
        }

        private bool ConfigurationIsUnchanged()
        {
            try
            {
                // The selection snapshot is fixed for the lifetime of this cache, so a config
                // edit made after creation (e.g. mid-batch) is validated against the same
                // .editorconfig set, keeping the batch's configuration snapshot consistent.
                return ComputeCacheKey(_formatOptions, EditorConfigFinder.GetEditorConfigPathsForFiles(_selectedFilePaths)) == _key;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                return false;
            }
        }

        private static string ComputeCacheKey(FormatOptions formatOptions, ImmutableArray<string> editorConfigPaths)
        {
            // JSON provides field and element boundaries (concatenating globs is ambiguous).
            // Include and exclude lists are deliberately absent: they only select documents and
            // would thrash the workspace-wide cache file when they change between invocations.
            var options = JsonSerializer.SerializeToUtf8Bytes(new
            {
                Version = FormatCommandCommon.GetVersion(),
                formatOptions.WorkspaceType,
                formatOptions.FixCategory,
                formatOptions.IncludeGeneratedFiles,
                formatOptions.CodeStyleSeverity,
                formatOptions.AnalyzerSeverity,
                Diagnostics = formatOptions.Diagnostics.OrderBy(value => value, StringComparer.Ordinal).ToArray(),
                ExcludeDiagnostics = formatOptions.ExcludeDiagnostics.OrderBy(value => value, StringComparer.Ordinal).ToArray(),
                formatOptions.TargetFramework,
            });
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            hash.AppendData(options);
            AppendEditorConfigs(hash, editorConfigPaths);
            return Convert.ToHexString(hash.GetHashAndReset());
        }

        private static void AppendEditorConfigs(IncrementalHash hash, ImmutableArray<string> editorConfigPaths)
        {
            foreach (var editorConfigPath in editorConfigPaths.OrderBy(path => path, StringComparer.Ordinal))
            {
                var pathBytes = Encoding.UTF8.GetBytes(editorConfigPath);
                var content = File.ReadAllBytes(editorConfigPath);
                hash.AppendData(BitConverter.GetBytes(pathBytes.Length));
                hash.AppendData(pathBytes);
                hash.AppendData(BitConverter.GetBytes(content.Length));
                hash.AppendData(content);
            }
        }

        private static string? ComputeFileHash(string filePath)
        {
            try
            {
                return ComputeHash(File.ReadAllBytes(filePath));
            }
            catch (IOException)
            {
                return null;
            }
            catch (UnauthorizedAccessException)
            {
                return null;
            }
        }

        private static string ComputeHash(byte[] data)
            => Convert.ToHexString(SHA256.HashData(data));

        private static bool AreAllLiteralFilePaths(ImmutableArray<string> globs)
        {
            for (var index = 0; index < globs.Length; index++)
            {
                // The FileSystemGlobbing.Matcher only supports the '*' wildcard and paths
                // ending in a directory separator are treated as folder paths. This mirrors
                // the folder workspace loader's fast path for literal file includes.
                if (globs[index].Contains('*') ||
                    globs[index].EndsWith('\\') ||
                    globs[index].EndsWith('/'))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// The cache is stored per-user: the system temporary directory is shared between users
        /// on Unix, so the first writer would own a cache the whole machine trusts. Windows'
        /// temp directory is already per-user.
        /// </summary>
        private static string GetCacheDirectory()
        {
            var baseDirectory = OperatingSystem.IsWindows()
                ? Path.GetTempPath()
                : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(baseDirectory, "dotnet", "format");
        }

        private sealed record FormatCacheData(int Version, string Key, Dictionary<string, string> Files);
    }
}