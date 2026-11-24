// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.IO.Enumeration;
using System.Text;
using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;

namespace Microsoft.DotNet.Build.Tasks;

/// <summary>
/// Validates a positional source-to-destination layout mapping and identifies outputs
/// that are no longer produced by that mapping.
/// </summary>
/// <remarks>
/// <see cref="ExistingOutputs"/> must contain only files owned by the caller. This task
/// treats every listed file outside the expected destination set as stale. All path-bearing
/// properties must contain fully qualified paths, and the source and destination sets must
/// be disjoint.
/// </remarks>
public sealed class PrepareIncrementalLayout : Task
{
    /// <summary>
    /// Gets or sets the fully qualified source files to lay out. Each item maps by index
    /// to an item in <see cref="DestinationFiles"/>.
    /// </summary>
    [Required]
    public ITaskItem[] SourceFiles { get; set; } = [];

    /// <summary>
    /// Gets or sets the fully qualified destination files. Each item maps by index to an
    /// item in <see cref="SourceFiles"/>.
    /// </summary>
    [Required]
    public ITaskItem[] DestinationFiles { get; set; } = [];

    /// <summary>
    /// Gets or sets the fully qualified root of a new output tree. On Windows, a
    /// missing root can be normalized once instead of looking up short names for
    /// each destination beneath it.
    /// </summary>
    public string NewDestinationRoot { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the fully qualified existing files owned by the caller's layout. Files
    /// not present in <see cref="ExpectedOutputs"/> are reported through
    /// <see cref="StaleOutputs"/>.
    /// </summary>
    public ITaskItem[] ExistingOutputs { get; set; } = [];

    /// <summary>
    /// Gets the normalized destination files expected from the current mapping.
    /// </summary>
    [Output]
    public ITaskItem[] ExpectedOutputs { get; private set; } = [];

    /// <summary>
    /// Gets the normalized existing outputs that are no longer destinations of the
    /// current mapping.
    /// </summary>
    [Output]
    public ITaskItem[] StaleOutputs { get; private set; } = [];

    public override bool Execute()
    {
        try
        {
            if (SourceFiles.Length != DestinationFiles.Length)
            {
                Log.LogError(
                    $"The incremental layout has {SourceFiles.Length} source files but {DestinationFiles.Length} destination files.");
                return false;
            }

            StringComparer pathComparer = IncrementalLayoutState.PathComparer;
            var sourcePaths = new HashSet<string>(StringComparer.Ordinal);
            var checkedSources = new HashSet<string>(StringComparer.Ordinal);
            var destinationPaths = new HashSet<string>(pathComparer);
            var expectedOutputs = new List<ITaskItem>(SourceFiles.Length);
            string? newDestinationPrefix = GetNewDestinationPrefix();
            string? lookupFreePrefix = newDestinationPrefix?.Replace('~', '_');

            for (int index = 0; index < SourceFiles.Length; index++)
            {
                string source = SourceFiles[index].ItemSpec;
                if (checkedSources.Add(source)
                    && IncrementalLayoutState.TryGetFullPath(Log, source, nameof(SourceFiles), out string sourcePath))
                {
                    sourcePaths.Add(sourcePath);
                }

                string destinationPath = DestinationFiles[index].ItemSpec;
                if (!IsNormalizedNewDestination(destinationPath, newDestinationPrefix, lookupFreePrefix)
                    && !IncrementalLayoutState.TryGetFullPath(Log, destinationPath, nameof(DestinationFiles), out destinationPath))
                {
                    continue;
                }

                if (!destinationPaths.Add(destinationPath))
                {
                    Log.LogError($"Incremental layout destination '{destinationPath}' is produced by more than one input.");
                    continue;
                }

                expectedOutputs.Add(new TaskItem(destinationPath));
            }

            foreach (string sourcePath in sourcePaths)
            {
                if (destinationPaths.Contains(sourcePath))
                {
                    Log.LogError($"Incremental layout input '{sourcePath}' must not also be a destination.");
                }
            }

            foreach (string missingSource in IncrementalLayoutState.FindMissingFiles(sourcePaths, static path => path))
            {
                Log.LogError($"Incremental layout input '{missingSource}' does not exist.");
            }

            ExpectedOutputs = expectedOutputs.ToArray();
            var staleOutputPaths = new HashSet<string>(pathComparer);
            var staleOutputs = new List<ITaskItem>();
            foreach (ITaskItem existingOutput in ExistingOutputs)
            {
                if (IncrementalLayoutState.TryGetFullPath(
                    Log,
                    existingOutput.ItemSpec,
                    nameof(ExistingOutputs),
                    out string existingOutputPath)
                    && !destinationPaths.Contains(existingOutputPath)
                    && staleOutputPaths.Add(existingOutputPath))
                {
                    staleOutputs.Add(new TaskItem(existingOutputPath));
                }
            }

            StaleOutputs = staleOutputs.ToArray();

            return !Log.HasLoggedErrors;
        }
        catch (Exception exception)
        {
            Log.LogErrorFromException(exception, showStackTrace: true);
            return false;
        }
    }

    private string? GetNewDestinationPrefix()
    {
        if (!OperatingSystem.IsWindows() || !NewDestinationRoot.Contains('~')
            || NewDestinationRoot.Length < 4 || !char.IsAsciiLetter(NewDestinationRoot[0])
            || NewDestinationRoot[1] != ':' || NewDestinationRoot[2] != '\\')
        {
            return null;
        }

        string root = Path.TrimEndingDirectorySeparator(NewDestinationRoot);
        if (!string.Equals(root, Path.GetFullPath(root), StringComparison.Ordinal))
        {
            return null;
        }

        try
        {
            File.GetAttributes(root);
        }
        catch (IOException exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return root + '\\';
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Log.LogMessage(MessageImportance.Low, $"Could not confirm that layout root '{root}' is missing: {exception.Message}");
        }

        return null;
    }

    private static bool IsNormalizedNewDestination(string path, string? newDestinationPrefix, string? lookupFreePrefix)
    {
        if (newDestinationPrefix is null || !path.StartsWith(newDestinationPrefix, StringComparison.Ordinal))
        {
            return false;
        }

        ReadOnlySpan<char> suffix = path.AsSpan(newDestinationPrefix.Length);
        if (suffix.IsEmpty || suffix.IndexOfAny('~', ':', '\0') >= 0)
        {
            return false;
        }

        // A missing root cannot have short names below it. Check lexical normalization
        // on a same-length drive path without a tilde, so .NET does not query the disk.
        string lookupFreePath = string.Concat(lookupFreePrefix, suffix);
        return string.Equals(lookupFreePath, Path.GetFullPath(lookupFreePath), StringComparison.Ordinal);
    }
}

/// <summary>
/// Compares the expected files with a live listing of owned files. All paths must
/// already be normalized and fully qualified. The owned listing must not contain
/// directories or paths from persisted state.
/// </summary>
public sealed class FindIncrementalLayoutOutputChanges : Task
{
    [Required]
    public ITaskItem[] ExpectedOutputs { get; set; } = [];

    [Required]
    public ITaskItem[] ExistingOutputs { get; set; } = [];

    [Output]
    public ITaskItem[] MissingOutputs { get; private set; } = [];

    [Output]
    public ITaskItem[] StaleOutputs { get; private set; } = [];

    public override bool Execute()
    {
        var existingPaths = new HashSet<string>(ExistingOutputs.Select(file => file.ItemSpec), StringComparer.Ordinal);
        var expectedPaths = new HashSet<string>(ExpectedOutputs.Select(file => file.ItemSpec), IncrementalLayoutState.PathComparer);
        StaleOutputs = ExistingOutputs.Where(file => !expectedPaths.Contains(file.ItemSpec)).ToArray();

        // Expected files not covered by the ownership globs still need to be checked,
        // as do case-only aliases on file systems that allow both casings.
        MissingOutputs = IncrementalLayoutState.FindMissingFiles(
            ExpectedOutputs.Where(file => !existingPaths.Contains(file.ItemSpec)),
            static file => file.ItemSpec).ToArray();

        return true;
    }
}

/// <summary>
/// Verifies that every expected layout output exists, then writes the completion stamp.
/// </summary>
/// <remarks>
/// The completion stamp is written atomically and only after all outputs are present, so
/// an interrupted or incomplete layout cannot appear complete to subsequent builds. All
/// path-bearing properties must contain fully qualified paths.
/// </remarks>
public sealed class CompleteIncrementalLayout : Task
{
    internal const string CompletionMarker = "complete";

    /// <summary>
    /// Gets or sets the fully qualified files that must exist before the layout can be
    /// marked complete.
    /// </summary>
    [Required]
    public ITaskItem[] ExpectedOutputs { get; set; } = [];

    /// <summary>
    /// Gets or sets the fully qualified completion stamp to write after every expected
    /// output is present.
    /// </summary>
    [Required]
    public string CompletionStampFile { get; set; } = string.Empty;

    public override bool Execute()
    {
        try
        {
            bool completionStampPathIsValid = IncrementalLayoutState.TryGetFullPath(
                Log,
                CompletionStampFile,
                nameof(CompletionStampFile),
                out string completionStampPath);

            if (completionStampPathIsValid)
            {
                File.Delete(completionStampPath);
            }

            var normalizedOutputs = new List<string>(ExpectedOutputs.Length);
            foreach (ITaskItem expectedOutput in ExpectedOutputs)
            {
                if (IncrementalLayoutState.TryGetFullPath(
                    Log,
                    expectedOutput.ItemSpec,
                    nameof(ExpectedOutputs),
                    out string outputPath))
                {
                    normalizedOutputs.Add(outputPath);
                }
            }

            foreach (string missingOutput in IncrementalLayoutState.FindMissingFiles(normalizedOutputs, static path => path))
            {
                Log.LogError($"Incremental layout output '{missingOutput}' was not produced.");
            }

            if (!completionStampPathIsValid || Log.HasLoggedErrors)
            {
                return false;
            }

            IncrementalLayoutState.WriteFile(
                completionStampPath,
                CompletionMarker + Environment.NewLine);

            return true;
        }
        catch (Exception exception)
        {
            Log.LogErrorFromException(exception, showStackTrace: true);
            return false;
        }
    }
}

internal static class IncrementalLayoutState
{
    public static StringComparer PathComparer { get; } =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    public static IEnumerable<T> FindMissingFiles<T>(IEnumerable<T> files, Func<T, string> getPath)
    {
        foreach (IGrouping<string, T> directory in files.GroupBy(
            file => Path.GetDirectoryName(getPath(file)) ?? string.Empty, StringComparer.Ordinal))
        {
            HashSet<string>? regularFiles = null;
            if (directory.Skip(1).Any() && directory.Key.Length != 0)
            {
                try
                {
                    var entries = new FileSystemEnumerable<string>(
                        directory.Key,
                        static (ref FileSystemEntry entry) => entry.FileName.ToString(),
                        new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false })
                    {
                        ShouldIncludePredicate = static (ref FileSystemEntry entry) =>
                            !entry.IsDirectory && (entry.Attributes & FileAttributes.ReparsePoint) == 0
                    };
                    regularFiles = new HashSet<string>(entries, StringComparer.Ordinal);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    // Listing a directory may fail even when probing a known path succeeds.
                }
            }

            foreach (T file in directory)
            {
                // Use File.Exists for links, case aliases, and paths absent from the listing.
                string path = getPath(file);
                if (regularFiles?.Contains(Path.GetFileName(path)) != true && !File.Exists(path))
                {
                    yield return file;
                }
            }
        }
    }

    public static bool TryGetFullPath(
        TaskLoggingHelper log,
        string path,
        string parameterName,
        out string fullPath)
    {
        if (!Path.IsPathFullyQualified(path))
        {
            log.LogError($"Incremental layout path '{path}' from '{parameterName}' must be fully qualified.");
            fullPath = string.Empty;
            return false;
        }

        fullPath = Path.GetFullPath(path);
        return true;
    }

    public static void WriteFile(string path, string contents)
    {
        string fullPath = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);

        string temporaryPath = $"{fullPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(temporaryPath, contents, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            File.Move(temporaryPath, fullPath, overwrite: true);
        }
        finally
        {
            File.Delete(temporaryPath);
        }
    }
}
