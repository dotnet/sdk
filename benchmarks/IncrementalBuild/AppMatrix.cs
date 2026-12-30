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
        string? graphEdit = null;
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--baseline": baseline = true; break;
                case "--packages": packages = true; break;
                case "--graph" when ++i < args.Length && args[i] is "shared" or "component" or "constant":
                    graphEdit = args[i];
                    break;
                case "--rounds" when ++i < args.Length && int.TryParse(args[i], out rounds) && rounds > 0: break;
                default:
                    Console.Error.WriteLine("Usage: dotnet fastbuild apps [--rounds N] [--baseline] [--packages] [--graph shared|component|constant]");
                    return 2;
            }
        }

        using var http = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false });
        Console.WriteLine("template,source,sdk,variant,round,build_ms,through_response_ms");
        string[] templates = graphEdit == null ? ["web", "webapi", "mvc", "webapp", "blazor"] : ["blazor"];
        foreach (string template in templates)
        {
            BenchmarkGuard.CheckSpace();
            DirectoryInfo root = Directory.CreateTempSubdirectory("fastbuild-app-");
            try
            {
                Measure(root.FullName, template, rounds, baseline, packages && template == "webapi", graphEdit, http);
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

    private static Workload AddGraph(string workspace, string entry)
    {
        var graph = new Workload(workspace, 18, 800, commonOutput: false, groups: 0, libraryEntry: true);
        Command(workspace, "new", "razorclasslib", "-n", "Widgets", "--no-restore");
        string widgets = Path.Combine(workspace, "Widgets", "Widgets.csproj");
        AddReference(entry, "../Widgets/Widgets.csproj");
        AddReference(widgets, "../App/App.csproj");
        File.AppendAllText(Path.Combine(workspace, "MatrixSite", "Components", "Pages", "Home.razor"),
            "\n<Widgets.Component1 />\n");
        File.WriteAllText(Path.Combine(workspace, "Widgets", "Component1.razor"), "<p>original:@(Totals.Read()):end</p>");
        return graph;

        static void AddReference(string project, string include)
        {
            var xml = XDocument.Load(project);
            xml.Root!.Add(new XElement("ItemGroup", new XElement("ProjectReference", new XAttribute("Include", include))));
            xml.Save(project);
        }
    }

    private static void Measure(string workspace, string template, int rounds, bool baseline, bool packages, string? graphEdit, HttpClient http)
    {
        string root = Directory.CreateDirectory(Path.Combine(workspace, "MatrixSite")).FullName;
        string sdk = Command(root, "--version").Trim();
        string[] options = template switch
        {
            "webapi" when !packages => ["--no-openapi"],
            "blazor" => ["--interactivity", "Server"],
            _ => []
        };
        Command(root, ["new", template, "-n", "MatrixSite", "-o", ".", "--no-https", "--no-restore", .. options]);
        string entry = Path.Combine(root, "MatrixSite.csproj");
        XDocument site = XDocument.Load(entry);
        if (site.Descendants("PackageReference").Any() != packages || site.Descendants("ProjectReference").Any())
        {
            throw new InvalidDataException("Unexpected template dependencies.");
        }
        string framework = site.Descendants("TargetFramework").Single().Value;
        string output = Path.Combine(root, "bin", "Debug", framework);
        string target = Path.Combine(output, "MatrixSite.dll");
        (string source, string text) = template switch
        {
            "web" => ("Program.cs", "Hello World!"),
            "webapi" => ("Program.cs", "summaries[Random.Shared.Next(summaries.Length)]"),
            "mvc" => ("Views/Home/Index.cshtml", "Welcome"),
            "webapp" => ("Pages/Index.cshtml", "Welcome"),
            "blazor" => ("Components/Pages/Home.razor", "Hello, world!"),
            _ => throw new ArgumentException(template)
        };
        Workload? graph = graphEdit == null ? null : AddGraph(workspace, entry);
        string[] projects = Directory.GetDirectories(workspace).Where(dir => Directory.EnumerateFiles(dir, "*.csproj").Any()).ToArray();
        if (projects.Length != (graph == null ? 1 : 20))
        {
            throw new InvalidDataException($"Unexpected project count: {projects.Length}.");
        }
        if (graph != null)
        {
            packages = true;
            source = graphEdit == "component" ? "Widgets/Component1.razor" : "Shared/Value.cs";
            text = "original";
        }
        string path = Path.Combine(graph == null ? root : workspace, source);
        string original = File.ReadAllText(path);
        string route = template == "webapi" ? "/weatherforecast" : "/";
        string expected = template == "webapi" ? "\"summary\":" : text;
        if (graph != null)
        {
            expected = $"original:{graph.Expected}:end";
        }
        string scenario = graph != null ? $"blazor-20-{graphEdit}" : packages ? "webapi-openapi" : template;
        string variant = baseline ? "sdk" : "journal-hosted";
        string Bin(string project) => Path.Combine(project, "bin", "Debug", framework);
        var manifests = new List<string>();
        AddManifests(output, "MatrixSite");
        if (graph != null)
        {
            AddManifests(output, "Widgets");
            AddManifests(Bin(Path.Combine(workspace, "Widgets")), "Widgets");
        }
        void AddManifests(string directory, string name)
        {
            manifests.Add(Path.Combine(directory, $"{name}.staticwebassets.endpoints.json"));
            manifests.Add(Path.Combine(directory, $"{name}.staticwebassets.runtime.json"));
        }
        string[] ManifestHashes() => [.. manifests.Select(path => Convert.ToHexString(Deployment.Digest(path)))];
        string[] initial = [];
        List<(int Round, decimal Build, decimal Response)> rows = [];
        Process? session = null;
        try
        {
            for (int round = -1; round <= rounds; round++)
            {
                BenchmarkGuard.CheckSpace();
                if (round >= 0 && graph != null && graphEdit != "component")
                {
                    if (graphEdit == "constant")
                    {
                        graph.Edit(1, 11 + round);
                    }
                    else
                    {
                        graph.Edit(2 + round);
                    }
                    expected = $"original:{graph.Expected}:end";
                }
                else if (round >= 0)
                {
                    expected = $"fastbuild-{round}-";
                    string edit = template == "webapi" ? $"\"{expected}\" + {text}" : expected;
                    File.WriteAllText(path, original.Replace(text, edit));
                    if (graph != null)
                    {
                        expected += $":{graph.Expected}:end";
                    }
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
                        result.Mode != mode || result.Target != target ||
                        (round >= 0 && result.Compilers != (graphEdit == "constant" ? projects.Length : 1)))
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
                rows.Add((round, decimal.Round((decimal)build, 3), decimal.Round((decimal)timer.Elapsed.TotalMilliseconds, 3)));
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
        Dictionary<string, string> Artifacts() => projects.SelectMany(project => Directory.EnumerateFiles(Bin(project), "*", SearchOption.AllDirectories)
            .Where(p => !manifests.Contains(p))
            .Append(Path.Combine(project, "obj", "Debug", framework, "ref", Path.GetFileName(project) + ".dll")))
            .ToDictionary(p => p, p => Convert.ToHexString(Deployment.Digest(p)));
        var before = Artifacts();
        foreach (string project in projects)
        {
            Directory.Delete(Path.Combine(project, "bin"), true);
            Directory.Delete(Path.Combine(project, "obj"), true);
        }
        Command(root, "build", "-t:Rebuild", "--tl:off", "-v:q");
        var after = Artifacts();
        string[] diff = [.. before.Keys.Union(after.Keys).Where(p => before.GetValueOrDefault(p) != after.GetValueOrDefault(p))];
        if (diff.Length > 0)
        {
            throw new InvalidDataException($"SDK Rebuild mismatch: {string.Join(", ", diff)}");
        }
        Console.Error.WriteLine($"{scenario}: matched {after.Count} artifacts against SDK Rebuild.");
        var warm = rows.Where(r => r.Round > 0);
        Console.Error.WriteLine($"{scenario} {variant} ({rounds} edits, median / p95 ms): " +
            $"build {Comparison.Distribution(warm.Select(r => r.Build))}, through HTTP {Comparison.Distribution(warm.Select(r => r.Response))}");
        foreach (var row in rows)
        {
            Console.WriteLine($"{scenario},{source},{sdk},{variant},{row.Round},{row.Build:F3},{row.Response:F3}");
        }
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
