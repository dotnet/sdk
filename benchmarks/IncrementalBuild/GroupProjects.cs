// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Xml.Linq;

namespace IncrementalBuild;

internal static class GroupProjects
{
    public static string Migrate(string entry, string destination, int groups)
    {
        entry = Path.GetFullPath(entry);
        destination = Path.TrimEndingDirectorySeparator(Path.GetFullPath(destination));
        if (Path.Exists(destination))
        {
            throw new IOException($"Destination already exists: {destination}");
        }

        string root = new FileInfo(entry).Directory?.Parent?.FullName ??
            throw new InvalidDataException($"Expected an entry project in a sibling directory: {entry}");
        CheckAncestors(root);
        CheckAncestors(destination);
        List<ProjectGraph> graph = ProjectGraph.Read(entry) ??
            throw new InvalidDataException($"Unsupported SDK project graph: {entry}");
        if (groups < 1 || groups > graph.Count - 2)
        {
            throw new ArgumentOutOfRangeException(nameof(groups), "Choose between one and the number of libraries.");
        }

        // Read returns dependencies first, but Dependencies includes transitive edges.
        // Check the exact direct references before replacing any project files.
        ProjectGraph app = graph[^1];
        ProjectGraph shared = graph[0];
        ProjectGraph[] libraries = [.. graph.Skip(1).SkipLast(1).OrderBy(p => p.Name, StringComparer.Ordinal)];
        string[] names = [.. Enumerable.Range(0, groups).Select(i => $"Group{i}")];
        var reserved = names.ToHashSet(StringComparer.OrdinalIgnoreCase);
        CheckProject(app, app.Framework, true, libraries);
        CheckProject(shared, app.Framework, false, []);
        foreach (ProjectGraph library in libraries)
        {
            CheckProject(library, app.Framework, false, [shared]);
        }

        var sources = new Dictionary<ProjectGraph, string[]>();
        foreach (ProjectGraph project in graph)
        {
            string folder = Path.GetFileName(project.DirectoryPath);
            if (Path.GetDirectoryName(project.DirectoryPath) != root ||
                destination.StartsWith(project.DirectoryPath + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
                !SimpleName(folder) || !SimpleName(project.Name) || reserved.Contains(project.Name) || reserved.Contains(folder))
            {
                throw new InvalidDataException($"Expected distinct sibling projects outside the destination: {project.FileName}");
            }

            sources.Add(project, [.. Sources(project, new DirectoryInfo(project.DirectoryPath))]);
        }

        string sharedPath = Path.Combine(destination, Path.GetRelativePath(root, shared.FileName));
        string appPath = Path.Combine(destination, Path.GetRelativePath(root, app.FileName));
        string[] projects = [.. names.Select(name => Path.Combine(destination, name, name + ".csproj"))];
        CopySources(shared, Path.GetDirectoryName(sharedPath)!);
        File.Copy(shared.FileName, sharedPath);
        CopySources(app, Path.GetDirectoryName(appPath)!);
        for (int i = 0; i < libraries.Length; i++)
        {
            CopySources(libraries[i], Path.Combine(destination, names[i % groups], libraries[i].Name));
        }
        foreach (string project in projects)
        {
            WriteProject(project, false, [sharedPath]);
        }
        WriteProject(appPath, true, projects);
        return appPath;

        void CopySources(ProjectGraph project, string folder)
        {
            Directory.CreateDirectory(folder);
            foreach (string source in sources[project])
            {
                string target = Path.Combine(folder, Path.GetRelativePath(project.DirectoryPath, source));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(source, target);
            }
        }

        void WriteProject(string path, bool executable, IEnumerable<string> references)
        {
            var xml = new XElement("Project", new XAttribute("Sdk", "Microsoft.NET.Sdk"),
                new XElement("PropertyGroup", executable ? new XElement("OutputType", "Exe") : null,
                    new XElement("TargetFramework", app.Framework)),
                new XElement("ItemGroup", references.Select(reference =>
                    new XElement("ProjectReference", new XAttribute("Include",
                        Path.GetRelativePath(Path.GetDirectoryName(path)!, reference))))));
            using var stream = new FileStream(path, FileMode.CreateNew);
            xml.Save(stream);
        }
    }

    private static void CheckProject(ProjectGraph project, string? framework, bool executable, ProjectGraph[] references)
    {
        XElement root = XElement.Load(project.FileName);
        XElement[] properties = [.. root.Elements("PropertyGroup").Elements()];
        var expected = references.Select(p => Path.GetRelativePath(project.DirectoryPath, p.FileName).Replace('\\', '/'))
            .ToHashSet();
        foreach (XElement item in root.Elements("ItemGroup").Elements())
        {
            if (item.Name != "ProjectReference" || !expected.Remove(item.Attribute("Include")!.Value.Replace('\\', '/')))
            {
                throw new InvalidDataException($"Unexpected item {item.Name} in {project.FileName}");
            }
        }
        if (!project.PlainSdk || string.IsNullOrEmpty(framework) || project.Framework != framework ||
            root.Elements().Append(root).Nodes().OfType<XText>().Any(t => !string.IsNullOrWhiteSpace(t.Value)) ||
            properties.Count(p => p.Name == "TargetFramework") != 1 ||
            properties.Any(p => p.Name != "TargetFramework" && p.Name != "OutputType") ||
            properties.Count(p => p.Name == "OutputType") > 1 ||
            (properties.FirstOrDefault(p => p.Name == "OutputType")?.Value ?? "Library") != (executable ? "Exe" : "Library") ||
            expected.Count != 0)
        {
            throw new InvalidDataException($"Expected only matching TargetFramework, OutputType and App → libraries → shared references: {project.FileName}");
        }
    }

    private static bool SimpleName(string name) =>
        name.Length > 0 && !name.StartsWith('.') && !name.EndsWith('.') && name == name.Trim() &&
        !name.Equals("bin", StringComparison.OrdinalIgnoreCase) && !name.Equals("obj", StringComparison.OrdinalIgnoreCase) &&
        name.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.' or ' ');

    private static IEnumerable<string> Sources(ProjectGraph project, DirectoryInfo folder)
    {
        if (folder.LinkTarget != null)
        {
            throw new InvalidDataException($"Unsupported link: {folder.FullName}");
        }
        foreach (FileSystemInfo item in folder.EnumerateFileSystemInfos())
        {
            if (item.LinkTarget != null)
            {
                throw new InvalidDataException($"Unsupported link: {item.FullName}");
            }
            if (item.FullName == project.FileName ||
                (item is DirectoryInfo && folder.FullName == project.DirectoryPath && item.Name is "bin" or "obj"))
            {
                continue;
            }
            if (SimpleName(item.Name) && item is DirectoryInfo subdirectory)
            {
                foreach (string source in Sources(project, subdirectory))
                {
                    yield return source;
                }
            }
            else if (SimpleName(item.Name) && item.Extension == ".cs")
            {
                yield return item.FullName;
            }
            else
            {
                throw new InvalidDataException($"Expected only C# sources: {item.FullName}");
            }
        }
    }

    private static void CheckAncestors(string path)
    {
        if (path.IndexOfAny([';', '$', '%', '@', '*', '?', '"', '\n', '\r']) >= 0 ||
            (Path.DirectorySeparatorChar != '\\' && path.Contains('\\')))
        {
            throw new InvalidDataException($"Expected literal path: {path}");
        }
        for (DirectoryInfo? dir = new(path); dir != null; dir = dir.Parent)
        {
            if (dir.LinkTarget != null || File.Exists(dir.FullName))
            {
                throw new InvalidDataException($"Expected ordinary directory: {dir.FullName}");
            }
            foreach (string name in new[] { "global.json", ".editorconfig", ".globalconfig", "NuGet.Config",
                "NuGet.config", "nuget.config", "Directory.Build.props", "Directory.Build.targets",
                "Directory.Build.rsp", "Directory.Packages.props" })
            {
                string input = Path.Combine(dir.FullName, name);
                if (Path.Exists(input))
                {
                    throw new InvalidDataException($"Unsupported implicit input: {input}");
                }
            }
        }
    }
}
