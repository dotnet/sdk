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
    public string? Framework { get; private set; }
    public bool Executable { get; private set; }
    public bool HasPackages { get; private set; }
    public bool PlainSdk { get; private set; }

    // The SDK can derive a resource's manifest name from the first type in its
    // sibling .cs file. A cached compiler command cannot replay that decision.
    public static bool IsSupportedInput(string path) =>
        !path.EndsWith(".resx", StringComparison.OrdinalIgnoreCase) &&
        !path.EndsWith(".csproj.user", StringComparison.OrdinalIgnoreCase);

    private static bool IsLiteralPath(string path) =>
        path.Length > 0 && path == path.Trim() &&
        path.IndexOfAny([';', '$', '%', '@', '*', '?', '"', '\n', '\r']) < 0;

    public static List<ProjectGraph>? Read(string entry, bool allowPackages = false)
    {
        var graph = new List<ProjectGraph>();
        var visited = new HashSet<string>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var directories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!Visit(entry))
        {
            return null;
        }

        foreach (string directory in directories)
        {
            for (string? parent = Path.GetDirectoryName(directory); parent != null; parent = Path.GetDirectoryName(parent))
            {
                if (directories.Contains(parent))
                {
                    return null;
                }
            }
        }

        return graph;

        bool Visit(string path)
        {
            if (!visited.Add(path))
            {
                return graph.Any(p => p.FileName == path);
            }

            var project = new ProjectGraph(path, []);
            if (!names.Add(project.Name) || !directories.Add(project.DirectoryPath) ||
                !File.Exists(path) || !path.EndsWith(".csproj", StringComparison.Ordinal) || !IsLiteralPath(path))
            {
                return false;
            }

            XElement root = XElement.Load(path);
            string? sdk = (string?)root.Attribute("Sdk");
            if (root.Name != "Project" || root.Attributes().Count() != 1 ||
                sdk is not ("Microsoft.NET.Sdk" or "Microsoft.NET.Sdk.Web" or "Microsoft.NET.Sdk.Razor" or "Microsoft.NET.Sdk.Worker"))
            {
                return false;
            }
            project.PlainSdk = sdk == "Microsoft.NET.Sdk";
            project.Executable = sdk is "Microsoft.NET.Sdk.Web" or "Microsoft.NET.Sdk.Worker";

            var packages = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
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
                        if (child.Name == "TargetFramework")
                        {
                            project.Framework = child.Value;
                        }
                        if (child.Name == "OutputType")
                        {
                            project.Executable = child.Value.Equals("Exe", StringComparison.OrdinalIgnoreCase);
                        }
                        if (child.HasAttributes || child.Name.LocalName is not
                            ("TargetFramework" or "OutputType" or "Nullable" or "ImplicitUsings" or "Optimize"
                            or "AllowUnsafeBlocks" or "LangVersion" or "TreatWarningsAsErrors" or "RootNamespace"
                            or "AspNetCoreHostingModel" or "BlazorDisableThrowNavigationException" or "AddRazorSupportForMvc"
                            or "UserSecretsId" or "InvariantGlobalization" or "EnableNETAnalyzers" or "AnalysisLevel") ||
                            child.Value.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('.' or '_' or '-')))
                        {
                            return false;
                        }
                    }
                    else if (child.Name.LocalName is "FrameworkReference" or "SupportedPlatform")
                    {
                        if (child.Attributes().Count() != 1 || !string.IsNullOrWhiteSpace(child.Value) ||
                            (string?)child.Attribute("Include") != (child.Name == "FrameworkReference" ? "Microsoft.AspNetCore.App" : "browser"))
                        {
                            return false;
                        }
                    }
                    else if (allowPackages && child.Name == "PackageReference")
                    {
                        if (!string.IsNullOrWhiteSpace(child.Value) ||
                            (string?)child.Attribute("Include") is not string id ||
                            child.Attributes().Any(a => a.Name != "Include" && a.Name != "Version") ||
                            ((string?)child.Attribute("Version") ?? SharedSettings.CentralVersion(path, id)) is not string version ||
                            !PackageInputs.IsPinned(id, version) || !packages.Add(id))
                        {
                            return false;
                        }
                        project.HasPackages = true;
                    }
                    else
                    {
                        // Reject item lists and expressions before ".." normalization
                        // can erase them and leave a different, apparently valid path.
                        if (child.Name != "ProjectReference" || child.Attributes().Count() != 1 ||
                            !string.IsNullOrWhiteSpace(child.Value) ||
                            (string?)child.Attribute("Include") is not string include || !IsLiteralPath(include))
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
