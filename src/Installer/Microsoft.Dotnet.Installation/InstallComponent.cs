// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Microsoft.Dotnet.Installation;

public enum InstallComponent
{
    SDK,
    Runtime,
    ASPNETCore,
    WindowsDesktop
}

public static class InstallComponentExtensions
{
    // ── Framework-name constants (shared by GetFrameworkName / FromFrameworkName) ──
    public const string RuntimeFrameworkName = "Microsoft.NETCore.App";
    public const string AspNetCoreFrameworkName = "Microsoft.AspNetCore.App";
    public const string WindowsDesktopFrameworkName = "Microsoft.WindowsDesktop.App";

    /// <summary>
    /// Gets the human-readable display name for the component.
    /// Uses shorter, punchier names rather than the full Microsoft.* framework names.
    /// </summary>
    public static string GetDisplayName(this InstallComponent component) => component switch
    {
        InstallComponent.SDK => ".NET SDK",
        InstallComponent.Runtime => "dotnet (runtime)",
        InstallComponent.ASPNETCore => "aspnet (runtime)",
        InstallComponent.WindowsDesktop => "windowsdesktop (runtime)",
        _ => component.ToString()
    };

    /// <summary>
    /// Gets the official framework name for the component (e.g., "Microsoft.NETCore.App").
    /// Used for JSON/machine-readable output.
    /// </summary>
    public static string GetFrameworkName(this InstallComponent component) => component switch
    {
        InstallComponent.SDK => ".NET SDK",
        InstallComponent.Runtime => RuntimeFrameworkName,
        InstallComponent.ASPNETCore => AspNetCoreFrameworkName,
        InstallComponent.WindowsDesktop => WindowsDesktopFrameworkName,
        _ => component.ToString()
    };

    /// <summary>
    /// Resolves a framework name (e.g. "Microsoft.NETCore.App") to the corresponding <see cref="InstallComponent"/>.
    /// Returns null when the name is not recognized.
    /// </summary>
    public static InstallComponent? FromFrameworkName(string frameworkName) => frameworkName switch
    {
        RuntimeFrameworkName => InstallComponent.Runtime,
        AspNetCoreFrameworkName => InstallComponent.ASPNETCore,
        WindowsDesktopFrameworkName => InstallComponent.WindowsDesktop,
        _ => null
    };

    /// <summary>
    /// Gets the install-root-relative folder of a component version, such as <c>sdk/10.0.100</c> or
    /// <c>shared/Microsoft.NETCore.App/10.0.0</c>. This is also the component's subcomponent ID.
    /// </summary>
    public static string GetLayoutPath(this InstallComponent component, string layoutVersion) =>
        component == InstallComponent.SDK
            ? $"sdk/{layoutVersion}"
            : $"shared/{component.GetFrameworkName()}/{layoutVersion}";
}
