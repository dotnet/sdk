// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Microsoft.Dotnet.Installation;

/// <summary>
/// Formatting utilities shared by progress targets.
/// </summary>
public static class ProgressFormatting
{
    /// <summary>
    /// Localized action verb for the "downloading" state.
    /// </summary>
    public static string ActionDownloading => Strings.ProgressActionDownloading;

    /// <summary>
    /// Localized action verb for the "downloaded" state.
    /// </summary>
    public static string ActionDownloaded => Strings.ProgressActionDownloaded;

    /// <summary>
    /// Localized action verb for the "installing" state.
    /// </summary>
    public static string ActionInstalling => Strings.ProgressActionInstalling;

    /// <summary>
    /// Localized action verb for the "installed" state.
    /// </summary>
    public static string ActionInstalled => Strings.ProgressActionInstalled;

    /// <summary>Builds an unpadded progress label from its localized action and install identity.</summary>
    public static string FormatProgressDescription(string action, InstallComponent component, string version) =>
        $"{action} {component.GetDisplayName()} {version}";

    /// <summary>Builds a structured progress label for renderers that align individual fields.</summary>
    public static ProgressDescription CreateProgressDescription(string action, InstallComponent component, string version) =>
        new(action, component.GetDisplayName(), version);

    /// <summary>Formats bytes as MB without renderer-specific alignment.</summary>
    public static string FormatMB(long bytes) =>
        FormattableString.Invariant($"{bytes / (1024.0 * 1024.0):F1} MB");
}

public sealed record ProgressDescription(string Action, string Component, string Version)
{
    public override string ToString() => $"{Action} {Component} {Version}";
}
