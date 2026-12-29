// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Xml.Linq;

namespace IncrementalBuild;

internal static class AppMatrix
{
    public static int Run(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        int rounds = 10;
        bool baseline = false, packages = false;
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--baseline": baseline = true; break;
                case "--packages": packages = true; break;
                case "--rounds" when ++i < args.Length && int.TryParse(args[i], out rounds) && rounds > 0: break;
                default:
                    Console.Error.WriteLine("Usage: dotnet fastbuild apps [--rounds N] [--baseline] [--packages]");
                    return 2;
            }
        }

        using var http = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false });
        Console.WriteLine("template,source,sdk,variant,round,build_ms,through_response_ms");
        foreach (string template in new[] { "web", "webapi", "mvc", "webapp", "blazor" })
        {
            DirectoryInfo root = Directory.CreateTempSubdirectory("fastbuild-app-");
            try
            {
                Measure(root.FullName, template, rounds, baseline, packages && template == "webapi", http);
            }
            catch (Exception e) when (e is InvalidDataException or IOException or InvalidOperationException or
                TimeoutException or OperationCanceledException or HttpRequestException or JsonException)
            {
                Console.Error.WriteLine($"{template}: {e.Message}");
                return 1;
            }
            finally
            {
                root.Delete(recursive: true);
            }
        }
        return 0;
    }

    private static void Measure(string root, string template, int rounds, bool baseline, bool packages, HttpClient http)
    {
        string sdk = Command(root, "--version").Trim();
        string[] options = template switch
        {
            "webapi" when !packages => ["--no-openapi"],
            "blazor" => ["--interactivity", "Server"],
            _ => []
        };
        Command(root, ["new", template, "-n", "MatrixSite", "-o", ".", "--no-https", "--no-restore", .. options]);
        string entry = Path.Combine(root, "MatrixSite.csproj");
        XDocument project = XDocument.Load(entry);
        if (project.Descendants("PackageReference").Any() != packages || project.Descendants("ProjectReference").Any())
        {
            throw new InvalidDataException("Unexpected template dependencies.");
        }
        string framework = project.Descendants("TargetFramework").Single().Value;
        string output = Path.Combine(root, "bin", "Debug", framework);
        string target = Path.Combine(output, "MatrixSite.dll");
        string reference = Path.Combine(root, "obj", "Debug", framework, "ref", "MatrixSite.dll");
        (string source, string text) = template switch
        {
            "web" => ("Program.cs", "Hello World!"),
            "webapi" => ("Program.cs", "summaries[Random.Shared.Next(summaries.Length)]"),
            "mvc" => ("Views/Home/Index.cshtml", "Welcome"),
            "webapp" => ("Pages/Index.cshtml", "Welcome"),
            "blazor" => ("Components/Pages/Home.razor", "Hello, world!"),
            _ => throw new ArgumentException(template)
        };
        string path = Path.Combine(root, source);
        string original = File.ReadAllText(path);
        string route = template == "webapi" ? "/weatherforecast" : "/";
        string expected = template == "webapi" ? "\"summary\":" : text;
        string variant = baseline ? "sdk" : "journal-hosted";
        string[] manifests = ["MatrixSite.staticwebassets.endpoints.json", "MatrixSite.staticwebassets.runtime.json"];
        string[] ManifestHashes() => [.. manifests.Select(name => Convert.ToHexString(Deployment.Digest(Path.Combine(output, name))))];
        string[] initial = [];
        List<string> rows = [];
        Process? session = null;
        try
        {
            for (int round = -1; round <= rounds; round++)
            {
                if (round >= 0)
                {
                    expected = $"fastbuild-{round}-";
                    string edit = template == "webapi" ? $"\"{expected}\" + {text}" : expected;
                    File.WriteAllText(path, original.Replace(text, edit));
                }

                var timer = Stopwatch.StartNew();
                if (baseline)
                {
                    Command(root, round < 0 ? ["build", "--tl:off", "-v:q"] : ["build", "--tl:off", "-v:q", "--no-restore"]);
                }
                else
                {
                    session ??= Start(root, [typeof(AppMatrix).Assembly.Location, entry, "--hosted", "--journal",
                        .. packages ? new[] { "--packages" } : Array.Empty<string>()]);
                    session.StandardInput.WriteLine("build");
                    string line = ReadLine(session, CancellationToken.None);
                    string mode = round < 0 ? "planned" : "compile";
                    if (JsonSerializer.Deserialize<BuildResult>(line) is not { ExitCode: 0, Hosted: true, Journal: true } result ||
                        result.Mode != mode || result.Target != target || (round >= 0 && result.Compilers != 1))
                    {
                        throw new InvalidDataException($"Expected hosted journal {mode}, got {line}");
                    }
                }
                double build = timer.Elapsed.TotalMilliseconds;
                VerifyResponse(root, target, route, expected, http, timer);
                // SDK Rebuild generates new browser-tools keys and Last-Modified headers.
                // Source-only edits must preserve both manifests from the initial SDK build.
                if (round < 0)
                {
                    initial = ManifestHashes();
                }
                else if (!initial.SequenceEqual(ManifestHashes()))
                {
                    throw new InvalidDataException("A source edit changed static web asset manifests.");
                }
                rows.Add($"{(packages ? "webapi-openapi" : template)},{source},{sdk},{variant},{round},{build:F3},{timer.Elapsed.TotalMilliseconds:F3}");
            }
            if (session != null)
            {
                session.StandardInput.Close();
                if (!session.WaitForExit(15000) || session.ExitCode != 0)
                {
                    throw new InvalidOperationException("Build session did not exit cleanly.");
                }
            }
        }
        finally
        {
            if (session != null)
            {
                using (session)
                {
                    Stop(session);
                }
            }
        }

        // Only publish completed series with matching deployed files and promoted reference.
        Dictionary<string, string> Artifacts() => Directory.EnumerateFiles(Path.Combine(root, "bin"), "*", SearchOption.AllDirectories)
            .Where(p => !manifests.Contains(Path.GetFileName(p)))
            .Append(reference).ToDictionary(p => p, p => Convert.ToHexString(Deployment.Digest(p)));
        var before = Artifacts();
        Directory.Delete(Path.Combine(root, "bin"), true);
        Directory.Delete(Path.Combine(root, "obj"), true);
        Command(root, "build", "-t:Rebuild", "--tl:off", "-v:q");
        var after = Artifacts();
        string[] diff = [.. before.Keys.Union(after.Keys).Where(p => before.GetValueOrDefault(p) != after.GetValueOrDefault(p))];
        if (diff.Length > 0)
        {
            throw new InvalidDataException($"SDK Rebuild mismatch: {string.Join(", ", diff)}");
        }
        Console.Error.WriteLine($"{template}: matched {after.Count} artifacts against SDK Rebuild.");
        rows.ForEach(Console.WriteLine);
    }

    private static void VerifyResponse(string root, string target, string route, string expected, HttpClient http, Stopwatch timer)
    {
        const string Listening = "Now listening on: http://127.0.0.1:";
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var app = Start(root, target, "--urls", "http://127.0.0.1:0");
        try
        {
            while (true)
            {
                string line = ReadLine(app, timeout.Token).Trim();
                if (line.StartsWith(Listening, StringComparison.Ordinal) && int.TryParse(line.AsSpan(Listening.Length), out int port))
                {
                    string response = http.GetStringAsync($"http://127.0.0.1:{port}{route}", timeout.Token).GetAwaiter().GetResult();
                    timer.Stop();
                    if (!response.Contains(expected, StringComparison.Ordinal))
                    {
                        throw new InvalidDataException($"Missing '{expected}' in {route} response.");
                    }
                    return;
                }
            }
        }
        finally
        {
            Stop(app);
        }
    }

    private static string ReadLine(Process process, CancellationToken token) =>
        process.StandardOutput.ReadLineAsync(token).AsTask().WaitAsync(TimeSpan.FromMinutes(2)).GetAwaiter().GetResult()
            ?? throw new EndOfStreamException("Process exited before responding.");

    private static string Command(string root, params string[] args)
    {
        using var process = Start(root, args);
        try
        {
            string output = process.StandardOutput.ReadToEndAsync().WaitAsync(TimeSpan.FromMinutes(2)).GetAwaiter().GetResult();
            if (!process.WaitForExit(15000) || process.ExitCode != 0)
            {
                throw new InvalidOperationException($"dotnet {string.Join(' ', args)} failed: {output}");
            }
            return output;
        }
        finally
        {
            Stop(process);
        }
    }

    private static Process Start(string root, params string[] args)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = root, RedirectStandardOutput = true, RedirectStandardInput = true
        };
        start.Environment["DOTNET_ADD_GLOBAL_TOOLS_TO_PATH"] = "0";
        start.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        start.Environment["DOTNET_NOLOGO"] = "1";
        start.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en-US";
        foreach (string arg in args)
        {
            start.ArgumentList.Add(arg);
        }
        return Process.Start(start)!;
    }

    private static void Stop(Process process)
    {
        if (!process.HasExited)
        {
            process.Kill(entireProcessTree: true);
            if (!process.WaitForExit(10000))
            {
                throw new TimeoutException("Process failed to stop.");
            }
        }
    }
}
