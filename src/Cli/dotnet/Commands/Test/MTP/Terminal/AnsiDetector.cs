// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// Portions of the code in this file were ported from the spectre.console by Patrik Svensson, Phil Scott, Nils Andresen
// https://github.com/spectreconsole/spectre.console/blob/04b5dac6398dce0838c48cc3a3b6d1cc8a7f1747/src/Spectre.Console.Ansi/AnsiDetector.cs
// and from the supports-ansi project by Qingrong Ke
// https://github.com/keqingrong/supports-ansi/blob/master/index.js

namespace Microsoft.DotNet.Cli.Commands.Test.Terminal;

/// <summary>
/// Works together with the <see cref="NativeMethods"/> to figure out if the current console is capable of using ANSI output codes.
/// </summary>
internal static class AnsiDetector
{
    public static bool IsAnsiSupported(string? termType)
    {
        if (string.IsNullOrEmpty(termType))
        {
            return false;
        }

        return termType.StartsWith("xterm", StringComparison.Ordinal)
            || termType.StartsWith("rxvt", StringComparison.Ordinal)
            || (termType.IndexOf("eterm", StringComparison.Ordinal) >= 0
                && !termType.StartsWith("eterm-color", StringComparison.Ordinal))
            || termType.StartsWith("screen", StringComparison.Ordinal)
            || termType.IndexOf("tmux", StringComparison.Ordinal) >= 0
            || termType.StartsWith("vt100", StringComparison.Ordinal)
            || termType.StartsWith("vt102", StringComparison.Ordinal)
            || termType.StartsWith("vt220", StringComparison.Ordinal)
            || termType.StartsWith("vt320", StringComparison.Ordinal)
            || termType.IndexOf("ansi", StringComparison.Ordinal) >= 0
            || termType.IndexOf("scoansi", StringComparison.Ordinal) >= 0
            || termType.IndexOf("cygwin", StringComparison.Ordinal) >= 0
            || termType.IndexOf("linux", StringComparison.Ordinal) >= 0
            || termType.IndexOf("konsole", StringComparison.Ordinal) >= 0
            || termType.IndexOf("bvterm", StringComparison.Ordinal) >= 0
            || termType.StartsWith("st-256color", StringComparison.Ordinal)
            || termType.IndexOf("alacritty", StringComparison.Ordinal) >= 0
            || termType.StartsWith("foot", StringComparison.Ordinal)
            || termType.StartsWith("wezterm", StringComparison.Ordinal);
    }
}
