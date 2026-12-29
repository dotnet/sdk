// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Immutable;
using Microsoft.CodeAnalysis.Tools.Formatters;
using Microsoft.CodeAnalysis.Tools.Utilities;

namespace Microsoft.CodeAnalysis.Tools.Workspaces
{
    internal sealed partial class FolderWorkspace : Workspace
    {
        private static class FolderSolutionLoader
        {
            private static ImmutableArray<ProjectLoader> ProjectLoaders
                => ImmutableArray.Create<ProjectLoader>(new CSharpProjectLoader(), new VisualBasicProjectLoader());

            public static SolutionInfo LoadSolutionInfo(string folderPath, SourceFileMatcher fileMatcher)
            {
                var absoluteFolderPath = Path.GetFullPath(folderPath, Directory.GetCurrentDirectory());

                var filePaths = GetMatchingFilePaths(absoluteFolderPath, fileMatcher);
                var editorConfigPaths = EditorConfigFinder.GetEditorConfigPathsForFiles(filePaths);

                var projectInfos = ImmutableArray.CreateBuilder<ProjectInfo>(ProjectLoaders.Length);

                // Create projects for each of the supported languages.
                foreach (var loader in ProjectLoaders)
                {
                    var projectInfo = loader.LoadProjectInfo(folderPath, filePaths, editorConfigPaths);
                    if (projectInfo is null)
                    {
                        continue;
                    }

                    projectInfos.Add(projectInfo);
                }

                var additionalFilePaths = filePaths
                    .Where(path => FormatterUtilities.IsAdditionalFormattableFilePath(path) &&
                        (!fileMatcher.IsDefaultInclude || !IsIgnoredAdditionalFilePath(absoluteFolderPath, path)))
                    .ToImmutableArray();

                if (!additionalFilePaths.IsEmpty)
                {
                    if (projectInfos.Count == 0)
                    {
                        var projectId = ProjectId.CreateNewId(debugName: folderPath);
                        var projectInfo = ProjectInfo.Create(
                            projectId,
                            version: default,
                            name: "AdditionalFiles.csproj",
                            assemblyName: folderPath,
                            LanguageNames.CSharp,
                            filePath: folderPath,
                            additionalDocuments: ProjectLoader.CreateDocumentInfos(projectId, additionalFilePaths))
                            .WithAnalyzerConfigDocuments(ProjectLoader.CreateDocumentInfos(projectId, editorConfigPaths));
                        projectInfos.Add(projectInfo);
                    }
                    else
                    {
                        var primaryProject = projectInfos[0];
                        projectInfos[0] = primaryProject.WithAdditionalDocuments(
                            ProjectLoader.CreateDocumentInfos(primaryProject.Id, additionalFilePaths));
                    }
                }

                // Construct workspace from loaded project infos.
                return SolutionInfo.Create(
                    SolutionId.CreateNewId(debugName: absoluteFolderPath),
                    version: default,
                    absoluteFolderPath,
                    projectInfos);
            }

            private static ImmutableArray<string> GetMatchingFilePaths(string folderPath, SourceFileMatcher fileMatcher)
            {
                // If only file paths were given to be included, then avoid matching against all
                // the files beneath the folderPath and instead check if the specified files exist.
                if (fileMatcher.Exclude.IsDefaultOrEmpty && AreAllFilePaths(fileMatcher.Include))
                {
                    return ValidateFilePaths(folderPath, fileMatcher.Include);
                }

                return fileMatcher.GetResultsInFullPath(folderPath).ToImmutableArray();

                static bool AreAllFilePaths(ImmutableArray<string> globs)
                {
                    for (var index = 0; index < globs.Length; index++)
                    {
                        // The FileSystemGlobbing.Matcher only supports the '*' wildcard and paths
                        // ending in a directory separator are treated as folder paths.
                        if (globs[index].Contains('*') ||
                            globs[index].EndsWith('\\') ||
                            globs[index].EndsWith('/'))
                        {
                            return false;
                        }
                    }

                    return true;
                }

                static ImmutableArray<string> ValidateFilePaths(string folderPath, ImmutableArray<string> paths)
                {
                    var filePaths = ImmutableArray.CreateBuilder<string>(paths.Length);
                    for (var index = 0; index < paths.Length; index++)
                    {
                        var filePath = Path.GetFullPath(paths[index], folderPath);
                        if (File.Exists(filePath))
                        {
                            filePaths.Add(filePath);
                        }
                    }

                    return filePaths.ToImmutable();
                }
            }

            private static bool IsIgnoredAdditionalFilePath(string rootFolderPath, string filePath)
            {
                var fileName = Path.GetFileName(filePath);
                if (fileName.Contains(".min.", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                var relativePath = Path.GetRelativePath(rootFolderPath, filePath);
                var segments = relativePath.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                for (var i = 0; i < segments.Length - 1; i++)
                {
                    var segment = segments[i];
                    if (string.Equals(segment, "node_modules", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(segment, "bin", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(segment, "obj", StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }

                    if (i + 1 < segments.Length - 1 &&
                        string.Equals(segment, "wwwroot", StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(segments[i + 1], "lib", StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }

                return false;
            }
        }
    }
}
