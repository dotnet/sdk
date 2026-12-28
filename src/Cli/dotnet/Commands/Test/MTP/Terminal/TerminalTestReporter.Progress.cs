// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Microsoft.DotNet.Cli.Commands.Test.Terminal;

internal sealed partial class TerminalTestReporter
{
    /// <summary>
    /// Gets the tracker that aggregates optional test progress snapshots, or <see langword="null"/> when nothing consumes them.
    /// </summary>
    internal TestProgressTracker? ProgressTracker => _progressTracker;

    /// <summary>
    /// Shows (or clears, when <paramref name="units"/> is <see langword="null"/>) the framework-owned progress of a module.
    /// </summary>
    internal void NotifyModuleProgress(string executionId, TestProgressUnits? units)
    {
        if (!_assemblies.TryGetValue(executionId, out TestProgressState? assemblyRun))
        {
            return;
        }

        assemblyRun.ProgressUnits = units;
        _terminalWithProgress.UpdateWorker(assemblyRun.SlotIndex);
    }

    internal TestProgressUnits? GetModuleProgress(string executionId)
        => _assemblies.TryGetValue(executionId, out TestProgressState? assemblyRun) ? assemblyRun.ProgressUnits : null;
}
