// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Microsoft.DotNet.Tools.Bootstrapper.WindowsInstaller;

/// <summary>
/// Raised when a native installer process exits with a code dotnetup treats as a failure.
/// </summary>
[SuppressMessage("Design", "CA1032:Implement standard exception constructors", Justification = "The exit code is required; constructors without it would defeat the type's purpose.")]
internal sealed class InstallerExitCodeException : DotnetInstallException
{
    public InstallerExitCodeException(DotnetInstallErrorCode errorCode, string message, int exitCode, string? version = null, string? component = null)
        : base(errorCode, message, version, component)
    {
        ExitCode = exitCode;
    }

    /// <summary>
    /// Gets the raw exit code returned by the installer process.
    /// </summary>
    public int ExitCode { get; }
}
