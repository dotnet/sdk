// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.Build.Framework;

// Lists the environment variables the build read.
public sealed class EnvironmentReads : ILogger
{
    private readonly SortedSet<string> _names = new(StringComparer.Ordinal);
    public string? Parameters { get; set; }
    public LoggerVerbosity Verbosity { get; set; }

    public void Initialize(IEventSource source) => source.AnyEventRaised += (_, e) =>
    {
        if (e is EnvironmentVariableReadEventArgs read)
        {
            lock (_names)
            {
                _names.Add(read.EnvironmentVariableName);
            }
        }
    };

    public void Shutdown() => File.WriteAllLines(Parameters!, _names);
}

// Keeps what the SDK produced for the stand-ins, so a later build with the same
// inputs doesn't run it. The commit and the root folder may change: they are
// replaced on reuse. Anything that can't be tracked is never saved.
internal sealed class ShapeCache
{
    // Set by shells, or removed or replaced for every build.
    private static readonly HashSet<string> s_ignored = ["_", "PWD", "OLDPWD", "SHLVL", "SHAPES_CACHE", "SHAPES_RECOMPILE", "SharedCompilationId", "MSBUILD_EXE_PATH", "MSBuildSDKsPath", "MSBuildExtensionsPath"];
    // GitHub Actions, Azure Pipelines and systemd change these every run. They only matter if the build reads them.
    private static readonly string[] s_run = ["GITHUB_", "RUNNER_", "ACTIONS_", "BUILD_", "SYSTEM_", "AGENT_", "INVOCATION_ID", "JOURNAL_STREAM", "SYSTEMD_EXEC_PID"];
    private static readonly HashSet<string> s_items = ["PackageReference", "PackageVersion", "GlobalPackageReference", "Using", "AssemblyAttribute"];

    private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    private readonly string _root;
    private readonly string _tree;
    private readonly string _sdk;
    private string _entry = "";
    private string _commit = "";

    private ShapeCache(string root, string tree, string sdk)
    {
        _root = root;
        _tree = tree;
        _sdk = sdk;
    }

    private sealed class NotTrackedException(string reason) : Exception(reason);

    public const string EnvironmentFile = "environment.txt";

    public string Commit => _commit;
    public string Files => Path.Combine(_entry, "skeleton");
    public string Capture => Path.Combine(_entry, "capture");

    public static ShapeCache? Open(string? root, ShapeGraph graph, string sdk, string targets)
    {
        if (string.IsNullOrEmpty(root))
        {
            return null;
        }
        var cache = new ShapeCache(Path.GetFullPath(root), graph.Root, sdk);
        try
        {
            cache.AddTools(sdk, targets);
            cache.AddProjects(graph);
            cache.AddShared(graph.Root);
            cache.AddMachine();
            cache.AddRepository(graph.Root);
            cache._entry = Path.Combine(cache._root, Convert.ToHexStringLower(cache._hash.GetHashAndReset()));
            return cache;
        }
        catch (NotTrackedException reason)
        {
            Console.WriteLine($"shapes: not reusing earlier results because {reason.Message}");
            return null;
        }
    }

    // Everything outside the tree that a recorded build depends on, and the commit.
    public static (string Key, string Commit) Surroundings(string tree, string sdk, string targets, Action<Action<string, string>> add)
    {
        var cache = new ShapeCache("", tree, sdk);
        try
        {
            cache.AddTools(sdk, targets);
            cache.AddMachine();
            cache.AddRepository(tree);
            add(cache.Add);
            return (Convert.ToHexStringLower(cache._hash.GetHashAndReset()), cache._commit);
        }
        catch (NotTrackedException reason)
        {
            throw new NotRegularException(reason.Message);
        }
    }

    private void Add(string name, string value)
    {
        byte[] bytes = Encoding.UTF8.GetBytes($"{name}\0{value}");
        _hash.AppendData(BitConverter.GetBytes(bytes.Length));
        _hash.AppendData(bytes);
    }

    // Installed SDKs, packs and workloads don't change in place, but new ones can appear.
    private void AddTools(string sdk, string targets)
    {
        Add("tool", Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(typeof(ShapeCache).Assembly.Location))));
        Add("targets", File.ReadAllText(targets));
        Add(sdk, File.ReadAllText(Path.Combine(sdk, ".version")));
        string dotnet = Path.GetFullPath(Path.Combine(sdk, "..", ".."));
        foreach (var (name, depth) in new[] { ("sdk", 0), ("shared", 1), ("packs", 1), ("sdk-manifests", 2), ("metadata", 4) })
        {
            string directory = Path.Combine(dotnet, name);
            if (Directory.Exists(directory))
            {
                var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = depth };
                Add(name, string.Join('\n', Directory.EnumerateFileSystemEntries(directory, "*", options).Order(StringComparer.Ordinal)));
            }
        }
    }

    // Only the shapes matter. Adding a project of a known shape changes nothing here.
    private void AddProjects(ShapeGraph graph)
    {
        if (!Regex.IsMatch(graph.Root, "^[A-Za-z0-9._/-]+$"))
        {
            throw new NotTrackedException($"{graph.Root} has unusual characters");
        }
        foreach (var (project, text) in graph.Shapes)
        {
            CheckVersions(text);
            CheckPaths("a project", text);
            Add("shape", $"{text}\n{string.Join(',', project.References.Select(r => r.Shape).Distinct().Order())}");
        }
    }

    private void AddShared(string root)
    {
        for (string? directory = root; directory != null; directory = Path.GetDirectoryName(directory))
        {
            foreach (string file in Directory.EnumerateFiles(directory).Where(ShapeGraph.IsShared).Order(StringComparer.Ordinal))
            {
                string text = File.ReadAllText(file);
                Add(Path.GetRelativePath(root, file), text);
                if (Path.GetExtension(file) == ".rsp")
                {
                    throw new NotTrackedException($"{file} can add any input");
                }
                if (Path.GetExtension(file) is not (".props" or ".targets"))
                {
                    continue;
                }
                // Property functions can read files, the clock and more.
                if (text.Contains("$([") || text.Contains("$(Registry:", StringComparison.OrdinalIgnoreCase) || text.Contains("Exists", StringComparison.OrdinalIgnoreCase))
                {
                    throw new NotTrackedException($"{file} may read other inputs");
                }
                var xml = XDocument.Parse(text).Root!;
                if (xml.Descendants("ItemGroup").Elements().FirstOrDefault(i => !s_items.Contains(i.Name.LocalName)) is { } item)
                {
                    throw new NotTrackedException($"{file} adds {item.Name} items");
                }
                CheckVersions(xml);
                CheckPaths(file, xml);
            }
        }
    }

    // A property can name a file, such as a rule set, whose contents nothing here would notice changing.
    private static void CheckPaths(string file, XElement xml)
    {
        foreach (var property in xml.Descendants("PropertyGroup").Elements())
        {
            string value = property.Value.Trim();
            if (value.Contains("Directory)", StringComparison.OrdinalIgnoreCase) || value.AsSpan().ContainsAny('/', '\\') && !Regex.IsMatch(value, "^https?://"))
            {
                throw new NotTrackedException($"{property.Name} in {file} may name another file");
            }
        }
    }

    private static void CheckVersions(XElement xml)
    {
        foreach (var package in xml.Descendants().Where(e => e.Name.LocalName is "PackageReference" or "PackageVersion" or "GlobalPackageReference"))
        {
            // Ranges and wildcards can resolve differently tomorrow.
            string version = $"{package.Attribute("Version")?.Value}{package.Attribute("VersionOverride")?.Value}{package.Element("Version")?.Value}{package.Element("VersionOverride")?.Value}";
            if (version.AsSpan().ContainsAny("*[]()$,"))
            {
                throw new NotTrackedException($"{package.Attribute("Include")?.Value} has a floating version");
            }
        }
    }

    // Every environment variable is an MSBuild property. Only their hash is kept.
    private void AddMachine()
    {
        foreach (var (name, value) in Variables())
        {
            Add(name, IsRun(name) ? "" : value);
            string extension = Path.GetExtension(value).ToLowerInvariant();
            if (extension is ".props" or ".targets")
            {
                throw new NotTrackedException($"{name} names another file");
            }
            if (extension is ".config" or ".ruleset" && File.Exists(value))
            {
                Add(value, File.ReadAllText(value));
            }
        }
        string extensions = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "MSBuild");
        if (Directory.Exists(extensions) && Directory.EnumerateFiles(extensions, "*", SearchOption.AllDirectories).Any())
        {
            throw new NotTrackedException($"{extensions} customizes MSBuild");
        }
        var homes = new[] { Environment.GetEnvironmentVariable("DOTNET_CLI_HOME"), Environment.GetEnvironmentVariable("HOME") }.Where(h => !string.IsNullOrEmpty(h)).Distinct();
        foreach (string directory in homes.SelectMany(h => new[] { Path.Combine(h!, ".nuget", "NuGet"), Path.Combine(h!, ".nuget", "config"), Path.Combine(h!, ".config", "NuGet") }).Append("/etc/opt/NuGet").Where(Directory.Exists))
        {
            foreach (string file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories).Where(f => f.EndsWith(".config", StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal))
            {
                string text = File.ReadAllText(file);
                // NuGet creates this file on first use. It means the same as no file.
                if (!Regex.IsMatch(text, """^\uFEFF?(<\?xml[^>]*>)?\s*<configuration>\s*<packageSources>\s*<add key="nuget.org" value="https://api.nuget.org/v3/index.json" protocolVersion="3" />\s*</packageSources>\s*</configuration>\s*$"""))
                {
                    Add(file, text);
                }
            }
        }
    }

    internal static IEnumerable<(string Name, string Value)> Variables() => Environment.GetEnvironmentVariables().Cast<DictionaryEntry>()
        .Select(v => ((string)v.Key, (string?)v.Value ?? "")).Where(v => !s_ignored.Contains(v.Item1)).OrderBy(v => v.Item1, StringComparer.Ordinal);

    internal static bool IsRun(string name) => s_run.Any(r => r.EndsWith('_') ? name.StartsWith(r) : name == r);

    // Only what Source Link reads. CI writes a new credential to the rest on every run.
    private static string GitSettings(string file, int depth = 0)
    {
        if (depth > 5)
        {
            throw new NotTrackedException($"{file} is included too deeply");
        }
        var kept = new StringBuilder();
        string section = "";
        foreach (string line in File.ReadLines(file).Select(l => l.Trim()).Where(l => l is not ("" or ['#' or ';', ..])))
        {
            if (line[0] == '[')
            {
                section = line.EndsWith(']') ? line : throw new NotTrackedException($"{file} has settings beside a section name");
            }
            bool include = section.StartsWith("[include", StringComparison.OrdinalIgnoreCase);
            if (include && line != section)
            {
                string path = Regex.Match(line, """^path\s*=\s*"?([^"]+)"?$""", RegexOptions.IgnoreCase) is { Success: true } match ? match.Groups[1].Value : throw new NotTrackedException($"{file} has an unknown include");
                path = path.StartsWith("~/") ? Path.Combine(Environment.GetEnvironmentVariable("HOME") ?? "", path[2..]) : Path.GetFullPath(path, Path.GetDirectoryName(file)!);
                if (File.Exists(path) && GitSettings(path, depth + 1) is { Length: > 0 } nested)
                {
                    kept.AppendLine(section).Append(nested);
                }
            }
            else if (!include && new[] { "[remote", "[url", "[core", "[extensions" }.Any(s => section.StartsWith(s, StringComparison.OrdinalIgnoreCase)))
            {
                kept.AppendLine(line);
                // Ignored sources are embedded in the PDB.
                if (Regex.Match(line, """^excludesfile\s*=\s*"?([^"]+)"?$""", RegexOptions.IgnoreCase) is { Success: true } ignored)
                {
                    string path = ignored.Groups[1].Value;
                    path = path.StartsWith("~/") ? Path.Combine(Environment.GetEnvironmentVariable("HOME") ?? "", path[2..]) : Path.GetFullPath(path, Path.GetDirectoryName(file)!);
                    kept.AppendLine(File.Exists(path) ? File.ReadAllText(path) : "");
                }
            }
        }
        return kept.ToString();
    }

    private void AddRepository(string root)
    {
        string? directory = root;
        while (directory != null && !Path.Exists(Path.Combine(directory, ".git")))
        {
            directory = Path.GetDirectoryName(directory);
        }
        if (directory == null)
        {
            Add("repository", "");
            return;
        }
        string git = Path.Combine(directory, ".git");
        if (!Directory.Exists(git) || File.Exists(Path.Combine(directory, ".gitmodules")))
        {
            throw new NotTrackedException("the repository is a worktree or has submodules");
        }
        string head = File.ReadAllText(Path.Combine(git, "HEAD")).Trim(), branch = "";
        if (head.StartsWith("ref: "))
        {
            branch = head["ref: ".Length..];
            string file = Path.Combine(git, branch), packed = Path.Combine(git, "packed-refs");
            head = File.Exists(file) ? File.ReadAllText(file).Trim()
                : File.Exists(packed) ? File.ReadLines(packed).FirstOrDefault(l => l.EndsWith(" " + branch))?.Split(' ')[0] ?? "" : "";
        }
        if (!Regex.IsMatch(head, "^[0-9a-f]{40}$"))
        {
            throw new NotTrackedException("the current commit is unknown");
        }
        _commit = head;
        // Source Link applies URL rewrites from every level of Git configuration.
        string home = Environment.GetEnvironmentVariable("HOME") ?? "";
        string settings = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") is { Length: > 0 } xdg ? xdg : Path.Combine(home, ".config");
        foreach (string file in new[] { Path.Combine(git, "config"), Path.Combine(home, ".gitconfig"), Path.Combine(settings, "git", "config"), "/etc/gitconfig" }.Where(File.Exists))
        {
            if (GitSettings(file) is { Length: > 0 } text)
            {
                Add(file.StartsWith(git) ? "config" : file, text);
            }
        }
        Add("repository", $"{Path.GetRelativePath(root, git)}\n{branch}");
    }

    // Returns how to update text saved at another commit, or null when nothing usable is saved.
    public Func<string, string>? Find()
    {
        string manifest = Path.Combine(_entry, "manifest");
        if (!File.Exists(manifest) || File.ReadAllLines(manifest) is not [var commit, var tree, var digest, .. var reads] || Digest(_entry) != digest ||
            !reads.SequenceEqual(Reads(_entry)) || !PackagesExist() || !RestoreTimes())
        {
            return null;
        }
        if (tree == _tree)
        {
            return commit == _commit ? text => text : text => text.Replace(commit, _commit);
        }
        var path = new Regex($@"(?<![\w.~-]){Regex.Escape(tree)}(?=[/""';,:\s]|$)");
        // A path outside the tree must not look like one inside it.
        if (path.IsMatch(_sdk) || Variables().Any(v => !IsRun(v.Name) && path.IsMatch(v.Value)))
        {
            return null;
        }
        return text => path.Replace(commit == "" ? text : text.Replace(commit, _commit), _tree);
    }

    // The values of per-run variables that turned out to matter.
    private static string[] Reads(string entry)
    {
        var names = File.ReadLines(Path.Combine(entry, "capture", EnvironmentFile)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return [.. Variables().Where(v => IsRun(v.Name) && names.Contains(v.Name)).Select(v => $"{v.Name} {Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(v.Value)))}")];
    }

    // Copied package files keep their original times, which archives and shared caches often lose.
    private bool RestoreTimes()
    {
        try
        {
            foreach (string line in File.ReadLines(Path.Combine(_entry, "times")))
            {
                var time = new DateTime(long.Parse(line[..line.IndexOf(' ')]), DateTimeKind.Utc);
                string file = Path.Combine(_entry, line[(line.IndexOf(' ') + 1)..]);
                if (File.GetLastWriteTimeUtc(file) != time)
                {
                    File.SetLastWriteTimeUtc(file, time);
                }
            }
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    // A new machine may have these results but not the packages they point to.
    private bool PackagesExist()
    {
        foreach (string file in Directory.EnumerateFiles(Files, "project.assets.json", SearchOption.AllDirectories))
        {
            using var assets = JsonDocument.Parse(File.ReadAllText(file));
            string[] folders = [.. assets.RootElement.GetProperty("packageFolders").EnumerateObject().Select(f => f.Name)];
            foreach (var library in assets.RootElement.GetProperty("libraries").EnumerateObject().Where(l => l.Value.GetProperty("type").GetString() == "package"))
            {
                string path = library.Value.GetProperty("path").GetString()!, hash = library.Value.GetProperty("sha512").GetString()!;
                if (!folders.Any(f => Path.Combine(f, path, ".nupkg.metadata") is var metadata && File.Exists(metadata) && File.ReadAllText(metadata).Contains(hash)))
                {
                    return false;
                }
            }
        }
        foreach (string file in Directory.EnumerateFiles(Capture, "*.rsp"))
        {
            foreach (string line in File.ReadLines(file).Where(l => (l.StartsWith("/reference:") || l.StartsWith("/analyzer:")) && !l.Contains("/.shapes/")))
            {
                if (!File.Exists(line[(line.IndexOf(':') + 1)..].Trim('"')))
                {
                    return false;
                }
            }
        }
        return true;
    }

    // Call only after the rules reproduced these files.
    public void Save(string skeleton, string capture)
    {
        Directory.CreateDirectory(_root);
        string partial = Path.Combine(_root, $".{Path.GetRandomFileName()}");
        try
        {
            Copy(skeleton, Path.Combine(partial, "skeleton"));
            Copy(capture, Path.Combine(partial, "capture"));
            string[] files = [.. Directory.EnumerateFiles(partial, "*", SearchOption.AllDirectories)];
            File.WriteAllLines(Path.Combine(partial, "times"), files.Select(f => $"{File.GetLastWriteTimeUtc(f).Ticks} {Path.GetRelativePath(partial, f)}"));
            File.WriteAllLines(Path.Combine(partial, "manifest"), [_commit, _tree, Digest(partial), .. Reads(partial)]);
            if (Directory.Exists(_entry))
            {
                Directory.Delete(_entry, recursive: true);
            }
            Directory.Move(partial, _entry);
        }
        catch (IOException)
        {
            // Another build saved the same results first, or the disk is full. Neither affects this build.
        }
        finally
        {
            if (Directory.Exists(partial))
            {
                Directory.Delete(partial, recursive: true);
            }
        }

        static void Copy(string from, string to)
        {
            foreach (string file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
            {
                string target = Path.Combine(to, Path.GetRelativePath(from, file));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                if (Path.GetFileName(file).StartsWith("Shape") && Path.GetExtension(file) is (".dll" or ".pdb"))
                {
                    // Only the names of the stand-ins' own assemblies matter.
                    File.WriteAllBytes(target, []);
                }
                else
                {
                    File.Copy(file, target);
                }
            }
        }
    }

    private static string Digest(string entry)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (string file in Directory.EnumerateFiles(entry, "*", SearchOption.AllDirectories).Where(f => Path.GetFileName(f) != "manifest").Order(StringComparer.Ordinal))
        {
            hash.AppendData(Encoding.UTF8.GetBytes($"{Path.GetRelativePath(entry, file)}\0"));
            hash.AppendData(SHA256.HashData(File.ReadAllBytes(file)));
        }
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }
}
