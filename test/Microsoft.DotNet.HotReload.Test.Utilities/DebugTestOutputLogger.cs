// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using Microsoft.NET.TestFramework;

namespace Microsoft.DotNet.Watch.UnitTests;

public class DebugTestOutputLogger(ITestOutputHelper logger) : ITestOutputHelper
{
    private readonly StringBuilder _output = new();

    public event Action<string>? OnMessage;

    public string Output => _output.ToString();

    public void Log(string message, [CallerFilePath] string? testPath = null, [CallerLineNumber] int testLine = 0)
        => WriteLine($"[TEST {Path.GetFileName(testPath)}:{testLine}] {message}");

    public void Write(string message)
    {
        _output.Append(message);
        Debug.Write(message);
        logger.Write(message);
        OnMessage?.Invoke(message);
    }

    public void Write(string format, params object[] args)
        => Write(string.Format(format, args));

    public void WriteLine(string message)
    {
        // UTC timestamps measure stalls (such as a slow process launch or a lingering file lock) and correlate the
        // log with the MTP diagnostic logs. Listeners receive the message unchanged.
        var timestampedMessage = $"{DateTime.UtcNow:HH:mm:ss.fff} {message}";

        _output.AppendLine(timestampedMessage);
        Debug.WriteLine(timestampedMessage);

        try
        {
            logger.WriteLine(timestampedMessage);
        }
        catch (InvalidOperationException)
        {
            // test output might have been disposed
        }

        OnMessage?.Invoke(message);
    }

    public void WriteLine(string format, params object[] args)
        => WriteLine(string.Format(format, args));
}
