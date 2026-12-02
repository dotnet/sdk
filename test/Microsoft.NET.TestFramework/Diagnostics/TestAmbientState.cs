// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;

namespace Microsoft.NET.TestFramework.Diagnostics;

/// <summary>
/// Writes process-wide ambient state. When test-state diagnostics are enabled, each write is attributed to the test
/// attempt that made it, including writes from work that outlived its test. Otherwise this writes directly.
/// </summary>
/// <remarks>
/// Prefer avoiding process-wide state altogether: pass a working directory or environment to child processes instead.
/// Use these helpers where a test genuinely has to change process state.
/// </remarks>
public static class TestAmbientState
{
    public static void SetEnvironmentVariable(string name, string? value)
    {
        if (TestStateDiagnostics.Default is { } diagnostics)
        {
            diagnostics.SetEnvironmentVariable(name, value);
        }
        else
        {
            Environment.SetEnvironmentVariable(name, value);
        }
    }

    public static void SetCurrentDirectory(string path)
    {
        if (TestStateDiagnostics.Default is { } diagnostics)
        {
            diagnostics.SetCurrentDirectory(path);
        }
        else
        {
            Directory.SetCurrentDirectory(path);
        }
    }

    public static void SetDefaultThreadCurrentCulture(CultureInfo? culture)
    {
        if (TestStateDiagnostics.Default is { } diagnostics)
        {
            diagnostics.SetDefaultThreadCurrentCulture(culture);
        }
        else
        {
            CultureInfo.DefaultThreadCurrentCulture = culture;
        }
    }
}
