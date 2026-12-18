#!/usr/bin/env dotnet

// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#:include DiscoverSdkReleaseNotes.cs
#:property StartupObject=DiscoverSdkReleaseNotesTests

using System.Text;
using System.Text.Json;
using Release = DiscoverSdkReleaseNotes.Release;

internal static class DiscoverSdkReleaseNotesTests
{
    public static async Task Main()
    {
        DirectoryInfo temp = Directory.CreateTempSubdirectory("sdk-release-notes-");
        try
        {
            await CheckNewFeatureBandsAsync(temp.CreateSubdirectory("bands").FullName);
            await CheckServicingAsync(temp.CreateSubdirectory("servicing").FullName);
            await CheckPublishedVersionsAsync(temp.CreateSubdirectory("published").FullName);
            await CheckInvalidMetadataAsync(temp.CreateSubdirectory("metadata").FullName);
            await CheckInvalidVersionPropertiesAsync(temp.CreateSubdirectory("properties").FullName);
            Console.WriteLine("Release discovery checks passed.");
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    private static async Task CheckNewFeatureBandsAsync(string root)
    {
        var fixture = new ApiFixture(
            ("release/12.0.1xx", Props(12, 1, "00")),
            ("release/11.0.2xx", Props(11, 2, "00").Replace("<Project>", "<Project><!-- <VersionMajor>99</VersionMajor> -->")),
            ("release/11.0.1xx", "Do not read properties from older branches."),
            ("release/11.0.2xx-preview1", "Do not read properties from preview branches."));
        fixture.Tags = ["v11.0.0", "v11.0.200-preview.1"];

        CheckReleases(await fixture.DiscoverAsync(root),
            new Release("11.0.200", "release/11.0.2xx", "release/11.0.1xx", fixture.Sha("release/11.0.2xx")),
            new Release("12.0.100", "release/12.0.1xx", "release/11.0.2xx", fixture.Sha("release/12.0.1xx")));

        fixture = new ApiFixture(("release/12.0.1xx", Props(12, 1, "00")));
        CheckReleases(await fixture.DiscoverAsync(root));
        Check(fixture.Warnings.Single().Contains("no previous feature-band release branch", StringComparison.Ordinal), "Missing feature-band baseline warning.");
    }

    private static async Task CheckServicingAsync(string root)
    {
        WriteChangelog(root, "11.0.200", "{ \"version\": \"11.0.200\", \"status\": \"unreleased\" }", new UTF8Encoding(true));
        WriteChangelog(root, "9.0.100", "{ \"version\": \"9.0.100\", \"status\": \"unreleased\" }");
        var fixture = new ApiFixture(("release/11.0.2xx", Props(11, 2, "1")));
        fixture.Tags = ["v11.0.200-preview.1"];
        CheckReleases(await fixture.DiscoverAsync(root), new Release("11.0.200"));
        Check(fixture.Warnings.Single().Contains("previous release tag v11.0.200", StringComparison.Ordinal), "Missing servicing baseline warning.");

        fixture.Tags = ["v11.0.200"];
        CheckReleases(await fixture.DiscoverAsync(root),
            new Release("11.0.200"),
            new Release("11.0.201", "release/11.0.2xx", "v11.0.200", fixture.Sha("release/11.0.2xx")));
    }

    private static async Task CheckPublishedVersionsAsync(string root)
    {
        WriteChangelog(root, "11.0.200", """{"version":"11.0.200","status":"unreleased"}""");
        WriteChangelog(root, "11.0.300", """{"version":"11.0.300","status":"released"}""");
        var fixture = new ApiFixture(
            ("release/11.0.2xx", Props(11, 2, "00")),
            ("release/11.0.3xx", Props(11, 3, "00")),
            ("release/11.0.4xx", Props(11, 4, "00")));
        fixture.Tags = ["v11.0.400"];

        CheckReleases(await fixture.DiscoverAsync(root), new Release("11.0.200"));
        WriteChangelog(root, "11.0.200", """{"version":"11.0.200","status":"released"}""");
        CheckReleases(await fixture.DiscoverAsync(root));
    }

    private static async Task CheckInvalidMetadataAsync(string root)
    {
        var fixture = new ApiFixture();
        foreach (var (content, error) in new[]
        {
            ("[", "Invalid JSON front matter"),
            ("""{"version":"11.0.200","status":"released","status":"unreleased"}""", "Invalid JSON front matter"),
            ("""{"version":"11.0.201","status":"unreleased"}""", "must match its filename"),
            ("""{"version":"11.0.200","status":"draft"}""", "must be unreleased or released"),
            ("""{"version":"11.0.200"}""", "must be unreleased or released"),
        })
        {
            WriteChangelog(root, "11.0.200", content);
            await CheckErrorAsync(() => fixture.DiscoverAsync(root), error);
        }

        WriteChangelog(root, "11.0.200", """{"version":"11.0.200","status":"unreleased"}""", major: "12");
        WriteChangelog(root, "11.0.200", """{"version":"11.0.200","status":"unreleased"}""");
        await CheckErrorAsync(() => fixture.DiscoverAsync(root), "must match its filename and major directory");
    }

    private static async Task CheckInvalidVersionPropertiesAsync(string root)
    {
        string original = Props(11, 2, "00");
        foreach (var (content, error) in new[]
        {
            (original.Replace("</VersionMajor>", "</VersionMajor><VersionMajor>11</VersionMajor>"), "numeric VersionMajor"),
            (original.Replace(">11<", ">$(OtherMajor)<"), "numeric VersionMajor"),
            (original.Replace("<PropertyGroup>", "<PropertyGroup Condition='true'>"), "numeric VersionMajor"),
            (original.Replace("</Project>", ""), "Invalid XML"),
            (Props(11, 3, "0"), "do not match SDK release branch"),
            (Props(11, 2, "100"), "do not match SDK release branch"),
        })
        {
            var fixture = new ApiFixture(("release/11.0.2xx", content));
            await CheckErrorAsync(() => fixture.DiscoverAsync(root), error);
        }
    }

    private static string Props(int major, int band, string patch) => $"""
        <Project><PropertyGroup>
          <VersionMajor>{major}</VersionMajor>
          <VersionMinor>0</VersionMinor>
          <VersionSDKMinor>{band}</VersionSDKMinor>
          <VersionSDKMinorPatch>{patch}</VersionSDKMinorPatch>
        </PropertyGroup></Project>
        """;

    private static void WriteChangelog(string root, string version, string metadata, Encoding? encoding = null, string? major = null)
    {
        string directory = Path.Combine(root, "docs", "release notes", "sdk", major ?? version.Split('.')[0]);
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, $"{version}.md"), $"---\r\n{metadata}\r\n---\r\n# .NET SDK {version}\r\n", encoding ?? Encoding.UTF8);
    }

    private static void CheckReleases(Release[] actual, params Release[] expected) =>
        Check(actual.SequenceEqual(expected), $"Expected [{string.Join(", ", expected.AsEnumerable())}], got [{string.Join(", ", actual.AsEnumerable())}].");

    private static async Task CheckErrorAsync(Func<Task<Release[]>> discover, string expectedMessage)
    {
        try
        {
            await discover();
        }
        catch (InvalidDataException ex) when (ex.Message.Contains(expectedMessage, StringComparison.Ordinal))
        {
            return;
        }

        throw new InvalidOperationException($"Expected discovery error containing '{expectedMessage}'.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }

    private sealed class ApiFixture(params (string Branch, string Props)[] branches)
    {
        public string[] Tags { get; set; } = [];
        public List<string> Warnings { get; } = [];

        public string Sha(string branch) => (Array.FindIndex(branches, entry => entry.Branch == branch) + 1).ToString("x40");

        public Task<Release[]> DiscoverAsync(string root) =>
            DiscoverSdkReleaseNotes.DiscoverAsync(root, "dotnet/sdk", ReadAsync, Warnings.Add);

        private Task<JsonElement> ReadAsync(string endpoint, bool paginate)
        {
            if (endpoint == "repos/dotnet/sdk/git/matching-refs/heads/release/?per_page=100")
            {
                Check(paginate, "Expected paginated release branches.");
                return Task.FromResult(JsonSerializer.SerializeToElement(branches.Select(branch => new[]
                {
                    new { @ref = $"refs/heads/{branch.Branch}", @object = new { sha = Sha(branch.Branch) } }
                })));
            }

            if (endpoint == "repos/dotnet/sdk/git/matching-refs/tags/v?per_page=100")
            {
                Check(paginate, "Expected paginated release tags.");
                return Task.FromResult(JsonSerializer.SerializeToElement(Tags.Select(tag => new[] { new { @ref = $"refs/tags/{tag}" } })));
            }

            const string prefix = "repos/dotnet/sdk/contents/eng/Versions.props?ref=";
            Check(!paginate && endpoint.StartsWith(prefix, StringComparison.Ordinal), $"Unexpected endpoint: {endpoint}");
            var entry = branches.Single(branch => Sha(branch.Branch) == endpoint[prefix.Length..]);
            return Task.FromResult(JsonSerializer.SerializeToElement(new
            {
                type = "file",
                encoding = "base64",
                content = Convert.ToBase64String(Encoding.UTF8.GetBytes(entry.Props), Base64FormattingOptions.InsertLineBreaks)
            }));
        }
    }
}
