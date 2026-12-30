// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.Build.Construction;
using Microsoft.Build.Evaluation;
using Microsoft.Build.Execution;
using Microsoft.Build.Framework;
using Microsoft.Build.Graph;
using Microsoft.Build.Utilities;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
if (args.Length != 2 || !int.TryParse(args[0], out int width) || width < 2 ||
    !int.TryParse(args[1], out int rounds) || rounds < 1)
{
    throw new ArgumentException("Expected diamond width (at least two) and positive round count.");
}

string[] requests = ["GetTargetFrameworks", "GetTargetPath", "GetNativeManifest",
    "ResolveProjectReferences", "GetCopyToOutputDirectoryItems", "CollectNativeReferences"];
string root = Directory.CreateTempSubdirectory("query-probe-").FullName;
try
{
    Console.WriteLine("round,case,first,projects,nested,reads,outputs,stock_ms,table_ms,stock_graph_ms,table_graph_ms,stock_requests_ms,table_requests_ms");
    for (int round = 0; round <= rounds; round++)
    {
        Compare(round, false);
        Compare(round, true);
    }

    void Compare(int round, bool content)
    {
        string entry = CreateGraph(content);
        bool stockFirst = round % 2 == 1;
        var first = Run(entry, !stockFirst);
        var second = Run(entry, stockFirst);
        var (stock, table) = stockFirst ? (first, second) : (second, first);
        if (stock.Log.Nested < table.Log.Reads || (!content && stock.Log.Nested == table.Log.Reads) ||
            table.Log.Reads == 0 || table.Log.Nested != 0 || stock.Log.Reads != 0 ||
            stock.Log.Diagnostics.Count != 0 || table.Log.Diagnostics.Count != 0)
        {
            throw new InvalidDataException($"Unexpected calls: {stock.Log.Nested} vs {table.Log.Reads} ({table.Log.Nested} nested). " +
                string.Join("\n", stock.Log.Diagnostics.Concat(table.Log.Diagnostics)));
        }

        foreach (var (key, items) in stock.Results)
        {
            string expected = Describe(items), actual = Describe(table.Results[key]);
            if (expected != actual)
            {
                throw new InvalidDataException($"{key}: {expected} != {actual}");
            }
        }
        bool HasHook(string name) => table.Results[(Path.Combine(root, name, name + ".csproj"), "GetCopyToOutputDirectoryItems")]
            .Any(i => Path.GetFileName(i.ItemSpec) == "hook.txt" && i.GetMetadata("CopyToOutputDirectory") == "IfDifferent");
        if (HasHook("Lib0") || HasHook("Lib1") != content || HasHook("Root") != content ||
            table.Results[(Path.Combine(root, "Lib0", "Lib0.csproj"), "CollectNativeReferences")].Length != (content ? 1 : 0))
        {
            throw new InvalidDataException("Expected hook, private-edge or native manifest behavior was not exercised.");
        }
        Console.WriteLine($"{round},{(content ? "hooks" : "plain")},{(stockFirst ? "stock" : "table")},{width + 2}," +
            $"{stock.Log.Nested},{table.Log.Reads},{stock.Results.Values.Sum(v => v.Length)},{stock.Ms:F3},{table.Ms:F3}," +
            $"{stock.GraphMs:F3},{table.GraphMs:F3},{stock.RequestMs:F3},{table.RequestMs:F3}");
    }

    (Results Results, Counts Log, double Ms, double GraphMs, double RequestMs) Run(string entry, bool direct)
    {
        var log = new Counts();
        var results = new Results();
        var hosts = new HostServices();
        long start = Stopwatch.GetTimestamp();
        using var collection = new ProjectCollection();
        var common = ProjectRootElement.Open(Path.Combine(Environment.GetEnvironmentVariable("MSBuildExtensionsPath")!,
            "Microsoft.Common.CurrentVersion.targets"), collection);
        var callers = new HashSet<string>(StringComparer.Ordinal);
        if (direct)
        {
            // Modify only the private collection's in-memory task dispatch, not the SDK on disk.
            common.AddUsingTask(nameof(ReadResults), typeof(ReadResults).Assembly.Location, null);
            foreach (var target in common.Targets.Where(t => t.Name is "_GetProjectReferenceTargetFrameworkProperties"
                or "ResolveProjectReferences" or "_GetCopyToOutputDirectoryItemsFromTransitiveProjectReferences"))
            {
                foreach (var task in target.Tasks.Where(t => t.Name == "MSBuild").ToArray())
                {
                    callers.Add(target.Name);
                    var read = common.CreateTaskElement(nameof(ReadResults));
                    target.InsertBeforeChild(read, task);
                    read.Condition = task.Condition;
                    string query = task.GetParameter("Targets");
                    if (query is "GetNativeManifest" or "$(_RecursiveTargetForContentCopying)")
                    {
                        string targetName = query == "GetNativeManifest" ? query : "GetCopyToOutputDirectoryItems";
                        read.Condition = $"'$(_Empty{targetName})' != 'true' and ({task.Condition})";
                    }
                    foreach (var (key, value) in task.Parameters)
                    {
                        read.SetParameter(key, value);
                    }
                    foreach (var output in task.Outputs)
                    {
                        read.AddOutputItem(output.TaskParameter, output.ItemType, output.Condition);
                    }
                    target.RemoveChild(task);
                }
            }
        }
        var globals = new Dictionary<string, string>
        {
            ["BuildProjectReferences"] = "false",
            ["BuildingProject"] = "true",
            ["SkipResolvePackageAssets"] = "true"
        };
        var graph = new ProjectGraph(entry, globals, collection);
        // Only the generated graph is supported: one configuration per path, no property-changing edges.
        if (graph.ProjectNodes.Count != width + 2 ||
            graph.ProjectNodes.Select(n => n.ProjectInstance.FullPath).Distinct(StringComparer.Ordinal).Count() != graph.ProjectNodes.Count ||
            graph.ProjectNodes.Any(n => n.ProjectInstance.GetPropertyValue("_RecursiveTargetForContentCopying") != "GetCopyToOutputDirectoryItems"))
        {
            throw new InvalidDataException("Unexpected evaluated configuration count.");
        }
        double graphMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;

        using var manager = new BuildManager();
        manager.BeginBuild(new BuildParameters(collection) { MaxNodeCount = 1, Loggers = [log], HostServices = hosts });
        long requestStart = Stopwatch.GetTimestamp();
        double requestMs;
        try
        {
            foreach (var node in graph.ProjectNodesTopologicallySorted)
            {
                var instance = node.ProjectInstance;
                if (direct)
                {
                    foreach (string query in new[] { "GetNativeManifest", "GetCopyToOutputDirectoryItems" })
                    {
                        if (node.ProjectReferences.All(child => results[(child.ProjectInstance.FullPath, query)].Length == 0))
                        {
                            instance.SetProperty("_Empty" + query, "true");
                        }
                    }
                }
                foreach (string target in callers)
                {
                    hosts.RegisterHostObject(instance.FullPath, target, nameof(ReadResults), results);
                }
                var result = manager.BuildRequest(new BuildRequestData(instance, requests, hosts));
                if (result.OverallResult != BuildResultCode.Success)
                {
                    throw new InvalidDataException($"{instance.FullPath}: {string.Join("\n", log.Diagnostics)}", result.Exception);
                }
                foreach (string target in requests)
                {
                    results.Add((instance.FullPath, target), result.ResultsByTarget[target].Items);
                }
            }
            requestMs = Stopwatch.GetElapsedTime(requestStart).TotalMilliseconds;
        }
        finally
        {
            manager.EndBuild();
        }
        return (results, log, Stopwatch.GetElapsedTime(start).TotalMilliseconds, graphMs, requestMs);
    }
}
finally
{
    Directory.Delete(root, recursive: true);
}

static string Describe(ITaskItem[] items) => JsonSerializer.Serialize(items.Select(item =>
{
    var metadata = item.CloneCustomMetadata();
    return new { item.ItemSpec, Metadata = metadata.Keys.Cast<string>().Order(StringComparer.Ordinal).Select(k => new { k, value = metadata[k] }) };
}));

string CreateGraph(bool content)
{
    string Create(string name, string body)
    {
        string path = Path.Combine(Directory.CreateDirectory(Path.Combine(root, name)).FullName, $"{name}.csproj");
        File.WriteAllText(path, $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net{Environment.Version.Major}.0</TargetFramework></PropertyGroup>
              {body}
              <Target Name="CollectNativeReferences" DependsOnTargets="ResolveProjectReferences" Returns="@(NativeReference)" />
            </Project>
            """);
        return path;
    }
    Create("Shared", content ? """
        <ItemGroup>
          <Content Include="base.txt" TargetPath="assets/base.txt" CopyToOutputDirectory="PreserveNewest" />
        </ItemGroup>
        <Target Name="AddContent" BeforeTargets="AssignTargetPaths">
          <ItemGroup><Content Include="hook.txt" CopyToOutputDirectory="IfDifferent" /></ItemGroup>
        </Target>
        <Target Name="AddManifest" BeforeTargets="GetNativeManifest">
          <ItemGroup><ComputedApplicationManifest Include="native.manifest" /></ItemGroup>
        </Target>
        """ : "");
    var references = new List<string>();
    for (int i = 0; i < width; i++)
    {
        Create($"Lib{i}", $"""
            <ItemGroup>
              <ProjectReference Include="../Shared/Shared.csproj" Edge="{i}" Private="{(!content || i != 0)}" />
              <Content Include="local.txt" TargetPath="lib{i}.txt" CopyToOutputDirectory="Always" Condition="{content}" />
            </ItemGroup>
            """);
        references.Add($"<ProjectReference Include=\"../Lib{i}/Lib{i}.csproj\" />");
    }
    return Create("Root", $"<ItemGroup>{string.Join("", references)}</ItemGroup>");
}

sealed class Results : Dictionary<(string, string), ITaskItem[]>, ITaskHost;

public sealed class ReadResults : Task
{
    public ITaskItem[] Projects { get; set; } = [];
    public string Targets { get; set; } = "";
    public string[] Properties { get; set; } = [];
    public string[] RemoveProperties { get; set; } = [];
    public bool BuildInParallel { get; set; }
    public bool SkipNonexistentTargets { get; set; }
    [Output] public ITaskItem[] TargetOutputs { get; private set; } = [];

    public override bool Execute()
    {
        if (Properties.Length != 0 || RemoveProperties.Any(p => p is "BuildProjectReferences" or "BuildingProject" or "SkipResolvePackageAssets" or "IsGraphBuild"))
        {
            Log.LogError("Cannot reuse a result across configurations: " + string.Join(";", Properties));
            return false;
        }
        var table = (IReadOnlyDictionary<(string, string), ITaskItem[]>)HostObject;
        var outputs = new List<ITaskItem>();
        foreach (var edge in Projects)
        {
            string path = edge.GetMetadata("FullPath");
            foreach (ITaskItem2 result in table[(path, Targets)])
            {
                // TaskItem(ITaskItem) would synthesize OriginalItemSpec from the DLL, not the referencing edge.
                var copy = new TaskItem(result.EvaluatedIncludeEscaped, result.CloneCustomMetadataEscaped());
                edge.CopyMetadataTo(copy);
                if (copy.GetMetadata("MSBuildSourceProjectFile").Length == 0)
                {
                    copy.SetMetadata("MSBuildSourceProjectFile", path);
                }
                if (copy.GetMetadata("MSBuildSourceTargetName").Length == 0)
                {
                    copy.SetMetadata("MSBuildSourceTargetName", Targets);
                }
                outputs.Add(copy);
            }
        }
        TargetOutputs = outputs.ToArray();
        return true;
    }
}

sealed class Counts : ILogger
{
    public LoggerVerbosity Verbosity { get; set; } = LoggerVerbosity.Normal;
    public string? Parameters { get; set; }
    public int Nested, Reads;
    public List<string> Diagnostics { get; } = [];
    public void Initialize(IEventSource events)
    {
        events.TaskStarted += (_, e) =>
        {
            switch (e.TaskName)
            {
                case "MSBuild": Nested++; break;
                case nameof(ReadResults): Reads++; break;
                case "Csc" or "RestoreTask": throw new InvalidDataException(e.TaskName);
            }
        };
        events.ErrorRaised += (_, e) => Diagnostics.Add($"{e.Code}: {e.Message}");
        events.WarningRaised += (_, e) => Diagnostics.Add($"{e.Code}: {e.Message}");
    }
    public void Shutdown() { }
}
