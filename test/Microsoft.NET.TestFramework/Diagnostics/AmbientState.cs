// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Microsoft.NET.TestFramework.Diagnostics;

/// <summary>
/// Process-wide ambient state that parallel tests share. Flow-local state such as
/// <see cref="CultureInfo.CurrentCulture"/> is deliberately excluded.
/// </summary>
/// <remarks>
/// Environment values are kept in memory only so snapshots can be compared; reports contain variable names, never values.
/// </remarks>
public sealed class AmbientStateSnapshot
{
    public static readonly StringComparer EnvironmentKeyComparer =
        Path.DirectorySeparatorChar == '\\' ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    public AmbientStateSnapshot(
        string currentDirectory,
        IReadOnlyDictionary<string, string> environment,
        string defaultThreadCurrentCulture,
        string defaultThreadCurrentUICulture,
        string consoleOut,
        string consoleError,
        string consoleIn)
    {
        CurrentDirectory = currentDirectory;
        Environment = environment;
        DefaultThreadCurrentCulture = defaultThreadCurrentCulture;
        DefaultThreadCurrentUICulture = defaultThreadCurrentUICulture;
        ConsoleOut = consoleOut;
        ConsoleError = consoleError;
        ConsoleIn = consoleIn;
    }

    public string CurrentDirectory { get; }

    public IReadOnlyDictionary<string, string> Environment { get; }

    public string DefaultThreadCurrentCulture { get; }

    public string DefaultThreadCurrentUICulture { get; }

    public string ConsoleOut { get; }

    public string ConsoleError { get; }

    public string ConsoleIn { get; }

    /// <summary>Lists what changed from <paramref name="before"/> to <paramref name="after"/>.</summary>
    public static List<AmbientStateChange> Compare(AmbientStateSnapshot before, AmbientStateSnapshot after)
    {
        var changes = new List<AmbientStateChange>();
        AddIfChanged(changes, AmbientResource.CurrentDirectory, before.CurrentDirectory, after.CurrentDirectory);
        AddIfChanged(changes, AmbientResource.DefaultThreadCurrentCulture, before.DefaultThreadCurrentCulture, after.DefaultThreadCurrentCulture);
        AddIfChanged(changes, AmbientResource.DefaultThreadCurrentUICulture, before.DefaultThreadCurrentUICulture, after.DefaultThreadCurrentUICulture);
        AddIfChanged(changes, AmbientResource.ConsoleOut, before.ConsoleOut, after.ConsoleOut);
        AddIfChanged(changes, AmbientResource.ConsoleError, before.ConsoleError, after.ConsoleError);
        AddIfChanged(changes, AmbientResource.ConsoleIn, before.ConsoleIn, after.ConsoleIn);

        foreach (var pair in before.Environment)
        {
            if (!after.Environment.TryGetValue(pair.Key, out string? value))
            {
                changes.Add(AmbientStateChange.ForEnvironment(pair.Key, AmbientChangeKind.Removed));
            }
            else if (!string.Equals(pair.Value, value, StringComparison.Ordinal))
            {
                changes.Add(AmbientStateChange.ForEnvironment(pair.Key, AmbientChangeKind.Changed));
            }
        }

        foreach (var key in after.Environment.Keys)
        {
            if (!before.Environment.ContainsKey(key))
            {
                changes.Add(AmbientStateChange.ForEnvironment(key, AmbientChangeKind.Added));
            }
        }

        return changes;
    }

    private static void AddIfChanged(List<AmbientStateChange> changes, string resource, string before, string after)
    {
        if (!string.Equals(before, after, StringComparison.Ordinal))
        {
            changes.Add(new AmbientStateChange(resource, key: null, AmbientChangeKind.Changed, before, after));
        }
    }
}

public static class AmbientResource
{
    public const string CurrentDirectory = nameof(CurrentDirectory);
    public const string Environment = nameof(Environment);
    public const string DefaultThreadCurrentCulture = nameof(DefaultThreadCurrentCulture);
    public const string DefaultThreadCurrentUICulture = nameof(DefaultThreadCurrentUICulture);
    public const string ConsoleOut = nameof(ConsoleOut);
    public const string ConsoleError = nameof(ConsoleError);
    public const string ConsoleIn = nameof(ConsoleIn);
}

public enum AmbientChangeKind
{
    Added,
    Removed,
    Changed,
}

/// <summary>One changed resource. <see cref="Before"/> and <see cref="After"/> are always null for environment variables.</summary>
public sealed class AmbientStateChange
{
    public AmbientStateChange(string resource, string? key, AmbientChangeKind kind, string? before, string? after)
    {
        Resource = resource;
        Key = key;
        Kind = kind;
        Before = before;
        After = after;
    }

    public string Resource { get; }

    public string? Key { get; }

    public AmbientChangeKind Kind { get; }

    public string? Before { get; }

    public string? After { get; }

    internal static AmbientStateChange ForEnvironment(string key, AmbientChangeKind kind)
        => new(AmbientResource.Environment, key, kind, before: null, after: null);

    internal bool Matches(string resource, string? key)
        => string.Equals(Resource, resource, StringComparison.Ordinal)
            && (key is null || Key is null || AmbientStateSnapshot.EnvironmentKeyComparer.Equals(Key, key));

    public override string ToString() => Key is null ? $"{Resource} {Kind}" : $"{Resource}[{Key}] {Kind}";
}

/// <summary>Reads and writes the ambient state. The default reads the real process; tests substitute a fake.</summary>
public interface IAmbientStateSource
{
    AmbientStateSnapshot Capture();

    void SetEnvironmentVariable(string name, string? value);

    void SetCurrentDirectory(string path);

    void SetDefaultThreadCurrentCulture(CultureInfo? culture);
}

public sealed class ProcessAmbientStateSource : IAmbientStateSource
{
    public static readonly ProcessAmbientStateSource Instance = new();

    private ProcessAmbientStateSource()
    {
    }

    public AmbientStateSnapshot Capture()
    {
        var environment = new Dictionary<string, string>(AmbientStateSnapshot.EnvironmentKeyComparer);
        foreach (DictionaryEntry entry in Environment.GetEnvironmentVariables())
        {
            environment[(string)entry.Key] = entry.Value as string ?? string.Empty;
        }

        string currentDirectory;
        try
        {
            currentDirectory = Directory.GetCurrentDirectory();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The current directory can be deleted by a test; that is itself a state change worth reporting.
            currentDirectory = $"<unavailable: {ex.GetType().Name}>";
        }

        return new AmbientStateSnapshot(
            currentDirectory,
            environment,
            CultureName(CultureInfo.DefaultThreadCurrentCulture),
            CultureName(CultureInfo.DefaultThreadCurrentUICulture),
            Identity(Console.Out),
            Identity(Console.Error),
            Identity(Console.In));
    }

    public void SetEnvironmentVariable(string name, string? value) => Environment.SetEnvironmentVariable(name, value);

    public void SetCurrentDirectory(string path) => Directory.SetCurrentDirectory(path);

    public void SetDefaultThreadCurrentCulture(CultureInfo? culture) => CultureInfo.DefaultThreadCurrentCulture = culture;

    private static string CultureName(CultureInfo? culture) => culture is null ? "<null>" : culture.Name;

    private static string Identity(object instance)
        => $"{instance.GetType().FullName}@{RuntimeHelpers.GetHashCode(instance).ToString("x8", CultureInfo.InvariantCulture)}";
}
