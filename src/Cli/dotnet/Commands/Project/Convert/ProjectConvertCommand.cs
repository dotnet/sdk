// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Immutable;
using System.CommandLine;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using Microsoft.Build.Definition;
using Microsoft.Build.Evaluation;
using Microsoft.Build.Execution;
using Microsoft.DotNet.Cli.Commands.Run;
using Microsoft.DotNet.Cli.Utils;
using Microsoft.DotNet.FileBasedPrograms;
using Spectre.Console;

namespace Microsoft.DotNet.Cli.Commands.Project.Convert;

[RequiresDynamicCode("Uses MSBuild Object Model types, which are not AOT-safe")]
internal sealed class ProjectConvertCommand : CommandBase<ProjectConvertCommandDefinition>
{
    private readonly string _file;
    private readonly string? _outputDirectory;
    private readonly bool _force;
    private readonly bool _dryRun;
    private readonly bool _deleteSource;
    private readonly bool _interactive;

    public ProjectConvertCommand(ParseResult parseResult)
        : base(parseResult)
    {
        _file = parseResult.GetValue(Definition.FileArgument) ?? string.Empty;
        _outputDirectory = parseResult.GetValue(Definition.OutputOption)?.FullName;
        _force = parseResult.GetValue(Definition.ForceOption);
        _dryRun = parseResult.GetValue(Definition.DryRunOption);
        _deleteSource = parseResult.GetValue(Definition.DeleteSourceOption);
        _interactive = parseResult.GetValue(Definition.InteractiveOption);
    }

    public override int Execute(CancellationToken cancellationToken) => ExecuteAsync(cancellationToken).AsTask().GetAwaiter().GetResult();

    public async ValueTask<int> ExecuteAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // Check the entry point file path.
        string file = Path.GetFullPath(_file);
        if (!VirtualProjectBuilder.IsValidEntryPointPath(file))
        {
            throw new GracefulException(CliCommandStrings.InvalidFilePath, file);
        }

        string sourceDirectory = Path.GetDirectoryName(file)!;
        string targetDirectory = DetermineOutputDirectory(file);

        // Create a project instance for evaluation.
        var projectCollection = new ProjectCollection().Wrap();

        var builder = new VirtualProjectBuilder(BuildService.Instance, file, VirtualProjectBuildingCommand.TargetFramework);

        var result = await builder.CreateProjectInstanceAsync(
            projectCollection,
            VirtualProjectBuildingCommand.ThrowingReporter,
            validateAllDirectives: !_force);

        var projectInstance = result.Project;
        var evaluatedDirectives = result.EvaluatedDirectives;

        // When the entry point has #:ref directives, place all converted projects in subfolders.
        bool hasRefs = evaluatedDirectives.Any(static d => d is CSharpDirective.Ref);
        string entryPointName = Path.GetFileNameWithoutExtension(file);
        string entryPointOutputDir = hasRefs ? Path.Combine(targetDirectory, entryPointName) : targetDirectory;

        // Pre-validate ref target directories (check for duplicates and existing dirs).
        if (hasRefs)
        {
            var usedFolderNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { entryPointName };
            await ValidateRefTargetDirectoriesAsync(evaluatedDirectives, sourceDirectory,
                new HashSet<string>(StringComparer.OrdinalIgnoreCase), usedFolderNames);
        }

        var convertedEntryPoint = await ConvertFileAsync(file, entryPointOutputDir, isEntryPointFile: true);

        // Convert referenced files (#:ref directives) into library projects.
        var convertedRefFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var refIncludeItems = new List<IncludedItem>();
        await ConvertReferencedFilesAsync(evaluatedDirectives, sourceDirectory);

        // Handle deletion of source files if requested.
        bool shouldDelete = _deleteSource || TryAskForDeleteSource();
        if (shouldDelete)
        {
            // Delete the entry point file
            DeleteFile(file);

            // Delete all included items (e.g., via #:include directives and default items)
            foreach (var item in convertedEntryPoint.IncludeItems)
            {
                DeleteFile(item.FullPath);
            }

            // Delete converted referenced files and their included items
            foreach (var refFile in convertedRefFiles)
            {
                DeleteFile(refFile);
            }

            foreach (var item in refIncludeItems)
            {
                DeleteFile(item.FullPath);
            }
        }

        return 0;

        async ValueTask<ConvertedFile> ConvertFileAsync(string sourceFile, string outputDirectory, bool isEntryPointFile)
        {
            var sourceDirectory = Path.GetDirectoryName(sourceFile)!;

            VirtualProjectBuilder fileBuilder;
            IProjectInstance fileProjectInstance;
            ImmutableArray<CSharpDirective> fileDirectives;

            if (isEntryPointFile)
            {
                fileBuilder = builder;
                fileProjectInstance = projectInstance;
                fileDirectives = evaluatedDirectives;
            }
            else
            {
                fileBuilder = new VirtualProjectBuilder(BuildService.Instance, sourceFile, VirtualProjectBuildingCommand.TargetFramework);

                var result = await fileBuilder.CreateProjectInstanceAsync(
                    projectCollection,
                    VirtualProjectBuildingCommand.ThrowingReporter,
                    validateAllDirectives: !_force);

                fileProjectInstance = result.Project;
                fileDirectives = result.EvaluatedDirectives;
            }

            // Find other items to copy over, e.g., default Content items like JSON files in Web apps.
            var includeItems = (await FindIncludedItemsAsync(fileBuilder, fileProjectInstance, sourceFile).ToArrayAsync()).ToImmutableArray();

            CreateDirectory(outputDirectory);

            // Copy the .cs file with directives removed.
            var targetFile = Path.Join(outputDirectory, Path.GetFileName(sourceFile));
            if (_dryRun)
            {
                Reporter.Output.WriteLine(CliCommandStrings.ProjectConvertWouldCopyFile, sourceFile, targetFile);
                Reporter.Output.WriteLine(CliCommandStrings.ProjectConvertWouldConvertFile, targetFile);
            }
            else
            {
                VirtualProjectBuildingCommand.RemoveDirectivesFromFile(fileBuilder.EntryPointSourceFile, targetFile);
            }

            CopyIncludedItems(includeItems, outputDirectory);

            // Create project file.
            var projectFile = Path.Join(outputDirectory, Path.GetFileNameWithoutExtension(sourceFile) + ".csproj");
            if (_dryRun)
            {
                Reporter.Output.WriteLine(CliCommandStrings.ProjectConvertWouldCreateFile, projectFile);
            }
            else
            {
                var projectDirectives = UpdateDirectives(fileDirectives, sourceDirectory, outputDirectory);
                WriteProjectFile(projectFile, projectDirectives);

                var explicitProjectItems = FindExplicitProjectItems(
                    projectFile,
                    outputDirectory,
                    targetFile,
                    includeItems);
                if (!explicitProjectItems.IsEmpty)
                {
                    WriteProjectFile(projectFile, projectDirectives, explicitProjectItems);
                }
            }

            return new ConvertedFile(fileDirectives, includeItems);

            void WriteProjectFile(
                string projectFile,
                ImmutableArray<CSharpDirective> projectDirectives,
                ImmutableArray<VirtualProjectBuilder.ExplicitProjectItem> explicitProjectItems = default)
            {
                using var stream = File.Open(projectFile, FileMode.Create, FileAccess.Write);
                using var writer = new StreamWriter(stream, Encoding.UTF8);
                var unwrapped = fileProjectInstance.Unwrap();
                VirtualProjectBuilder.WriteProjectFile(
                    writer,
                    projectDirectives,
                    GetDefaultProperties(unwrapped),
                    isVirtualProject: false,
                    userSecretsId: isEntryPointFile ? DetermineUserSecretsId(unwrapped) : null,
                    explicitProjectItems: explicitProjectItems);
            }
        }

        void CreateDirectory(string path)
        {
            if (_dryRun)
            {
                if (!Directory.Exists(path))
                {
                    Reporter.Output.WriteLine(CliCommandStrings.ProjectConvertWouldCreateDirectory, path);
                }
            }
            else
            {
                Directory.CreateDirectory(path);
            }
        }

        void CopyFile(string source, string target)
        {
            if (_dryRun)
            {
                Reporter.Output.WriteLine(CliCommandStrings.ProjectConvertWouldCopyFile, source, target);
            }
            else
            {
                File.Copy(source, target);
            }
        }

        void DeleteFile(string path)
        {
            // Do not delete files outside the app's source directory. `#:include` and
            // `#:ref` directives can name paths outside the app directory (for example,
            // via `..` or a directory symlink); those files may be copied into the
            // converted project, but they are not ours to delete.
            if (!IsPathWithinDirectory(sourceDirectory, path))
            {
                return;
            }

            if (_dryRun)
            {
                Reporter.Output.WriteLine(CliCommandStrings.ProjectConvertWouldDeleteSourceFile, path);
            }
            else
            {
                File.Delete(path);
                Reporter.Output.WriteLine(CliCommandStrings.ProjectConvertDeletedSourceFile, path);
            }
        }

        void CopyIncludedItems(ImmutableArray<IncludedItem> items, string outputDirectory)
        {
            foreach (var item in items)
            {
                string targetItemFullPath = Path.Combine(outputDirectory, item.RelativePath);

                // Ignore already-copied files.
                if (File.Exists(targetItemFullPath))
                {
                    continue;
                }

                string targetItemDirectory = Path.GetDirectoryName(targetItemFullPath)!;
                CreateDirectory(targetItemDirectory);

                if (item.ItemType == "Compile")
                {
                    if (_dryRun)
                    {
                        Reporter.Output.WriteLine(CliCommandStrings.ProjectConvertWouldCopyFile, item.FullPath, targetItemFullPath);
                        Reporter.Output.WriteLine(CliCommandStrings.ProjectConvertWouldConvertFile, targetItemFullPath);
                    }
                    else
                    {
                        var sourceFile = SourceFile.Load(item.FullPath);
                        VirtualProjectBuildingCommand.RemoveDirectivesFromFile(sourceFile, targetItemFullPath);
                    }
                }
                else
                {
                    CopyFile(item.FullPath, targetItemFullPath);
                }
            }
        }

        async ValueTask ConvertReferencedFilesAsync(ImmutableArray<CSharpDirective> directives, string sourceDirectory)
        {
            foreach (var directive in directives)
            {
                if (directive is not CSharpDirective.Ref refDirective)
                {
                    continue;
                }

                var refPath = refDirective.ResolvedPath ?? Path.GetFullPath(Path.Combine(sourceDirectory, refDirective.Name.Replace('\\', '/')));

                if (!convertedRefFiles.Add(refPath))
                {
                    continue;
                }

                var refName = Path.GetFileNameWithoutExtension(refPath);
                var refDir = Path.GetDirectoryName(refPath)!;
                var refTargetDirectory = Path.Combine(targetDirectory, refName);

                var convertedReference = await ConvertFileAsync(refPath, refTargetDirectory, isEntryPointFile: false);

                refIncludeItems.AddRange(convertedReference.IncludeItems);

                // Recursively convert referenced files in the referenced file.
                await ConvertReferencedFilesAsync(convertedReference.EvaluatedDirectives, refDir);
            }
        }

        async ValueTask ValidateRefTargetDirectoriesAsync(ImmutableArray<CSharpDirective> directives, string sourceDirectory, HashSet<string> visited, HashSet<string> usedFolderNames)
        {
            foreach (var directive in directives)
            {
                if (directive is not CSharpDirective.Ref refDirective)
                {
                    continue;
                }

                var refPath = refDirective.ResolvedPath ?? Path.GetFullPath(Path.Combine(sourceDirectory, refDirective.Name.Replace('\\', '/')));

                if (!visited.Add(refPath))
                {
                    continue;
                }

                var refName = Path.GetFileNameWithoutExtension(refPath);
                var refDir = Path.GetDirectoryName(refPath)!;
                var refTargetDirectory = Path.Combine(targetDirectory, refName);

                if (!usedFolderNames.Add(refName))
                {
                    throw new GracefulException(CliCommandStrings.ProjectConvertDuplicateRefFolderName, refTargetDirectory);
                }

                if (Directory.Exists(refTargetDirectory))
                {
                    throw new GracefulException(CliCommandStrings.DirectoryAlreadyExists, refTargetDirectory);
                }

                // Recursively validate transitive refs.
                var refBuilder = new VirtualProjectBuilder(BuildService.Instance, refPath, VirtualProjectBuildingCommand.TargetFramework);
                var result = await refBuilder.CreateProjectInstanceAsync(
                    projectCollection,
                    VirtualProjectBuildingCommand.ThrowingReporter,
                    validateAllDirectives: !_force);
                var refDirectives = result.EvaluatedDirectives;
                await ValidateRefTargetDirectoriesAsync(refDirectives, refDir, visited, usedFolderNames);
            }
        }

        async IAsyncEnumerable<IncludedItem> FindIncludedItemsAsync(
            VirtualProjectBuilder fileBuilder, IProjectInstance fileProjectInstance, string sourceFile)
        {
            string sourceFileDirectory = PathUtilities.EnsureTrailingSlash(Path.GetDirectoryName(sourceFile)!);

            // Include only items we know are files.
            var mapping = await fileBuilder.GetItemMappingAsync(fileProjectInstance, VirtualProjectBuildingCommand.ThrowingReporter);

            var items = mapping.SelectMany(e => fileProjectInstance.Unwrap().GetItems(e.ItemType));

            var topLevelFileNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var item in items)
            {
                // Escape hatch - exclude items that have metadata `ExcludeFromFileBasedAppConversion` set to `true`.
                string include = item.GetMetadataValue("ExcludeFromFileBasedAppConversion");
                if (string.Equals(include, bool.TrueString, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string itemFullPath = Path.GetFullPath(path: item.GetMetadataValue("FullPath"), basePath: sourceFileDirectory);

                // Exclude items that do not exist.
                if (!File.Exists(itemFullPath))
                {
                    continue;
                }

                string itemRelativePath = Path.GetRelativePath(relativeTo: sourceFileDirectory, path: itemFullPath);

                // Files outside the source directory should be copied into the target directory at the top level.
                // Possibly with a number suffix to avoid conflicts.
                // For C# files, this is needed so we can remove directives from them.
                // For others, this is consistent but also we can omit the item groups from the converted project file and keep it simple.
                if (itemRelativePath.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
                {
                    itemRelativePath = Path.GetFileName(itemFullPath);
                    string fileNameWithoutExtension;
                    string extension;
                    if (!topLevelFileNames.Add(itemRelativePath))
                    {
                        fileNameWithoutExtension = Path.GetFileNameWithoutExtension(itemRelativePath);
                        extension = Path.GetExtension(itemRelativePath);

                        var counter = 1;
                        do
                        {
                            counter++;
                            itemRelativePath = $"{fileNameWithoutExtension}_{counter}{extension}";
                        }
                        while (!topLevelFileNames.Add(itemRelativePath));
                    }
                }

                bool fromIncludeDirective = string.Equals(
                    item.GetMetadataValue(VirtualProjectBuilder.FromIncludeDirectiveMetadataName),
                    bool.TrueString,
                    StringComparison.OrdinalIgnoreCase);

                // Do not carry over SDK-inferred metadata such as Link when copying files.
                var metadata = fromIncludeDirective
                    ? item.GetMetadataValue(VirtualProjectBuilder.IncludeDirectiveMetadataNames)
                        .Split(';', StringSplitOptions.RemoveEmptyEntries)
                        .Select(name => (name, ProjectCollection.Escape(item.GetMetadataValue(name))))
                        .ToImmutableArray()
                    : [];

                yield return new IncludedItem(item.ItemType, itemFullPath, itemRelativePath, fromIncludeDirective, metadata);
            }
        }

        ImmutableArray<VirtualProjectBuilder.ExplicitProjectItem> FindExplicitProjectItems(
            string projectFile,
            string outputDirectory,
            string entryPointOutputPath,
            ImmutableArray<IncludedItem> includeItems)
        {
            // The converted project is evaluated after files are copied so SDK defaults can pick up
            // items such as Compile/None/Content naturally. Explicitly write only copied items that are
            // missing from that evaluation, updating metadata on items already included by defaults.
            var candidateItems = includeItems
                .Where(static item => item.FromIncludeDirective)
                .Select(item => (item.ItemType, item.RelativePath, item.Metadata, OutputFullPath: Path.GetFullPath(Path.Combine(outputDirectory, item.RelativePath))))
                .ToArray();

            using var outputProjectCollection = new ProjectCollection();
            var outputProject = ProjectInstance.FromFile(projectFile, new ProjectOptions
            {
                ProjectCollection = outputProjectCollection,
            });

            var automaticallyIncludedItems = new HashSet<ProjectItemKey>(ProjectItemComparer.Instance);
            var itemTypes = candidateItems
                .Select(static item => item.ItemType)
                .Append("Compile")
                .Distinct(StringComparer.OrdinalIgnoreCase);
            foreach (var itemType in itemTypes)
            {
                foreach (var item in outputProject.GetItems(itemType))
                {
                    var fullPath = Path.GetFullPath(item.GetMetadataValue("FullPath"), outputDirectory);
                    automaticallyIncludedItems.Add(new ProjectItemKey(itemType, fullPath));
                }
            }

            var processedItems = new Dictionary<ProjectItemKey, List<ImmutableArray<(string Name, string Value)>>>(ProjectItemComparer.Instance);
            var explicitProjectItems = ImmutableArray.CreateBuilder<VirtualProjectBuilder.ExplicitProjectItem>();

            var entryPointOutputFullPath = Path.GetFullPath(entryPointOutputPath);
            var entryPointKey = new ProjectItemKey("Compile", entryPointOutputFullPath);
            var entryPointMetadata = candidateItems.FirstOrDefault(item =>
                ProjectItemComparer.Instance.Equals(new ProjectItemKey(item.ItemType, item.OutputFullPath), entryPointKey)).Metadata;
            AddExplicitProjectItem("Compile", entryPointOutputFullPath, Path.GetRelativePath(outputDirectory, entryPointOutputFullPath), entryPointMetadata);

            foreach (var item in candidateItems)
            {
                AddExplicitProjectItem(item.ItemType, item.OutputFullPath, item.RelativePath, item.Metadata);
            }

            return explicitProjectItems.ToImmutable();

            void AddExplicitProjectItem(string itemType, string fullPath, string include, ImmutableArray<(string Name, string Value)> metadata)
            {
                var itemKey = new ProjectItemKey(itemType, fullPath);
                if (metadata.IsDefault)
                {
                    metadata = [];
                }

                if (!processedItems.TryGetValue(itemKey, out var previousMetadata))
                {
                    previousMetadata = [];
                    processedItems.Add(itemKey, previousMetadata);
                }

                if (previousMetadata.Any(previous => previous.SequenceEqual(metadata)))
                {
                    return;
                }

                bool isUpdate = previousMetadata.Count == 0 && automaticallyIncludedItems.Contains(itemKey);
                previousMetadata.Add(metadata);
                if (!isUpdate || !metadata.IsEmpty)
                {
                    explicitProjectItems.Add(new VirtualProjectBuilder.ExplicitProjectItem(itemType, include)
                    {
                        IsUpdate = isUpdate,
                        Metadata = metadata,
                    });
                }
            }
        }

        string? DetermineUserSecretsId(ProjectInstance projectInstance)
        {
            var implicitValue = projectInstance.GetPropertyValue("_ImplicitFileBasedProgramUserSecretsId");
            var actualValue = projectInstance.GetPropertyValue("UserSecretsId");
            return implicitValue == actualValue ? actualValue : null;
        }

        ImmutableArray<CSharpDirective> UpdateDirectives(ImmutableArray<CSharpDirective> directives, string? sourceDirectory = null, string? outputDirectory = null)
        {
            sourceDirectory ??= Path.GetDirectoryName(file)!;
            outputDirectory ??= targetDirectory;

            var result = ImmutableArray.CreateBuilder<CSharpDirective>(directives.Length);

            foreach (var directive in directives)
            {
                // Fixup relative project reference paths (they need to be relative to the output directory instead of the source directory,
                // and preserve MSBuild interpolation variables like `$(..)`
                // while also pointing to the project file rather than a directory).
                if (directive is CSharpDirective.Project project)
                {
                    Debug.Assert(project.ExpandedName != null && project.ProjectFilePath != null && project.ProjectFilePath == project.Name);

                    if (Path.IsPathFullyQualified(project.Name))
                    {
                        // If the path is absolute and has no `$(..)` vars, just keep it.
                        if (project.ExpandedName == project.OriginalName)
                        {
                            result.Add(project);
                            continue;
                        }

                        // If the path is absolute and it *starts* with some `$(..)` vars,
                        // turn it into a relative path (it might be in the form `$(ProjectDir)/../Lib`
                        // and we don't want that to be turned into an absolute path in the converted project).
                        //
                        // If the path is absolute but the `$(..)` vars are *inside* of it (like `C:\$(..)\Lib`),
                        // instead of at the start, we can keep those vars, i.e., skip this `if` block.
                        //
                        // The `OriginalName` is absolute if there are no `$(..)` vars at the start.
                        if (!Path.IsPathFullyQualified(project.OriginalName))
                        {
                            project = project.WithName(Path.GetRelativePath(relativeTo: outputDirectory, path: project.Name), CSharpDirective.Project.NameKind.Final);
                            result.Add(project);
                            continue;
                        }
                    }

                    // If the original path is to a directory, just append the resolved file name
                    // but preserve the variables from the original, e.g., `../$(..)/Directory/Project.csproj`.
                    if (Directory.Exists(Path.Combine(sourceDirectory, project.ExpandedName)))
                    {
                        var projectFileName = Path.GetFileName(project.Name);
                        project = project.WithName(Path.Join(project.OriginalName, projectFileName), CSharpDirective.Project.NameKind.Final);
                    }

                    project = project.WithName(Path.GetRelativePath(relativeTo: outputDirectory, path: Path.Combine(sourceDirectory, project.Name)), CSharpDirective.Project.NameKind.Final);
                    result.Add(project);
                    continue;
                }

                // Convert #:ref directives to #:project directives pointing to the referenced file's
                // expected converted project location (i.e., subfolder of the output directory named after the .cs file).
                if (directive is CSharpDirective.Ref refDirective)
                {
                    var refPath = refDirective.ResolvedPath ?? Path.GetFullPath(Path.Combine(sourceDirectory, refDirective.Name.Replace('\\', '/')));
                    var refName = Path.GetFileNameWithoutExtension(refPath);

                    // The referenced file's converted project is expected at: <targetDirectory>/<refName>/<refName>.csproj
                    var convertedProjectPath = Path.Combine(targetDirectory, refName, refName + ".csproj");
                    var relativePath = Path.GetRelativePath(relativeTo: outputDirectory, path: convertedProjectPath);

                    result.Add(new CSharpDirective.Project(refDirective.Info, relativePath)
                    {
                        OriginalName = refDirective.OriginalName,
                        Metadata = refDirective.Metadata,
                    });
                    continue;
                }

                if (directive is CSharpDirective.IncludeOrExclude)
                {
                    continue;
                }

                result.Add(directive);
            }

            return result.DrainToImmutable();
        }

        IEnumerable<(string name, string value)> GetDefaultProperties(ProjectInstance projectInstance)
        {
            foreach (var (name, defaultValue) in VirtualProjectBuilder.GetDefaultProperties(VirtualProjectBuildingCommand.TargetFramework))
            {
                string projectValue = projectInstance.GetPropertyValue(name);
                if (string.Equals(projectValue, defaultValue, StringComparison.OrdinalIgnoreCase))
                {
                    yield return (name, defaultValue);
                }
            }
        }
    }

    private sealed record ConvertedFile(
        ImmutableArray<CSharpDirective> EvaluatedDirectives,
        ImmutableArray<IncludedItem> IncludeItems);

    private readonly record struct IncludedItem(
        string ItemType,
        string FullPath,
        string RelativePath,
        bool FromIncludeDirective,
        ImmutableArray<(string Name, string Value)> Metadata);

    private readonly record struct ProjectItemKey(string ItemType, string FullPath);

    private sealed class ProjectItemComparer : IEqualityComparer<ProjectItemKey>
    {
        public static ProjectItemComparer Instance { get; } = new();

        private ProjectItemComparer() { }

        public bool Equals(ProjectItemKey x, ProjectItemKey y)
        {
            return string.Equals(x.ItemType, y.ItemType, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(x.FullPath, y.FullPath, StringComparison.OrdinalIgnoreCase);
        }

        public int GetHashCode(ProjectItemKey obj)
        {
            return HashCode.Combine(
                StringComparer.OrdinalIgnoreCase.GetHashCode(obj.ItemType),
                StringComparer.OrdinalIgnoreCase.GetHashCode(obj.FullPath));
        }
    }

    private string DetermineOutputDirectory(string file)
    {
        string defaultValue = Path.ChangeExtension(file, null);
        string defaultValueRelative = Path.GetRelativePath(relativeTo: Environment.CurrentDirectory, defaultValue);

        string targetDirectory;

        // Use CLI-provided output directory if specified
        if (_outputDirectory != null)
        {
            targetDirectory = _outputDirectory;
        }
        // In interactive mode, prompt for output directory
        else if (_interactive)
        {
            try
            {
                var prompt = new TextPrompt<string>(string.Format(CliCommandStrings.ProjectConvertAskForOutputDirectory, defaultValueRelative))
                    .AllowEmpty()
                    .Validate(path =>
                    {
                        // Determine the actual path to validate
                        string pathToValidate = string.IsNullOrWhiteSpace(path) ? defaultValue : Path.GetFullPath(path);

                        if (Directory.Exists(pathToValidate))
                        {
                            return ValidationResult.Error(string.Format(CliCommandStrings.DirectoryAlreadyExists, pathToValidate));
                        }

                        return ValidationResult.Success();
                    });

                var answer = Spectre.Console.AnsiConsole.Prompt(prompt);
                targetDirectory = string.IsNullOrWhiteSpace(answer) ? defaultValue : Path.GetFullPath(answer);
            }
            catch (Exception)
            {
                targetDirectory = defaultValue;
            }
        }
        // Non-interactive mode, use default
        else
        {
            targetDirectory = defaultValue;
        }

        // Validate that directory doesn't exist
        if (Directory.Exists(targetDirectory))
        {
            throw new GracefulException(CliCommandStrings.DirectoryAlreadyExists, targetDirectory);
        }

        return targetDirectory;
    }

    private static bool IsPathWithinDirectory(string directory, string path)
    {
        string? resolvedDirectory = ResolveDirectorySymbolicLinks(directory);
        string fullPath = Path.GetFullPath(path);
        string? resolvedPathDirectory = ResolveDirectorySymbolicLinks(Path.GetDirectoryName(fullPath)!);
        if (resolvedDirectory is null || resolvedPathDirectory is null)
        {
            return false;
        }

        string resolvedPath = Path.Combine(resolvedPathDirectory, Path.GetFileName(fullPath));
        string relativePath = Path.GetRelativePath(resolvedDirectory, resolvedPath);
        return relativePath != ".."
            && !relativePath.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
            && !Path.IsPathRooted(relativePath);
    }

    private static string? ResolveDirectorySymbolicLinks(string directory)
    {
        string fullPath = Path.GetFullPath(directory);
        string? root = Path.GetPathRoot(fullPath);
        if (string.IsNullOrEmpty(root))
        {
            return fullPath;
        }

        string current = root;
        string[] segments = fullPath[root.Length..].Split(
            [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
            StringSplitOptions.RemoveEmptyEntries);
        try
        {
            foreach (string segment in segments)
            {
                current = Path.Combine(current, segment);
                if (Directory.Exists(current))
                {
                    var directoryInfo = new DirectoryInfo(current);
                    if (directoryInfo.LinkTarget is not null)
                    {
                        current = directoryInfo.ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? current;
                    }
                }
            }
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }

        return current;
    }

    private bool TryAskForDeleteSource()
    {
        if (!_interactive)
        {
            return false;
        }

        try
        {
            var choice = Spectre.Console.AnsiConsole.Prompt(
                new SelectionPrompt<string>()
                    .Title($"[cyan]{Markup.Escape(CliCommandStrings.ProjectConvertAskDeleteSource)}[/]")
                    .AddChoices([CliCommandStrings.ProjectConvertDeleteSourceChoiceYes, CliCommandStrings.ProjectConvertDeleteSourceChoiceNo])
            );

            return choice == CliCommandStrings.ProjectConvertDeleteSourceChoiceYes;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
