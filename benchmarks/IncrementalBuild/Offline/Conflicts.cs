// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

global using System;
global using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using Microsoft.Build.Evaluation;
using Microsoft.Build.Framework;
using Microsoft.Build.Logging;
using Microsoft.Build.Utilities;
using Microsoft.NET.Build.Tasks.ConflictResolution;
using Microsoft.NET.Build.Tasks.UnitTests;

if (args.Length != 2)
{
    throw new ArgumentException("Expected an SDK task assembly and a trusted local binlog.");
}

AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.GetFullPath(args[0]));
Replay.Run(args[1]);

static class Replay
{
    public static void Run(string file)
    {
        var replay = new BinaryLogReplayEventSource();
        var engine = new MockBuildEngine();
        var active = new Dictionary<(int, int, int), ResolvePackageFileConflicts>();
        using var outputs = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        long allocated = 0;
        int calls = 0, references = 0;
        bool succeeded = false;
        replay.AnyEventRaised += (_, e) =>
        {
            if (e is BuildFinishedEventArgs finished)
            {
                succeeded = finished.Succeeded;
            }

            if (e.BuildEventContext is not { } c)
            {
                return;
            }

            var key = (c.NodeId, c.ProjectContextId, c.TaskId);
            if (e is TaskStartedEventArgs { TaskName: nameof(ResolvePackageFileConflicts) })
            {
                active.Add(key, new ResolvePackageFileConflicts { BuildEngine = engine });
            }

            if (!active.TryGetValue(key, out var task))
            {
                return;
            }

            if (e is TaskParameterEventArgs { Kind: TaskParameterMessageKind.TaskInput } input)
            {
                var property = typeof(ResolvePackageFileConflicts).GetProperty(input.ParameterName!);
                if (property?.PropertyType == typeof(ITaskItem[]))
                {
                    property.SetValue(task, input.Items.Cast<ITaskItem>().Select(Clone).ToArray());
                }
                else if (property?.PropertyType == typeof(string[]))
                {
                    property.SetValue(task, input.Items.Cast<object>().Select(x => x is ITaskItem i ? i.ItemSpec : x.ToString()).ToArray());
                }
                else
                {
                    throw new InvalidDataException("Unexpected conflict task input.");
                }
            }

            if (e is TaskFinishedEventArgs result)
            {
                long start = GC.GetAllocatedBytesForCurrentThread();
                bool success = task.Execute();
                allocated += GC.GetAllocatedBytesForCurrentThread() - start;
                if (!result.Succeeded || !success || engine.Errors.Count != 0)
                {
                    throw new InvalidDataException("Task failed. Check local paths and SDK installation.");
                }

                var lists = new[] { task.ReferencesWithoutConflicts, task.AnalyzersWithoutConflicts,
                    task.ReferenceCopyLocalPathsWithoutConflicts, task.Conflicts };
                outputs.AppendData(JsonSerializer.SerializeToUtf8Bytes(lists.Select(list => list?.Select(Describe))));
                references += task.References?.Length ?? 0;
                calls++;
                active.Remove(key);
            }
        };
        replay.Replay(file, CancellationToken.None);
        if (!succeeded || active.Count != 0 || references == 0)
        {
            throw new InvalidDataException("Expected a completed successful build with recorded conflict task references.");
        }

        var messages = engine.Messages.Select(m => new { m.Importance, m.Message });
        var warnings = engine.Warnings.Select(w => new { w.Code, w.Message, w.File, w.LineNumber, w.ColumnNumber });
        var diagnostics = SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { messages, warnings }));
        Console.WriteLine("calls,references,allocated_bytes,messages,warnings,outputs_sha256,diagnostics_sha256");
        Console.WriteLine($"{calls},{references},{allocated},{engine.Messages.Count},{engine.Warnings.Count}," +
            $"{Convert.ToHexString(outputs.GetHashAndReset())},{Convert.ToHexString(diagnostics)}");
    }

    private static ITaskItem Clone(ITaskItem source)
    {
        ITaskItem2 item = new TaskItem(ProjectCollection.Escape(source.ItemSpec));
        var metadata = source.CloneCustomMetadata();
        foreach (string key in metadata.Keys)
        {
            item.SetMetadataValueLiteral(key, (string)metadata[key]!);
        }

        return item;
    }

    private static object Describe(ITaskItem item)
    {
        var metadata = item.CloneCustomMetadata();
        return new
        {
            item.ItemSpec,
            Metadata = metadata.Keys.Cast<string>().Order(StringComparer.Ordinal).Select(key => new { key, value = metadata[key] })
        };
    }
}
