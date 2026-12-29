// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Xml.Linq;

namespace IncrementalBuild;

// An eligibility check, not a second project evaluator. Only literal, default-layout
// projects can opt in. The SDK still supplies the actual inputs and command line.
internal sealed record ProjectGraph(string FileName, HashSet<string> Dependencies)
{
    public string DirectoryPath => Path.GetDirectoryName(FileName)!;
    public string Name => Path.GetFileNameWithoutExtension(FileName);

    public static List<ProjectGraph>? Read(string entry)
    {
        var graph = new List<ProjectGraph>();
        var visited = new HashSet<string>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!Visit(entry) || graph.Any(p => graph.Any(q =>
            q != p && q.DirectoryPath.StartsWith(p.DirectoryPath + Path.DirectorySeparatorChar, StringComparison.Ordinal))))
        {
            return null;
        }

        return graph;

        bool Visit(string path)
        {
            if (!visited.Add(path))
            {
                return graph.Any(p => p.FileName == path);
            }

            var project = new ProjectGraph(path, []);
            if (!names.Add(project.Name) || !File.Exists(path) || !path.EndsWith(".csproj", StringComparison.Ordinal)
                || path.IndexOfAny([';', '$', '%', '*', '?', '"', '\n', '\r']) >= 0)
            {
                return false;
            }

            XElement root = XElement.Load(path);
            if (root.Name != "Project" || root.Attributes().Count() != 1 ||
                (string?)root.Attribute("Sdk") != "Microsoft.NET.Sdk")
            {
                return false;
            }

            foreach (XElement group in root.Elements())
            {
                if (group.HasAttributes || group.Name.Namespace != XNamespace.None ||
                    group.Name.LocalName is not ("PropertyGroup" or "ItemGroup"))
                {
                    return false;
                }

                foreach (XElement child in group.Elements())
                {
                    if (child.HasElements || child.Name.Namespace != XNamespace.None)
                    {
                        return false;
                    }

                    if (group.Name == "PropertyGroup")
                    {
                        if (child.HasAttributes || child.Name.LocalName is not
                            ("TargetFramework" or "OutputType" or "Nullable" or "ImplicitUsings" or "Optimize"
                            or "AllowUnsafeBlocks" or "LangVersion" or "TreatWarningsAsErrors") ||
                            child.Value.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '.'))
                        {
                            return false;
                        }
                    }
                    else
                    {
                        if (child.Name != "ProjectReference" || child.Attributes().Count() != 1 ||
                            (string?)child.Attribute("Include") is not { Length: > 0 } include)
                        {
                            return false;
                        }

                        string dependency = Path.GetFullPath(include.Replace('\\', '/'), project.DirectoryPath);
                        if (!Visit(dependency))
                        {
                            return false;
                        }
                        project.Dependencies.Add(dependency);
                        project.Dependencies.UnionWith(graph.Single(p => p.FileName == dependency).Dependencies);
                    }
                }
            }

            graph.Add(project);
            return true;
        }
    }
}
