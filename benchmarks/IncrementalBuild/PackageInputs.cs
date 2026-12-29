// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace IncrementalBuild;

internal static class PackageInputs
{
    private const string WebAssets = "Microsoft.AspNetCore.App.Internal.Assets/11.0.1";

    // Only these reviewed package contents may introduce analyzers, SDK imports
    // or RID assets. The package ID alone doesn't constrain what the targets do.
    private static readonly Dictionary<string, string> s_reviewed = new()
    {
        [WebAssets] = "zg+7eHdQl5MJqpSFvLN/SyfuxiMo7nM3QZY9KnOU8J1uZQ6aPToYYr58Qrmhp4pVHfxvpms5dP4dkSwsIZvO9g==",
        ["Microsoft.AspNetCore.OpenApi/11.0.1"] = "irgiFC7FDQQ9vCesP2UCAeg1KnaPEzLxiQEvKhMUAAwVvac6DEewMzMegTIzspRn0GntGTBg8TSXb+dwzDOWnw==",
        ["Microsoft.Extensions.Configuration.Binder/11.0.1"] = "H3EzAXLouOgHWykxMOhZso9g4+VR1nn/Wut0xzNerVdNDtaypiIFw6lCV+mChstHLv09LMvrtAV93VRRj2HPSw==",
        ["Microsoft.Extensions.Configuration.UserSecrets/11.0.1"] = "HOKyZ1ndHCQZTuFhxf+dWKkzA+Os0sbLl25N70tKSXldJI3VOUx2gSAdwrXwwbdcH/nVr6pugvZhWgNmRyhrLQ==",
        ["System.Diagnostics.EventLog/11.0.1"] = "Wv979ZuULHO6tPZKue5W5BHfDUQ5CraE5R5YlcFyzruqTssOT4ePSmo1Y6aTCHZu3WF6LukqeXQ+OOKwsgvxXg==",
        ["Microsoft.AspNetCore.Components.Analyzers/11.0.1"] = "A8AQr1BGQ2Yr1sodVkX4cboBc1L5p+/RpJqT9lh4NB4xSEcK4d5io/Z/OTrQRp92PmYUtg1VVWRQIFzx4PYP6w==",
        ["Microsoft.Extensions.Validation/11.0.1"] = "jSBISHeSalQS+MHlKZyF8M2V729qH+dr96bsKTipoLXlrlUCMFhaoscMJqhdffBpd5Q1foSYEajG0MRoZcy1GQ=="
    };

    internal static bool IsPinned(string id, string version) =>
        Regex.IsMatch(id, @"\A[A-Za-z0-9][A-Za-z0-9_.-]*\z") &&
        Regex.IsMatch(Unwrap(version), @"\A[0-9]+\.[0-9]+\.[0-9]+(?:-[A-Za-z0-9-]+(?:\.[A-Za-z0-9-]+)*)?\z");

    private static string Unwrap(string version) =>
        version.StartsWith('[') && version.EndsWith(']') ? version[1..^1] : version;

    // Run after SDK Rebuild for every project, including consumers of transitive packages.
    // As with SDK packs, the external NuGet cache is trusted and not watched. Its location,
    // extracted files and restore resolution (including sources) must not change in-session.
    internal static bool CanReplay(string projectFile)
    {
        try
        {
            string obj = Path.Combine(Path.GetDirectoryName(projectFile)!, "obj");
            var imports = new HashSet<string>();
            using var stream = File.OpenRead(Path.Combine(obj, "project.assets.json"));
            using var document = JsonDocument.Parse(stream, new() { AllowDuplicateProperties = false });
            JsonElement assets = document.RootElement;
            JsonElement restore = assets.GetProperty("project").GetProperty("restore");
            JsonElement targets = assets.GetProperty("targets");
            JsonElement libraries = assets.GetProperty("libraries");
            JsonElement folders = assets.GetProperty("packageFolders");
            if (!assets.GetProperty("version").TryGetInt32(out int format) || format != 4 ||
                restore.GetProperty("projectPath").GetString() != projectFile ||
                restore.GetProperty("packagesPath").GetString() is not string cache ||
                !Path.IsPathFullyQualified(cache) || folders.GetPropertyCount() != 1 || !folders.TryGetProperty(cache, out _) ||
                targets.GetPropertyCount() != 1)
            {
                return false;
            }

            JsonProperty framework = targets.EnumerateObject().Single();
            if (framework.Name.Contains('/') || framework.Value.GetPropertyCount() != libraries.GetPropertyCount())
            {
                return false;
            }

            var resolved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var outputs = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Path.GetFileNameWithoutExtension(projectFile) + ".dll" };
            foreach (JsonProperty library in libraries.EnumerateObject())
            {
                JsonElement entry = framework.Value.GetProperty(library.Name);
                string? type = library.Value.GetProperty("type").GetString();
                bool reviewed = type == "package" && s_reviewed.TryGetValue(library.Name, out string? hash) &&
                    library.Value.GetProperty("sha512").GetString() == hash;
                bool webAssets = reviewed && library.Name == WebAssets;
                if (entry.GetProperty("type").GetString() != type ||
                    entry.EnumerateObject().Any(p => p.Name is not ("type" or "dependencies" or "compile" or "runtime") &&
                        !(reviewed && p.Name is "frameworkReferences" or "runtimeTargets") &&
                        !(webAssets && p.Name == "buildMultiTargeting") &&
                        !(p.Name == "build" && (reviewed || p.Value.EnumerateObject().All(f => f.Name.EndsWith("/_._", StringComparison.Ordinal)))) &&
                        !(type == "project" && p.Name == "framework")))
                {
                    return false;
                }
                if (type == "project")
                {
                    if (library.Value.GetProperty("msbuildProject").GetString() is not string path ||
                        !outputs.Add(Path.GetFileNameWithoutExtension(path) + ".dll"))
                    {
                        return false;
                    }
                    continue;
                }

                if (type != "package" || library.Name.Split('/') is not [string id, string version] ||
                    !IsPinned(id, version) || library.Value.GetProperty("path").GetString() != library.Name.ToLowerInvariant())
                {
                    return false;
                }

                // Analyzers and generators can appear only in the package file inventory,
                // not in the selected target. Check both, including indirect dependencies.
                var files = new HashSet<string>();
                foreach (JsonElement item in library.Value.GetProperty("files").EnumerateArray())
                {
                    if (item.GetString() is not string file || (!reviewed && !IsLibraryFile(file)) || !files.Add(file))
                    {
                        return false;
                    }
                }
                if (reviewed && entry.TryGetProperty("build", out JsonElement build))
                {
                    foreach (JsonProperty asset in build.EnumerateObject())
                    {
                        if (files.Contains(asset.Name) && Path.GetExtension(asset.Name) is ".targets" or ".props")
                        {
                            imports.Add("$(NuGetPackageRoot)" + library.Name.ToLowerInvariant() + "/" + asset.Name);
                        }
                    }
                }
                resolved.Add(library.Name);
                if (webAssets || (reviewed && library.Name == "Microsoft.AspNetCore.Components.Analyzers/11.0.1"))
                {
                    continue;
                }
                // Replay deploys project outputs by name. Never overwrite a package assembly.
                JsonElement compile = entry.GetProperty("compile");
                JsonElement runtime = entry.GetProperty("runtime");
                string folder = Path.Combine(cache, library.Name.ToLowerInvariant());
                if (runtime.EnumerateObject().Any(p => !outputs.Add(Path.GetFileName(p.Name))) ||
                    !ManagedAssets(compile, folder, files) ||
                    (!JsonElement.DeepEquals(compile, runtime) && !ManagedAssets(runtime, folder, files)))
                {
                    return false;
                }
            }

            // Bare NuGet versions are minimums. Do not replay if restore substituted a higher version.
            return StandardExtensions(obj, Path.GetFileName(projectFile), imports) &&
                XElement.Load(projectFile).Elements("ItemGroup").Elements("PackageReference").All(item =>
                    (string?)item.Attribute("Include") is string id &&
                    ((string?)item.Attribute("Version") ?? SharedSettings.CentralVersion(projectFile, id)) is string version &&
                    resolved.Contains($"{id}/{Unwrap(version)}"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or JsonException or XmlException
            or KeyNotFoundException or InvalidOperationException or BadImageFormatException)
        {
            return false;
        }
    }

    private static bool IsLibraryFile(string file) => file.Split('/') switch
    {
        [string name] => name is ".nupkg.metadata" or ".signature.p7s" or "LICENSE" ||
            Path.GetExtension(name).ToLowerInvariant() is ".sha512" or ".nuspec" or ".md" or ".txt" or ".png",
        ["lib" or "ref", string framework, string name] =>
            framework is not ("" or "." or "..") && !file.Contains('\\') &&
            Path.GetExtension(name) is ".dll" or ".xml" or ".pdb",
        // Unselected compatibility targets are inert. Check actual imports separately.
        ["buildTransitive", _, string name] => name == "_._" || name.EndsWith(".targets", StringComparison.Ordinal),
        _ => false
    };

    private static bool ManagedAssets(JsonElement assets, string folder, HashSet<string> files)
    {
        foreach (JsonProperty asset in assets.EnumerateObject())
        {
            if (!files.Contains(asset.Name) || !asset.Name.EndsWith(".dll", StringComparison.Ordinal) ||
                asset.Value.EnumerateObject().Any(p => p.Name != "related" ||
                    p.Value.GetString()?.Split(';').Any(ext => ext is not (".pdb" or ".xml")) != false))
            {
                return false;
            }
            using var reader = new PEReader(File.OpenRead(Path.Combine(folder, asset.Name)));
            if (reader.PEHeaders.CorHeader is not { } header || !header.Flags.HasFlag(CorFlags.ILOnly) ||
                !reader.GetMetadataReader().IsAssembly)
            {
                return false;
            }
        }
        return assets.GetPropertyCount() > 0;
    }

    private static bool StandardExtensions(string obj, string project, HashSet<string> imports)
    {
        // Microsoft.Common imports obj/<project>.*.{props,targets} independently of the assets file.
        string props = Path.Combine(obj, project + ".nuget.g.props");
        string targets = Path.Combine(obj, project + ".nuget.g.targets");
        XElement generatedProps = XElement.Load(props);
        XElement generatedTargets = XElement.Load(targets);
        return generatedProps.Name.LocalName == "Project" && generatedProps.Attribute("Sdk") == null &&
            generatedTargets.Name.LocalName == "Project" && generatedTargets.Attribute("Sdk") == null &&
            !Directory.EnumerateFiles(obj).Any(path => path != props && path != targets &&
                (path.EndsWith(".props", StringComparison.OrdinalIgnoreCase) ||
                 path.EndsWith(".targets", StringComparison.OrdinalIgnoreCase))) &&
            generatedTargets.Descendants().All(IsImport) && generatedProps.Descendants().All(e => IsImport(e) ||
                e.Name.LocalName is "PropertyGroup" or "ItemGroup" or "SourceRoot" or "RestoreSuccess" or "RestoreTool"
                    or "ProjectAssetsFile" or "NuGetPackageRoot" or "NuGetPackageFolders" or "NuGetProjectStyle" or "NuGetToolVersion") &&
            imports.Count == 0;

        bool IsImport(XElement element) => element.Name.LocalName == "ImportGroup" ||
            (element.Name.LocalName == "Import" && (string?)element.Attribute("Project") is string path &&
                imports.Remove(path.Replace('\\', '/')));
    }
}
