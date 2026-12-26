// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Concurrent;

namespace System.CommandLine.StaticCompletions.Tests;

[AttributeUsage(AttributeTargets.Method)]
public sealed class ShellConditionAttribute(params string[] executables) : ConditionBaseAttribute(ConditionMode.Include)
{
    public override string GroupName => nameof(ShellConditionAttribute);

    public override bool IsConditionMet
    {
        get
        {
            foreach (var executable in executables)
            {
                if (ShellTools.TryResolve(executable) is null)
                {
                    IgnoreMessage = $"The '{executable}' executable is not installed.";
                    return false;
                }
            }

            return true;
        }
    }
}

internal static class ShellTools
{
    private static readonly ConcurrentDictionary<string, Lazy<string?>> s_resolvedExecutables = new(StringComparer.Ordinal);

    internal static string Resolve(string name) =>
        TryResolve(name) ?? throw new InvalidOperationException($"The '{name}' executable is not installed.");

    internal static string? TryResolve(string name) =>
        s_resolvedExecutables.GetOrAdd(name, static executable => new(() => FindExecutable(executable))).Value;

    private static string? FindExecutable(string name)
    {
        foreach (var directory in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            var path = Path.Combine(directory, name);
            if (File.Exists(path))
            {
                return path;
            }
        }

        return null;
    }
}
