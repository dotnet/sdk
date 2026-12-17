// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Microsoft.DotNet.HotReload.UnitTests;

internal class TestHotReloadAgent : IHotReloadAgent
{
    public Action<IEnumerable<RuntimeManagedCodeUpdate>>? ApplyManagedCodeUpdatesImpl = null;
    public Action<RuntimeStaticAssetUpdate>? ApplyStaticAssetUpdateImpl = null;
    public Action<IReadOnlyList<(string message, HotReloadDiagnosticKind kind)>>? ReportDiagnosticsImpl = null;
    public Action? ReportUpdateStartedImpl = null;

    public AgentReporter Reporter { get; set; } = new();
    public string Capabilities { get; set; } = "Baseline";

    public void ApplyManagedCodeUpdates(IEnumerable<RuntimeManagedCodeUpdate> updates)
        => ApplyManagedCodeUpdatesImpl?.Invoke(updates);

    public void ApplyStaticAssetUpdate(RuntimeStaticAssetUpdate update)
        => ApplyStaticAssetUpdateImpl?.Invoke(update);

    public void ReportDiagnostics(IReadOnlyList<(string message, HotReloadDiagnosticKind kind)> diagnostics)
        => ReportDiagnosticsImpl?.Invoke(diagnostics);

    public void ReportInitialized(string? errorMessage)
    {
    }

    public void ReportUpdateStarted()
        => ReportUpdateStartedImpl?.Invoke();

    public void Dispose()
    {
    }
}
