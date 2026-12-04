// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Buffers;
using System.Text.Json;
using Spectre.Console;

namespace Microsoft.DotNet.Tools.Bootstrapper;

/// <summary>
/// Writes progress as JSON Lines for programs that render their own progress UI. Each line is one event:
/// <c>{"version":1,"event":"started|progress|finished","task":1,"description":"...","detail":"...","percent":25}</c>,
/// where <c>detail</c> is optional and <c>percent</c> appears only on <c>progress</c> events.
/// </summary>
public sealed class JsonProgressTarget(TextWriter output, ProgressTaskIds? taskIds = null) : AppendOnlyProgressTarget(progressStepPercent: 1, taskIds)
{
    public const int EventVersion = 1;

    private readonly object _writeLock = new();

    protected override void WriteStarted(int taskId, string description) =>
        WriteEvent("started", taskId, description, detail: null, percent: null);

    protected override void WriteStep(int taskId, string description, string? detail, int percent) =>
        WriteEvent("progress", taskId, description, detail, percent);

    protected override void WriteFinished(int taskId, string description, string? detail) =>
        WriteEvent("finished", taskId, description, detail, percent: null);

    private void WriteEvent(string eventName, int taskId, string description, string? detail, int? percent)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var json = new Utf8JsonWriter(buffer))
        {
            json.WriteStartObject();
            json.WriteNumber("version", EventVersion);
            json.WriteString("event", eventName);
            json.WriteNumber("task", taskId);
            json.WriteString("description", description);
            if (!string.IsNullOrEmpty(detail))
            {
                json.WriteString("detail", detail);
            }
            if (percent is int value)
            {
                json.WriteNumber("percent", value);
            }

            json.WriteEndObject();
        }

        lock (_writeLock)
        {
            output.WriteLine(Encoding.UTF8.GetString(buffer.WrittenSpan));
            output.Flush();
        }
    }
}

/// <summary>
/// Reserves stdout for <see cref="JsonProgressTarget"/> events while a command runs with
/// <c>--progress json</c>, moving all human-readable output to stderr.
/// The console redirection is process-wide, so scopes are only supported serially.
/// </summary>
internal sealed class JsonProgressOutput : IDisposable
{
    private static bool s_activeScope;
    private readonly TextWriter _stdout;
    private readonly IAnsiConsole _previousConsole;
    private readonly int _previousWidth;
    private bool _disposed;

    private JsonProgressOutput()
    {
        if (s_activeScope)
        {
            throw new InvalidOperationException("A JSON progress output scope is already active.");
        }

        s_activeScope = true;
        _stdout = Console.Out;
        _previousConsole = AnsiConsole.Console;
        _previousWidth = _previousConsole.Profile.Width;
        try
        {
            Console.SetOut(Console.Error);
            AnsiConsole.Console = AnsiConsole.Create(new AnsiConsoleSettings { Out = new AnsiConsoleOutput(Console.Error) });
            if (Console.IsErrorRedirected)
            {
                AnsiConsole.Profile.Width = int.MaxValue;
            }
        }
        catch
        {
            try
            {
                Console.SetOut(_stdout);
                AnsiConsole.Console = _previousConsole;
                _previousConsole.Profile.Width = _previousWidth;
            }
            finally
            {
                s_activeScope = false;
            }

            throw;
        }
    }

    public TextWriter Events => _stdout;
    public ProgressTaskIds TaskIds { get; } = new();

    public static JsonProgressOutput Begin() => new();

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            Console.SetOut(_stdout);
            AnsiConsole.Console = _previousConsole;
            AnsiConsole.Profile.Width = _previousWidth;
        }
        finally
        {
            _disposed = true;
            s_activeScope = false;
        }
    }
}
