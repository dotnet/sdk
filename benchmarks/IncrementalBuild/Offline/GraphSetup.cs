// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Build.Definition;
using Microsoft.Build.Evaluation;
using Microsoft.Build.Evaluation.Context;
using Microsoft.Build.Execution;
using Microsoft.Build.Graph;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
if (args.Length != 2 || !int.TryParse(args[0], out int width) || width < 2 ||
    !int.TryParse(args[1], out int rounds) || rounds < 1)
{
    throw new ArgumentException("Expected diamond width (at least two) and positive round count.");
}

string root = Directory.CreateTempSubdirectory("graph-setup-").FullName;
try
{
    string entry = QueryGraph.Create(root, width, content: true);
    string source = Path.Combine(root, "Lib0", "Added.cs");
    string local = Path.Combine(root, "Lib1", "Directory.Build.targets");
    string shared = Path.Combine(root, "Directory.Build.props");
    var retained = new ConcurrentDictionary<string, (string Stamp, ProjectInstance Snapshot)>();
    Console.WriteLine("round,case,first,nodes,edges,hits,full_ms,candidate_ms,full_eval_union_ms,candidate_eval_union_ms");
    for (int round = 0; round <= rounds; round++)
    {
        Compare("items", round, 0);
        Compare("unchanged", round, round == 0 ? 0 : width + 2);
        Toggle(source, "class Added {}");
        Compare("glob", round, width + 1);
        Toggle(local, """
            <Project>
              <ItemGroup><ProjectReference Include="../Lib0/Lib0.csproj" /></ItemGroup>
              <Target Name="LocalHook" BeforeTargets="Build" />
            </Project>
            """);
        Compare("edge", round, width + 1);
        File.WriteAllText(shared, $"<Project><PropertyGroup><ProbeRevision>{round}</ProbeRevision></PropertyGroup></Project>");
        Compare("props", round, 0);
    }

    void Compare(string scenario, int round, int expectedHits)
    {
        // Each graph shape (added vs removed edge) gets both execution orders.
        bool fullFirst = round % 4 is 0 or 1;
        var first = Measure(!fullFirst);
        var second = Measure(fullFirst);
        var (full, candidate) = fullFirst ? (first, second) : (second, first);
        if (full.Shape != candidate.Shape || full.Edges != candidate.Edges ||
            candidate.Hits != expectedHits || full.Nodes != width + 2)
        {
            throw new InvalidDataException($"{scenario}: graph mismatch or unexpected reuse ({candidate.Hits}/{expectedHits}).");
        }
        Console.WriteLine($"{round},{scenario},{(fullFirst ? "full" : "candidate")},{full.Nodes},{full.Edges},{candidate.Hits}," +
            $"{full.Total:F3},{candidate.Total:F3},{full.Evaluation:F3},{candidate.Evaluation:F3}");

        Sample Measure(bool candidate)
        {
            bool partial = candidate && scenario == "items";
            bool reuse = candidate && !partial;
            var spans = new ConcurrentQueue<(long Start, long End)>();
            int hits = 0;
            long start = Stopwatch.GetTimestamp();
            using var collection = new ProjectCollection();
            var context = EvaluationContext.Create(EvaluationContext.SharingPolicy.Shared);
            string sharedStamp = reuse ? Fingerprint(root) : "";
            var graph = new ProjectGraph(new ProjectGraphOptions
            {
                EntryPoints = [new ProjectGraphEntryPoint(entry)],
                ProjectCollection = collection,
                ProjectInstanceFactoryFunc = Factory
            });
            var nodes = graph.ProjectNodesTopologicallySorted;
            double elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;

            var lib0 = nodes.Single(n => n.ProjectInstance.FullPath == Path.Combine(root, "Lib0", "Lib0.csproj"));
            var lib1 = nodes.Single(n => n.ProjectInstance.FullPath == Path.Combine(root, "Lib1", "Lib1.csproj"));
            string revision = File.Exists(shared) ? (scenario == "props" ? round : round - 1).ToString() : "";
            if (lib0.ProjectInstance.GetItems("Compile").Any(i => i.EvaluatedInclude == "Added.cs") != File.Exists(source) ||
                lib1.ProjectReferences.Contains(lib0) != File.Exists(local) ||
                nodes.Any(n => n.ProjectInstance.GetPropertyValue("ProbeRevision") != revision) ||
                (!partial && lib1.ProjectInstance.Targets.ContainsKey("LocalHook") != File.Exists(local)))
            {
                throw new InvalidDataException($"Stale glob, reference, hook or shared property in {scenario}.");
            }
            var shape = JsonSerializer.Serialize(nodes.OrderBy(n => n.ProjectInstance.FullPath, StringComparer.Ordinal).Select(n => new
            {
                n.ProjectInstance.FullPath,
                Framework = n.ProjectInstance.GetPropertyValue("TargetFramework"),
                Globals = n.ProjectInstance.GlobalProperties.OrderBy(p => p.Key, StringComparer.Ordinal),
                Children = n.ProjectReferences.Select(c => c.ProjectInstance.FullPath).Order(StringComparer.Ordinal),
                Items = n.ProjectInstance.Items.Where(i => i.ItemType is "ProjectReference" or "Compile" or "Content" or "ProjectReferenceTargets")
                    .Select(i => new
                    {
                        i.ItemType,
                        i.EvaluatedInclude,
                        FullPath = i.ItemType == "ProjectReference" ? i.GetMetadataValue("FullPath") : null,
                        Metadata = i.Metadata.OrderBy(m => m.Name, StringComparer.Ordinal).Select(m => new { m.Name, m.EvaluatedValue })
                    }),
                Targets = scenario == "items" ? null : n.ProjectInstance.Targets.Keys.Order(StringComparer.Ordinal)
            }));
            if (spans.Count + hits != nodes.Count || nodes.Any(n => n.ProjectInstance.EvaluationStage !=
                (partial ? ProjectEvaluationStage.Items : ProjectEvaluationStage.Full)))
            {
                throw new InvalidDataException("Unexpected evaluation count or stage.");
            }
            return new Sample(shape, nodes.Count, graph.ConstructionMetrics.EdgeCount, hits, elapsed, Union());

            ProjectInstance Factory(string file, Dictionary<string, string> globals, ProjectCollection projects)
            {
                string key = "", stamp = "";
                if (reuse)
                {
                    key = JsonSerializer.Serialize(new { file, Globals = globals.OrderBy(p => p.Key, StringComparer.Ordinal) });
                    stamp = sharedStamp + Fingerprint(Path.GetDirectoryName(file)!);
                    if (retained.TryGetValue(key, out var value) && value.Stamp == stamp)
                    {
                        // Discovery only. Never execute targets against a retained instance.
                        System.Threading.Interlocked.Increment(ref hits);
                        return value.Snapshot;
                    }
                }
                long evalStart = Stopwatch.GetTimestamp();
                var instance = ProjectInstance.FromFile(file, new ProjectOptions
                {
                    ProjectCollection = projects,
                    GlobalProperties = globals,
                    EvaluationContext = context,
                    ToolsVersion = "Current",
                    EvaluationStage = partial ? ProjectEvaluationStage.Items : ProjectEvaluationStage.Full
                });
                spans.Enqueue((evalStart, Stopwatch.GetTimestamp()));
                if (reuse)
                {
                    retained[key] = (stamp, instance);
                }
                return instance;
            }

            // Factory calls run concurrently. Count each covered wall-clock interval only once.
            double Union()
            {
                long covered = 0, end = 0;
                foreach (var span in spans.OrderBy(s => s.Start))
                {
                    covered += Math.Max(0, span.End - Math.Max(end, span.Start));
                    end = Math.Max(end, span.End);
                }
                return covered * 1000.0 / Stopwatch.Frequency;
            }
        }
    }
}
finally
{
    Directory.Delete(root, recursive: true);
}

// Closed fixture: only files directly under the root or a project directory can change.
// This is not a dependency tracker for arbitrary MSBuild imports, globs or property functions.
static string Fingerprint(string directory) => JsonSerializer.Serialize(
    Directory.EnumerateFiles(directory).Order(StringComparer.Ordinal).Select(path =>
        new { path, Hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))) }));

static void Toggle(string path, string text)
{
    if (File.Exists(path))
    {
        File.Delete(path);
    }
    else
    {
        File.WriteAllText(path, text);
    }
}

internal sealed record Sample(string Shape, int Nodes, int Edges, int Hits, double Total, double Evaluation);
