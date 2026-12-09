// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.IO.Compression;
using System.Security;
using System.Text.Json.Nodes;

namespace Microsoft.DotNet.Cli.New.IntegrationTests
{
    /// <summary>
    /// Makes <c>dotnet new search</c> deterministic and offline. The command reads a checked-in search cache
    /// instead of downloading the live catalog built from nuget.org, and verifies package availability against
    /// a local feed of stub packages generated from that cache instead of the configured NuGet feeds.
    /// </summary>
    internal static class TestSearchCache
    {
        private const string SearchFileOverrideEnvironmentVariable = "DOTNET_NEW_SEARCH_FILE_OVERRIDE";

        private static readonly Lazy<string> s_workingDirectory = new(CreateWorkingDirectory, LazyThreadSafetyMode.ExecutionAndPublication);

        internal static string CacheFilePath { get; } = Path.Combine(BaseIntegrationTest.DotnetNewTestAssets, "search_cache", "searchCacheV2.json");

        /// <summary>
        /// Gets a directory whose NuGet.config contains only the local feed for the packages in <see cref="CacheFilePath"/>.
        /// </summary>
        internal static string WorkingDirectory => s_workingDirectory.Value;

        /// <summary>
        /// Runs the command against the test search cache. Call <c>WithWorkingDirectory</c> afterwards to use a different
        /// NuGet configuration.
        /// </summary>
        internal static DotnetNewCommand WithTestSearchCache(this DotnetNewCommand command)
        {
            command.WithEnvironmentVariable(SearchFileOverrideEnvironmentVariable, CacheFilePath);
            command.WorkingDirectory = WorkingDirectory;
            return command;
        }

        private static string CreateWorkingDirectory()
        {
            string workingDirectory = Utilities.CreateTemporaryFolder(nameof(TestSearchCache));
            string feedDirectory = Path.Combine(workingDirectory, "feed");
            Directory.CreateDirectory(feedDirectory);

            JsonArray packages = JsonNode.Parse(File.ReadAllText(CacheFilePath))!["TemplatePackages"]!.AsArray();
            foreach (JsonNode? package in packages)
            {
                WriteStubPackage(feedDirectory, package!["Name"]!.GetValue<string>(), package["Version"]!.GetValue<string>());
            }

            File.WriteAllText(
                Path.Combine(workingDirectory, "NuGet.config"),
                $"""
                <?xml version="1.0" encoding="utf-8"?>
                <configuration>
                  <packageSources>
                    <clear />
                    <add key="test-search-feed" value="{SecurityElement.Escape(feedDirectory)}" />
                  </packageSources>
                  <packageSourceMapping>
                    <clear />
                  </packageSourceMapping>
                </configuration>
                """);

            return workingDirectory;
        }

        // Search only checks that the package version exists in a feed, so the package needs nothing but a manifest.
        private static void WriteStubPackage(string feedDirectory, string id, string version)
        {
            using ZipArchive archive = ZipFile.Open(Path.Combine(feedDirectory, $"{id}.{version}.nupkg"), ZipArchiveMode.Create);
            using StreamWriter writer = new(archive.CreateEntry($"{id}.nuspec").Open());
            writer.Write(
                $"""
                <?xml version="1.0" encoding="utf-8"?>
                <package xmlns="http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd">
                  <metadata>
                    <id>{SecurityElement.Escape(id)}</id>
                    <version>{SecurityElement.Escape(version)}</version>
                    <authors>Test</authors>
                    <description>Stub package for dotnet new search tests.</description>
                  </metadata>
                </package>
                """);
        }
    }
}
