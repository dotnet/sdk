// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

global using NativeMethodsShared = Microsoft.Build.Framework.NativeMethods;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.Tracing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Build.Construction;
using Microsoft.Build.Definition;
using Microsoft.Build.Evaluation;
using Microsoft.Build.Evaluation.Context;
using Microsoft.Build.Eventing;
using Microsoft.Build.Exceptions;
using Microsoft.Build.Execution;
using Microsoft.Build.Framework;
using Microsoft.Build.Graph;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
if (args.Length != 2 || !int.TryParse(args[0], out int width) || width < 2 ||
    !int.TryParse(args[1], out int rounds) || rounds < 1)
{
    throw new ArgumentException("Expected diamond width (at least two) and positive round count.");
}

string root = Directory.CreateTempSubdirectory("resume-graph-").FullName;
try
{
    string entry = QueryGraph.Create(root, width, content: true);
    int count = width + 2;
    string lateImport = Path.Combine(root, "Root", "Directory.Build.targets");
    File.WriteAllText(lateImport, """
        <Project>
          <UsingTask TaskName="Broken" AssemblyName="Broken" Condition="true and" />
        </Project>
        """);
    var expectedError = Failure(stock: true);
    var resumedError = Failure(stock: false);
    if (expectedError.ProjectFile != lateImport || expectedError.LineNumber != 2 ||
        expectedError.Message != resumedError.Message || expectedError.ErrorCode != resumedError.ErrorCode)
    {
        throw new InvalidDataException("Late diagnostic differs from the installed engine.");
    }
    File.Delete(lateImport);

    InvalidProjectFileException Failure(bool stock)
    {
        try
        {
            Measure(1, suspend: !stock, stock: stock);
        }
        catch (AggregateException ex) when (ex.Flatten().InnerExceptions is [InvalidProjectFileException error])
        {
            return error;
        }
        throw new InvalidDataException("Invalid UsingTask was accepted.");
    }

    foreach (int n in new[] { 0, 1, count })
    {
        var reference = Measure(n, stock: true, execute: n == count);
        using var events = new Passes();
        var candidate = Measure(n, suspend: true, execute: n == count, events: events);
        if (reference.Shape != candidate.Shape)
        {
            int offset = reference.Shape.Zip(candidate.Shape).TakeWhile(pair => pair.First == pair.Second).Count();
            string Name(string text)
            {
                int i = text.LastIndexOf("\"Name\":\"", offset, StringComparison.Ordinal);
                return i < 0 ? "unknown" : text[(i + 8)..text.IndexOf('"', i + 8)];
            }
            throw new InvalidDataException($"Installed engine mismatch: {n} resumed at character {offset} ({Name(reference.Shape)} vs {Name(candidate.Shape)}).");
        }
    }
    Measure(count, heap: true);
    Measure(count, suspend: true, heap: true);
    Console.WriteLine("round,first,projects,resumed,full_ms,discovery_ms,finish_ms,total_ms,full_bytes,candidate_bytes");
    for (int round = 0; round <= rounds; round++)
    {
        foreach (int n in new[] { 0, 1, count })
        {
            bool fullFirst = round % 2 == 1;
            var first = Measure(n, suspend: !fullFirst);
            var second = Measure(n, suspend: fullFirst);
            var (full, candidate) = fullFirst ? (first, second) : (second, first);
            if (full.Shape != candidate.Shape)
            {
                throw new InvalidDataException($"One-shot evaluator mismatch: {n} resumed.");
            }
            Console.WriteLine($"{round},{(fullFirst ? "full" : "resume")},{count},{n},{full.Total:F3}," +
                $"{candidate.Discovery:F3},{candidate.Total - candidate.Discovery:F3},{candidate.Total:F3},{full.Bytes},{candidate.Bytes}");
        }
    }

    Sample Measure(int n, bool suspend = false, bool stock = false, bool execute = false, Passes? events = null, bool heap = false)
    {
        long baseline = heap ? GC.GetTotalMemory(true) : 0;
        long bytes = GC.GetTotalAllocatedBytes(true);
        long start = Stopwatch.GetTimestamp();
        using var projects = new ProjectCollection();
        using var shells = new ProjectCollection();
        var pending = new ConcurrentDictionary<ProjectInstance, EvaluationContinuation>();
        var context = EvaluationContext.Create(EvaluationContext.SharingPolicy.Shared);
        var globals = new Dictionary<string, string>
        {
            ["BuildProjectReferences"] = "false", ["BuildingProject"] = "true", ["SkipResolvePackageAssets"] = "true"
        };
        try
        {
            var graph = new ProjectGraph(new ProjectGraphOptions
            {
                EntryPoints = [new ProjectGraphEntryPoint(entry, globals)],
                ProjectCollection = projects,
                ProjectInstanceFactoryFunc = stock ? null : Factory
            });
            var nodes = graph.ProjectNodesTopologicallySorted;
            double discovery = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            long live = heap ? GC.GetTotalMemory(true) - baseline : 0;
            bool Selected(ProjectInstance p) => n == count || (n == 1 && p.FullPath == entry);
            if (nodes.Count != count || pending.Count != (suspend ? count : 0))
            {
                throw new InvalidDataException("Unexpected graph or checkpoint count.");
            }
            if (suspend)
            {
                Parallel.ForEach(nodes, node =>
                {
                    var instance = node.ProjectInstance;
                    if (Selected(instance))
                    {
                        pending[instance].Resume();
                    }
                    else
                    {
                        pending[instance].Dispose();
                    }
                });
            }
            double total = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            long allocated = GC.GetTotalAllocatedBytes(true) - bytes;
            if (heap)
            {
                Console.Error.WriteLine($"suspend={suspend}, live bytes after discovery={live}, after completion={GC.GetTotalMemory(true) - baseline}");
            }
            var ordered = nodes.OrderBy(node => node.ProjectInstance.FullPath, StringComparer.Ordinal).ToArray();
            foreach (var node in ordered)
            {
                var p = node.ProjectInstance;
                events?.Verify(p.EvaluationId, Selected(p));
                if (events != null)
                {
                    try
                    {
                        pending[p].Resume();
                        throw new InvalidDataException("Checkpoint consumed twice.");
                    }
                    catch (ObjectDisposedException)
                    {
                        // Both completed and discarded instances are single-use.
                    }
                }
                if (suspend && !Selected(p) && (p.Targets.Count != 0 || p.TaskRegistry.TaskRegistrations.Count != 0))
                {
                    throw new InvalidDataException("Discarded checkpoint registered tasks or targets.");
                }
            }
            string shape = JsonSerializer.Serialize(ordered.Select(node =>
            {
                var p = node.ProjectInstance;
                return new
                {
                    p.FullPath, p.InitialTargets, p.ImportPaths,
                    Edges = node.ProjectReferences.Select(r => r.ProjectInstance.FullPath).Order(StringComparer.Ordinal),
                    Properties = p.Properties.OrderBy(v => v.Name, StringComparer.Ordinal).Select(v => new { v.Name, v.EvaluatedValue }),
                    Items = p.Items.Select(i => new { i.ItemType, i.EvaluatedInclude,
                        Metadata = i.Metadata.OrderBy(m => m.Name, StringComparer.Ordinal).Select(m => new { m.Name, m.EvaluatedValue }) }),
                    Execution = !Selected(p) ? null : new
                    {
                        p.DefaultTargets, Tasks = p.TaskRegistry.TaskRegistrations.Count,
                        Targets = p.Targets.Keys.Select(t => new { Name = t,
                            Before = p.GetTargetsWhichRunBefore(t).Select(b => b.TargetName),
                            After = p.GetTargetsWhichRunAfter(t).Select(a => a.TargetName) })
                    }
                };
            }));
            if (execute)
            {
                shape += Execute(nodes, projects);
            }
            return new Sample(discovery, total, allocated, shape);
        }
        finally
        {
            foreach (var checkpoint in pending.Values)
            {
                checkpoint.Dispose();
            }
        }

        ProjectInstance Factory(string file, Dictionary<string, string> properties, ProjectCollection collection)
        {
            var parameters = new BuildParameters(collection);
            var xml = ProjectRootElement.OpenProjectOrSolution(file, properties, "Current", parameters.ProjectRootElementCache, true);
            // The installed engine has no checkpoint constructor. Give both timed sides an empty
            // SDK-free data container at the same path, isolated from the real project's XML cache.
            var shell = ProjectRootElement.Create(shells, NewProjectFileOptions.None);
            shell.FullPath = file;
            var instance = new ProjectInstance(shell, properties, "Current", collection)
            {
                EvaluationId = BuildEventContext.InvalidEvaluationId
            };
            IEvaluatorData<ProjectPropertyInstance, ProjectItemInstance, ProjectMetadataInstance, ProjectItemDefinitionInstance> data = instance;
            data.Properties.Clear();
            data.DefaultTargets = null;
            EvaluationContinuation? checkpoint = suspend ? new() : null;
            if (checkpoint != null)
            {
                pending[instance] = checkpoint;
            }
            Evaluator<ProjectPropertyInstance, ProjectItemInstance, ProjectMetadataInstance, ProjectItemDefinitionInstance>.Evaluate(
                instance, null, xml, ProjectLoadSettings.Default, parameters.MaxNodeCount, parameters.EnvironmentPropertiesInternal,
                parameters.PropertiesFromCommandLine, collection.LoggingService, new ProjectItemInstance.TaskItem.ProjectItemInstanceFactory(instance),
                parameters.ToolsetProvider, null, parameters.ProjectRootElementCache,
                new BuildEventContext(parameters.NodeId, BuildEventContext.InvalidTargetId, BuildEventContext.InvalidProjectContextId, BuildEventContext.InvalidTaskId),
                context.SdkResolverService, BuildEventContext.InvalidSubmissionId, context,
                checkpoint: checkpoint);
            return instance;
        }
    }
}
finally
{
    Directory.Delete(root, recursive: true);
}

static string Execute(IEnumerable<ProjectGraphNode> nodes, ProjectCollection collection)
{
    string[] targets = ["GetTargetFrameworks", "GetTargetPath", "GetNativeManifest", "ResolveProjectReferences",
        "GetCopyToOutputDirectoryItems", "CollectNativeReferences"];
    var answers = new SortedDictionary<string, string>();
    using var manager = new BuildManager();
    manager.BeginBuild(new BuildParameters(collection) { MaxNodeCount = 1 });
    try
    {
        foreach (var node in nodes)
        {
            var p = node.ProjectInstance;
            var result = manager.BuildRequest(new BuildRequestData(p, targets, new HostServices()));
            if (result.OverallResult != BuildResultCode.Success)
            {
                throw new InvalidDataException(p.FullPath, result.Exception);
            }
            foreach (string target in targets)
            {
                answers.Add(p.FullPath + ":" + target, JsonSerializer.Serialize(result.ResultsByTarget[target].Items.Select(item =>
                {
                    var metadata = item.CloneCustomMetadata();
                    return new { item.ItemSpec, Metadata = metadata.Keys.Cast<string>().Order(StringComparer.Ordinal).Select(k => new { k, value = metadata[k] }) };
                })));
            }
        }
    }
    finally
    {
        manager.EndBuild();
    }
    return JsonSerializer.Serialize(answers);
}

sealed record Sample(double Discovery, double Total, long Bytes, string Shape);

sealed class Passes : EventListener
{
    readonly ConcurrentDictionary<int, List<string>> _events = new();
    public Passes() => EnableEvents(MSBuildEventSource.Log, EventLevel.Informational, MSBuildEventSource.Keywords.EvaluationMeasurements);

    protected override void OnEventWritten(EventWrittenEventArgs data)
    {
        if (data.EventSource.Name == "Microsoft-Build" && data.EventId is 113 or 114)
        {
            var row = data.Payload!;
            _events.GetOrAdd((int)row[5]!, _ => []).Add(data.EventId == 114 ? (string)row[2]! : $"{row[1]}:{row[3]}");
        }
    }

    public void Verify(int id, bool full)
    {
        string[] passes = ["initial_properties", "properties", "item_definitions", "items", "using_tasks", "targets"];
        if (!_events.TryGetValue(id, out var actual) ||
            !actual.SequenceEqual(passes.Take(full ? 6 : 4).Append(full ? "full:True" : "items:True")))
        {
            throw new InvalidDataException($"Evaluation {id}: {string.Join(",", actual ?? [])}");
        }
    }
}
