#!/usr/bin/env dotnet

// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#:property PublishAot=false
#:property RollForward=LatestMajor

using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

internal static class DiscoverSdkReleaseNotes
{
    private const string SdkVersionPattern = @"[0-9]+\.[0-9]+\.[0-9]{3}";
    private static readonly Version s_minimumVersion = new(11, 0, 200);
    private static readonly Regex s_releaseBranch = new(@"\Arelease/([0-9]+)\.([0-9]+)\.([1-9])xx\z");
    private static readonly string[] s_versionProperties = ["VersionMajor", "VersionMinor", "VersionSDKMinor", "VersionSDKMinorPatch"];

    internal sealed record Release(string Version, string? Branch = null, string? RangeBase = null, string? SourceCommit = null);

    public static async Task Main()
    {
        string repository = Environment.GetEnvironmentVariable("GITHUB_REPOSITORY") ?? "dotnet/sdk";
        string root = Environment.GetEnvironmentVariable("GITHUB_WORKSPACE") ?? Directory.GetCurrentDirectory();
        Release[] releases = await DiscoverAsync(root, repository, ReadGitHubApiAsync, Warn);
        string json = JsonSerializer.Serialize(releases, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        });

        if (Environment.GetEnvironmentVariable("GITHUB_OUTPUT") is { Length: > 0 } outputFile)
        {
            string hasReleases = releases.Length > 0 ? "true" : "false";
            await File.AppendAllTextAsync(outputFile, $"releases={json}\nhas_releases={hasReleases}\n");
        }
        else
        {
            Console.WriteLine(json);
        }
    }

    internal static async Task<Release[]> DiscoverAsync(
        string root, string repository, Func<string, bool, Task<JsonElement>> readApi, Action<string> warn)
    {
        Dictionary<string, string> changelogs = ReadChangelogs(root);
        var releases = new Dictionary<string, Release>(StringComparer.Ordinal);
        foreach (var (version, status) in changelogs)
        {
            if (status == "unreleased" && Version.Parse(version) >= s_minimumVersion)
            {
                releases.Add(version, new Release(version));
            }
        }

        string apiRoot = $"repos/{repository}";
        JsonElement branchPages = await readApi($"{apiRoot}/git/matching-refs/heads/release/?per_page=100", true);
        var branches = new List<(Version Band, string Name, string Sha)>();
        foreach (JsonElement reference in EnumerateRefs(branchPages))
        {
            const string heads = "refs/heads/";
            if (reference.GetProperty("ref").GetString() is not string fullName || !fullName.StartsWith(heads, StringComparison.Ordinal))
            {
                continue;
            }

            string name = fullName[heads.Length..];
            Match match = s_releaseBranch.Match(name);
            if (match.Success)
            {
                var band = Version.Parse($"{match.Groups[1].Value}.{match.Groups[2].Value}.{match.Groups[3].Value}00");
                string sha = reference.GetProperty("object").GetProperty("sha").GetString() ?? "";
                branches.Add((band, name, sha));
            }
        }

        branches.Sort();
        JsonElement tagPages = await readApi($"{apiRoot}/git/matching-refs/tags/v?per_page=100", true);
        var tags = new HashSet<string>(StringComparer.Ordinal);
        foreach (JsonElement reference in EnumerateRefs(tagPages))
        {
            const string tagsPrefix = "refs/tags/";
            if (reference.GetProperty("ref").GetString() is string tag && Regex.IsMatch(tag, $@"\A{tagsPrefix}v{SdkVersionPattern}\z"))
            {
                tags.Add(tag[tagsPrefix.Length..]);
            }
        }

        for (int i = 0; i < branches.Count; i++)
        {
            var (band, branch, sha) = branches[i];
            if (band < s_minimumVersion)
            {
                continue;
            }

            if (!Regex.IsMatch(sha, @"\A[a-f0-9]{40}\z"))
            {
                throw new InvalidDataException($"Invalid head SHA for {branch}.");
            }

            JsonElement file = await readApi($"{apiRoot}/contents/eng/Versions.props?ref={sha}", false);
            if (ReadString(file, "type") != "file" || ReadString(file, "encoding") != "base64" ||
                ReadString(file, "content") is not string content)
            {
                throw new InvalidDataException($"Cannot read version properties at {branch}@{sha}.");
            }

            Version sdkVersion = ReadReleaseVersion(branch, band, Convert.FromBase64String(content));
            string version = sdkVersion.ToString();
            if (changelogs.ContainsKey(version) || tags.Contains($"v{version}"))
            {
                continue;
            }

            string rangeBase;
            if (sdkVersion.Build != band.Build)
            {
                rangeBase = $"v{new Version(sdkVersion.Major, sdkVersion.Minor, sdkVersion.Build - 1)}";
                if (!tags.Contains(rangeBase))
                {
                    warn($"Cannot start {version}: previous release tag {rangeBase} does not exist yet.");
                    continue;
                }
            }
            else if (i > 0)
            {
                rangeBase = branches[i - 1].Name;
            }
            else
            {
                warn($"Cannot start {version}: no previous feature-band release branch was found.");
                continue;
            }

            releases.Add(version, new Release(version, branch, rangeBase, sha));
        }

        return releases.Values.OrderBy(release => Version.Parse(release.Version)).ToArray();
    }

    private static Dictionary<string, string> ReadChangelogs(string root)
    {
        string directory = Path.Combine(root, "docs", "release notes", "sdk");
        var changelogs = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!Directory.Exists(directory))
        {
            return changelogs;
        }

        foreach (string majorDirectory in Directory.EnumerateDirectories(directory))
        {
            string major = Path.GetFileName(majorDirectory);
            if (!Regex.IsMatch(major, @"\A[0-9]+\z"))
            {
                continue;
            }

            foreach (string path in Directory.EnumerateFiles(majorDirectory, "*.md"))
            {
                string version = Path.GetFileNameWithoutExtension(path);
                if (!Regex.IsMatch(Path.GetFileName(path), $@"\A{SdkVersionPattern}\.md\z"))
                {
                    continue;
                }

                using var reader = File.OpenText(path);
                if (reader.ReadLine() != "---")
                {
                    throw new InvalidDataException($"Missing front matter in {path}.");
                }

                var lines = new List<string>();
                string? line;
                while ((line = reader.ReadLine()) is not null && line != "---")
                {
                    lines.Add(line);
                }

                if (line is null)
                {
                    throw new InvalidDataException($"Missing closing front matter delimiter in {path}.");
                }

                using JsonDocument metadata = ParseFrontMatter(path, string.Join('\n', lines));
                if (ReadString(metadata.RootElement, "version") != version || !version.StartsWith(major + ".", StringComparison.Ordinal))
                {
                    throw new InvalidDataException($"The version in {path} must match its filename and major directory.");
                }

                string? status = ReadString(metadata.RootElement, "status");
                if (status is not ("unreleased" or "released"))
                {
                    throw new InvalidDataException($"The status in {path} must be unreleased or released.");
                }

                changelogs.Add(version, status);
            }
        }

        return changelogs;
    }

    private static JsonDocument ParseFrontMatter(string path, string content)
    {
        try
        {
            return JsonDocument.Parse(content, new JsonDocumentOptions { AllowDuplicateProperties = false });
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"Invalid JSON front matter in {path}: {ex.Message}", ex);
        }
    }

    private static Version ReadReleaseVersion(string branch, Version band, byte[] content)
    {
        using var stream = new MemoryStream(content);
        using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
        XDocument document;
        try
        {
            document = XDocument.Load(reader);
        }
        catch (XmlException ex)
        {
            throw new InvalidDataException($"Invalid XML in {branch}:eng/Versions.props: {ex.Message}", ex);
        }

        if (document.Root is not XElement project || project.Name != "Project")
        {
            throw new InvalidDataException($"Expected an MSBuild Project in {branch}:eng/Versions.props.");
        }

        var values = new int[s_versionProperties.Length];
        for (int i = 0; i < s_versionProperties.Length; i++)
        {
            string name = s_versionProperties[i];
            XElement[] elements = project.Descendants(name).ToArray();
            if (elements is not [var property] || property.Parent is not XElement group ||
                group.Name != "PropertyGroup" || group.Parent != project || group.Attribute("Condition") is not null ||
                property.HasElements || property.HasAttributes ||
                !int.TryParse(property.Value.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out values[i]))
            {
                throw new InvalidDataException($"Expected one unconditional numeric {name} in {branch}:eng/Versions.props.");
            }
        }

        if (values[0] != band.Major || values[1] != band.Minor || values[2] != band.Build / 100 || values[3] > 99)
        {
            throw new InvalidDataException($"Version properties do not match SDK release branch {branch}.");
        }

        return new Version(band.Major, band.Minor, band.Build + values[3]);
    }

    private static string? ReadString(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out JsonElement value) &&
        value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static IEnumerable<JsonElement> EnumerateRefs(JsonElement pages) =>
        pages.EnumerateArray().SelectMany(page => page.EnumerateArray());

    private static async Task<JsonElement> ReadGitHubApiAsync(string endpoint, bool paginate)
    {
        var startInfo = new ProcessStartInfo("gh") { UseShellExecute = false, RedirectStandardOutput = true };
        startInfo.ArgumentList.Add("api");
        if (paginate)
        {
            startInfo.ArgumentList.Add("--paginate");
            startInfo.ArgumentList.Add("--slurp");
        }

        startInfo.ArgumentList.Add(endpoint);
        using Process process = Process.Start(startInfo) ?? throw new InvalidOperationException("Cannot start GitHub CLI.");
        string stdout = await process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"GitHub API request failed for {endpoint} (exit code {process.ExitCode}).");
        }

        using JsonDocument json = JsonDocument.Parse(stdout);
        return json.RootElement.Clone();
    }

    private static void Warn(string message)
    {
        string prefix = Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true" ? "::warning::" : "Warning: ";
        Console.Error.WriteLine(prefix + message);
    }
}
