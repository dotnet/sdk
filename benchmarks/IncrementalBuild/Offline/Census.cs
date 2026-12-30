// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using Microsoft.Build.Framework;
using Microsoft.Build.Logging;

if (args.Length == 0)
{
    throw new ArgumentException("Expected a binlog and optional exact task.parameter names.");
}

var filter = args.Skip(1).ToHashSet(StringComparer.Ordinal);
var active = new Dictionary<(int Node, int Project, int Task), string>();
var counts = new SortedDictionary<string, Counts>(StringComparer.Ordinal);
var replay = new BinaryLogReplayEventSource();
bool succeeded = false;
replay.AnyEventRaised += (_, e) =>
{
    if (e is BuildFinishedEventArgs finished)
    {
        succeeded = finished.Succeeded;
    }

    if (e.BuildEventContext is not { } context)
    {
        return;
    }

    var key = (context.NodeId, context.ProjectContextId, context.TaskId);
    switch (e)
    {
        case TaskStartedEventArgs start:
            active.Add(key, start.TaskName);
            break;
        case TaskFinishedEventArgs:
            active.Remove(key);
            break;
        case TaskParameterEventArgs { Kind: TaskParameterMessageKind.TaskInput } input:
        {
            if (!active.TryGetValue(key, out var task))
            {
                throw new InvalidDataException("Input event without a corresponding task start.");
            }

            string name = $"{task}.{input.ParameterName}";
            if (filter.Count != 0 && !filter.Contains(name))
            {
                return;
            }

            if (!counts.TryGetValue(name, out var count))
            {
                counts.Add(name, count = new Counts());
            }

            // Hash only what the logger recorded. Never retain paths or item graphs.
            using var hash = SHA256.Create();
            using var sink = new CryptoStream(Stream.Null, hash, CryptoStreamMode.Write);
            JsonSerializer.Serialize(sink, input.Items.Cast<object>().Select(Describe));
            sink.FlushFinalBlock();
            count.Add(input.Items.Count, Convert.ToHexString(hash.Hash!));
            break;
        }
    }
};
replay.Replay(args[0], CancellationToken.None);
if (!succeeded || active.Count != 0 || counts.Count == 0 || filter.Except(counts.Keys).Any())
{
    throw new InvalidDataException("Expected a complete successful build with all requested task input events.");
}

Console.WriteLine("parameter,events,items,distinct_lists");
foreach (var (name, count) in counts)
{
    Console.WriteLine($"\"{name.Replace("\"", "\"\"")}\",{count.Events},{count.Items},{count.Distinct}");
}

static object? Describe(object? value)
{
    if (value is not ITaskItem item)
    {
        return value;
    }

    var metadata = item.CloneCustomMetadata();
    return new
    {
        item.ItemSpec,
        Metadata = metadata.Keys.Cast<string>().Order(StringComparer.Ordinal).Select(key => new { key, value = metadata[key] })
    };
}

sealed class Counts
{
    private readonly HashSet<string> _seen = new(StringComparer.Ordinal);
    public long Events { get; private set; }
    public long Items { get; private set; }
    public int Distinct => _seen.Count;

    public void Add(int items, string digest)
    {
        if (_seen.Add(digest) && _seen.Count > 100_000)
        {
            throw new InvalidDataException("Too many distinct lists for one parameter. Narrow the input selection.");
        }

        Events++;
        Items += items;
    }
}
