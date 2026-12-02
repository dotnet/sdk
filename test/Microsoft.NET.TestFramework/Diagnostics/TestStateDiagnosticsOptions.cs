// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;

namespace Microsoft.NET.TestFramework.Diagnostics;

/// <summary>
/// Settings for <see cref="TestStateDiagnostics"/>. Diagnostics are off unless
/// <see cref="EnableVariable"/> is set to <c>1</c> or <c>true</c>.
/// </summary>
public sealed class TestStateDiagnosticsOptions
{
    public const string EnableVariable = "DOTNET_SDK_TEST_STATE_DIAGNOSTICS";
    public const string CheckpointEveryVariable = "DOTNET_SDK_TEST_STATE_DIAGNOSTICS_CHECKPOINT_EVERY";
    public const string OutputDirectoryVariable = "DOTNET_SDK_TEST_STATE_DIAGNOSTICS_DIR";
    public const string DeadlineSecondsVariable = "DOTNET_SDK_TEST_DEADLINE_SECONDS";
    public const string CancellationGraceSecondsVariable = "DOTNET_SDK_TEST_DEADLINE_GRACE_SECONDS";

    /// <summary>Run a quiescent checkpoint after this many test starts; 0 disables checkpoints.</summary>
    public int CheckpointEvery { get; set; }

    /// <summary>Maximum time a checkpoint waits for running tests to drain before reporting "not quiescent".</summary>
    public TimeSpan CheckpointTimeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>Per-test soft deadline reported by the watchdog; <see cref="TimeSpan.Zero"/> disables it.</summary>
    public TimeSpan Deadline { get; set; } = TimeSpan.Zero;

    /// <summary>How long a test may keep running after its cancellation token fired before it is reported as unresponsive.</summary>
    public TimeSpan CancellationGrace { get; set; } = TimeSpan.FromSeconds(30);

    public TimeSpan WatchdogInterval { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>Start the dedicated watchdog thread. Tests can disable it and call <see cref="TestStateDiagnostics.PollWatchdog"/>.</summary>
    public bool StartWatchdogThread { get; set; } = true;

    /// <summary>Let <c>TestCommand</c> terminate child processes when the current test's cancellation token fires.</summary>
    public bool LinkTestCancellationToChildProcesses { get; set; } = true;

    public int HistoryCapacity { get; set; } = 64;

    public static bool IsEnabledInEnvironment
    {
        get
        {
            string? value = Environment.GetEnvironmentVariable(EnableVariable);
            return string.Equals(value, "1", StringComparison.Ordinal)
                || string.Equals(value, "true", StringComparison.OrdinalIgnoreCase);
        }
    }

    public static TestStateDiagnosticsOptions FromEnvironment()
    {
        var options = new TestStateDiagnosticsOptions
        {
            CheckpointEvery = ReadInt(CheckpointEveryVariable) ?? 0,
        };

        if (ReadInt(DeadlineSecondsVariable) is int deadline && deadline > 0)
        {
            options.Deadline = TimeSpan.FromSeconds(deadline);
        }

        if (ReadInt(CancellationGraceSecondsVariable) is int grace && grace > 0)
        {
            options.CancellationGrace = TimeSpan.FromSeconds(grace);
        }

        return options;
    }

    private static int? ReadInt(string variable)
        => int.TryParse(Environment.GetEnvironmentVariable(variable), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
            ? value
            : null;
}
