// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace IncrementalBuild;

internal static class SharedSettings
{
    private const string PackagesFile = "Directory.Packages.props";

    public static bool IsSupported(string path) => Path.GetFileName(path) switch
    {
        "Directory.Build.props" => Load(path) is XElement root && root.Elements().All(group =>
            group.Name == "PropertyGroup" && group.Elements().All(IsCompilerSetting)),
        PackagesFile => ReadPackages(path) != null,
        _ => false
    };

    public static string? CentralVersion(string projectFile, string packageId)
    {
        try
        {
            var project = new FileInfo(projectFile);
            if (project.LinkTarget != null)
            {
                return null;
            }

            for (DirectoryInfo? directory = project.Directory; directory != null; directory = directory.Parent)
            {
                if (directory.Attributes.HasFlag(FileAttributes.ReparsePoint))
                {
                    return null;
                }

                // The nearest file shadows all ancestors, even if unsupported or missing this ID.
                string path = Path.Combine(directory.FullName, PackagesFile);
                if (new FileInfo(path).Attributes != (FileAttributes)(-1))
                {
                    return ReadPackages(path)?.GetValueOrDefault(packageId);
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
        return null;
    }

    private static XElement? Load(string path)
    {
        try
        {
            var file = new FileInfo(path);
            if ((file.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0)
            {
                return null;
            }
            for (DirectoryInfo? directory = file.Directory; directory != null; directory = directory.Parent)
            {
                if (directory.Attributes.HasFlag(FileAttributes.ReparsePoint))
                {
                    return null;
                }
            }

            using var stream = file.OpenRead();
            using var reader = XmlReader.Create(stream, new XmlReaderSettings { IgnoreComments = true, IgnoreWhitespace = true });
            XElement root = XElement.Load(reader);
            return root.Name == "Project" && IsContainer(root) && root.Elements().All(IsContainer) ? root : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or XmlException)
        {
            return null;
        }

        static bool IsContainer(XElement element) => !element.HasAttributes && element.Nodes().All(n => n is XElement);
    }

    private static bool IsLiteral(XElement property) =>
        property.Name.Namespace == XNamespace.None && !property.HasAttributes &&
        property.FirstNode is XText && property.FirstNode == property.LastNode;

    private static bool IsCompilerSetting(XElement setting)
    {
        if (!IsLiteral(setting))
        {
            return false;
        }

        string value = setting.Value.ToLowerInvariant();
        return setting.Name.LocalName switch
        {
            "TargetFramework" => Regex.IsMatch(value, @"\Anet[1-9][0-9]*\.[0-9]+\z"),
            "Nullable" => value is "enable" or "disable" or "annotations" or "warnings",
            "ImplicitUsings" => value is "enable" or "disable" or "true" or "false",
            "LangVersion" => value is "default" or "preview" or "latest" or "latestmajor" ||
                Regex.IsMatch(value, @"\A[0-9]+(?:\.[0-9]+)?\z"),
            "Optimize" or "AllowUnsafeBlocks" or "CheckForOverflowUnderflow" or "Deterministic" or
                "TreatWarningsAsErrors" => value is "true" or "false",
            "WarningLevel" => value.Length > 0 && value.All(char.IsAsciiDigit),
            "NoWarn" or "WarningsAsErrors" or "WarningsNotAsErrors" =>
                Regex.IsMatch(value, @"\A[a-z0-9]+(?:[;, ]+[a-z0-9]+)*\z"),
            _ => false
        };
    }

    private static Dictionary<string, string>? ReadPackages(string path)
    {
        if (Load(path) is not XElement root)
        {
            return null;
        }

        bool managed = false;
        var versions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (XElement group in root.Elements())
        {
            if (group.Name == "PropertyGroup")
            {
                foreach (XElement property in group.Elements())
                {
                    if (managed || property.Name != "ManagePackageVersionsCentrally" || !IsLiteral(property) ||
                        !property.Value.Equals("true", StringComparison.OrdinalIgnoreCase))
                    {
                        return null;
                    }
                    managed = true;
                }
            }
            else if (group.Name == "ItemGroup")
            {
                foreach (XElement item in group.Elements())
                {
                    if (item.Name != "PackageVersion" || item.Nodes().Any() || item.Attributes().Count() != 2 ||
                        (string?)item.Attribute("Include") is not string id ||
                        (string?)item.Attribute("Version") is not string version ||
                        !PackageInputs.IsPinned(id, version) || !versions.TryAdd(id, version))
                    {
                        return null;
                    }
                }
            }
            else
            {
                return null;
            }
        }
        return managed ? versions : null;
    }
}
