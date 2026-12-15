// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#nullable enable

namespace Microsoft.DotNet.HotReload;

/// <summary>
/// Passed to <c>ReportDiagnostics</c> metadata update handlers as <see cref="int"/>.
/// </summary>
internal enum HotReloadDiagnosticKind
{
    /// <summary>
    /// Syntax or semantic error. Restarting the app doesn't fix it.
    /// </summary>
    CompilationError = 1,

    /// <summary>
    /// The change can't be applied until the app is restarted.
    /// </summary>
    RudeEditError = 2,

    /// <summary>
    /// The change is applied, but the app may need to be restarted for it to take effect.
    /// </summary>
    Warning = 3,
}
