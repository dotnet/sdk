// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections;
using System.Globalization;
using System.Text;

namespace Microsoft.NET.TestFramework.Diagnostics;

public static class TestStateEventKind
{
    public const string SessionStarted = nameof(SessionStarted);
    public const string TestStarted = nameof(TestStarted);
    public const string TestEnded = nameof(TestEnded);

    /// <summary>Ambient state differs between two consecutive lifecycle boundaries. Fields list the overlapping cohort, not a culprit.</summary>
    public const string StateChanged = nameof(StateChanged);

    /// <summary>An instrumented write happened while other tests were running but was undone before the next boundary.</summary>
    public const string TransientWrite = nameof(TransientWrite);

    /// <summary>An instrumented write came from an attempt that had already ended.</summary>
    public const string LateWrite = nameof(LateWrite);

    /// <summary>A quiescent checkpoint found state that differs from the previous checkpoint.</summary>
    public const string PersistentLeak = nameof(PersistentLeak);

    public const string CheckpointClean = nameof(CheckpointClean);
    public const string CheckpointNotQuiescent = nameof(CheckpointNotQuiescent);
    public const string DeadlineExceeded = nameof(DeadlineExceeded);
    public const string UnresponsiveAfterCancellation = nameof(UnresponsiveAfterCancellation);
    public const string SessionSummary = nameof(SessionSummary);
}

/// <summary>A diagnostic record. Field values are strings, numbers, booleans, null, lists, or nested field lists.</summary>
public sealed class TestStateEvent
{
    public TestStateEvent(string kind, long sequence, long elapsedMilliseconds, IReadOnlyList<KeyValuePair<string, object?>> fields)
    {
        Kind = kind;
        Sequence = sequence;
        ElapsedMilliseconds = elapsedMilliseconds;
        Fields = fields;
    }

    public string Kind { get; }

    public long Sequence { get; }

    public long ElapsedMilliseconds { get; }

    public IReadOnlyList<KeyValuePair<string, object?>> Fields { get; }

    public object? this[string name]
    {
        get
        {
            foreach (var field in Fields)
            {
                if (string.Equals(field.Key, name, StringComparison.Ordinal))
                {
                    return field.Value;
                }
            }

            return null;
        }
    }

    public string ToJson()
    {
        var builder = new StringBuilder();
        builder.Append("{\"kind\":");
        JsonWriter.WriteString(builder, Kind);
        builder.Append(",\"seq\":").Append(Sequence.ToString(CultureInfo.InvariantCulture));
        builder.Append(",\"elapsedMs\":").Append(ElapsedMilliseconds.ToString(CultureInfo.InvariantCulture));
        foreach (var field in Fields)
        {
            builder.Append(',');
            JsonWriter.WriteString(builder, field.Key);
            builder.Append(':');
            JsonWriter.WriteValue(builder, field.Value);
        }

        builder.Append('}');
        return builder.ToString();
    }

    public override string ToString() => ToJson();
}

public interface ITestStateDiagnosticsSink
{
    void Write(TestStateEvent diagnosticEvent);
}

public sealed class InMemoryTestStateDiagnosticsSink : ITestStateDiagnosticsSink
{
    private readonly List<TestStateEvent> _events = [];

    public IReadOnlyList<TestStateEvent> Events
    {
        get
        {
            lock (_events)
            {
                return _events.ToArray();
            }
        }
    }

    public IReadOnlyList<TestStateEvent> OfKind(string kind) => Events.Where(e => e.Kind == kind).ToArray();

    public void Write(TestStateEvent diagnosticEvent)
    {
        lock (_events)
        {
            _events.Add(diagnosticEvent);
        }
    }
}

/// <summary>Appends one JSON object per line and flushes each event so evidence survives a crash or a killed work item.</summary>
public sealed class JsonLinesTestStateDiagnosticsSink : ITestStateDiagnosticsSink
{
    private readonly object _lock = new();

    public JsonLinesTestStateDiagnosticsSink(string path)
    {
        Path = System.IO.Path.GetFullPath(path);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
    }

    public string Path { get; }

    public void Write(TestStateEvent diagnosticEvent)
    {
        string line = diagnosticEvent.ToJson() + "\n";
        lock (_lock)
        {
            try
            {
                File.AppendAllText(Path, line, Encoding.UTF8);
            }
            catch (IOException)
            {
                // Diagnostics are best effort and must never fail a test.
            }
        }
    }
}

internal static class JsonWriter
{
    public static void WriteValue(StringBuilder builder, object? value)
    {
        switch (value)
        {
            case null:
                builder.Append("null");
                break;
            case string text:
                WriteString(builder, text);
                break;
            case bool flag:
                builder.Append(flag ? "true" : "false");
                break;
            case int or long or double:
                builder.Append(Convert.ToString(value, CultureInfo.InvariantCulture));
                break;
            case IReadOnlyList<KeyValuePair<string, object?>> fields:
                builder.Append('{');
                for (int i = 0; i < fields.Count; i++)
                {
                    if (i > 0)
                    {
                        builder.Append(',');
                    }

                    WriteString(builder, fields[i].Key);
                    builder.Append(':');
                    WriteValue(builder, fields[i].Value);
                }

                builder.Append('}');
                break;
            case IEnumerable items:
                builder.Append('[');
                bool first = true;
                foreach (object? item in items)
                {
                    if (!first)
                    {
                        builder.Append(',');
                    }

                    first = false;
                    WriteValue(builder, item);
                }

                builder.Append(']');
                break;
            default:
                WriteString(builder, value.ToString() ?? string.Empty);
                break;
        }
    }

    public static void WriteString(StringBuilder builder, string text)
    {
        builder.Append('"');
        foreach (char c in text)
        {
            switch (c)
            {
                case '"':
                    builder.Append("\\\"");
                    break;
                case '\\':
                    builder.Append("\\\\");
                    break;
                case '\n':
                    builder.Append("\\n");
                    break;
                case '\r':
                    builder.Append("\\r");
                    break;
                case '\t':
                    builder.Append("\\t");
                    break;
                default:
                    if (c < ' ')
                    {
                        builder.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        builder.Append(c);
                    }

                    break;
            }
        }

        builder.Append('"');
    }
}
