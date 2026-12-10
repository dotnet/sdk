// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Microsoft.DotNet.Cli.Commands.Test;

/// <summary>
/// The cumulative logical work units a test host instance has settled. A unit is one scheduled test; a folded or
/// runtime-expanded data-driven test is a single unit that settles after its last result, so units are never
/// comparable to test result counts.
/// </summary>
internal readonly record struct TestProgressUnits(long Completed, long Total, bool IsPlanSealed);

internal enum TestProgressSnapshotResult
{
    Accepted,
    Unchanged,
    ModuleNotReporting,
    UnknownInstance,
    SessionNotActive,
    SessionMismatch,
    InvalidValues,
    Regression,
    ConflictingPlan,
}

/// <summary>
/// The progress state of one module (one test application). Mutated only by <see cref="TestProgressTracker"/>.
/// </summary>
internal sealed class TestProgressModule
{
    internal HashSet<string> StartedSessions { get; } = new(StringComparer.Ordinal);

    internal HashSet<string> EndedSessions { get; } = new(StringComparer.Ordinal);

    // A retry may start, so the first attempt is not known to be the only one.
    internal bool RetryMayRun { get; set; }

    internal bool Orchestrated { get; set; }

    // The orchestrator runs its child test hosts one after the other, so the latest instance replaces the previous one.
    internal bool SequentialAttempts { get; set; }

    internal bool MultipleInstances { get; set; }

    internal bool LaterAttempt { get; set; }

    // False once the module can no longer be attributed to a single known instance.
    internal bool Reporting { get; set; } = true;

    internal string? InstanceId { get; set; }

    internal string? SessionUid { get; set; }

    internal TestProgressUnits? Units { get; set; }

    // The run-wide percentage needs a module that is exactly one first-attempt test host.
    internal bool IsRunWideEligible => !RetryMayRun && !Orchestrated && !MultipleInstances && !LaterAttempt && Reporting;
}

/// <summary>
/// Aggregates optional framework-owned progress snapshots into per-module <c>completed/total</c> units and a
/// conservative run-wide percentage. Pure state machine: it performs no I/O and never throws on a bad snapshot.
/// </summary>
/// <remarks>
/// The run-wide percentage is determinate only while every one of the <c>moduleCount</c> modules of the command
/// has been launched, is a first-attempt direct test host (no orchestrator, exactly one instance), and has reported
/// a sealed plan; it is then <c>floor(100 * sum(completed) / sum(total))</c> over raw counts, capped at 99 and
/// monotonic. Anything else - a missing or legacy producer, a late module, retries, sharding, custom orchestrators,
/// an inconsistent snapshot - keeps it indeterminate, and once it is lost it never returns. Missing information is
/// never treated as zero and cancellation never fabricates completion.
/// </remarks>
internal sealed class TestProgressTracker(int moduleCount, Action<int?>? onRunWideProgressChanged = null)
{
    private readonly Lock _lock = new();
    private readonly List<TestProgressModule> _modules = [];
    private int? _runWidePercent;
    private bool _lost;
    private bool _frozen;

    public int? RunWidePercent
    {
        get
        {
            lock (_lock)
            {
                return _runWidePercent;
            }
        }
    }

    /// <summary>
    /// Registers a module when its test application is created. A command whose modules have not all been
    /// registered yet cannot know its total work.
    /// </summary>
    public TestProgressModule RegisterModule(bool retryMayRun)
    {
        var module = new TestProgressModule { RetryMayRun = retryMayRun };
        Update(() => _modules.Add(module));
        return module;
    }

    /// <summary>
    /// Stops publishing run-wide changes; used when the run is cancelled so progress never advances after that.
    /// </summary>
    public void Freeze()
    {
        lock (_lock)
        {
            _frozen = true;
        }
    }

    /// <summary>
    /// An orchestrator launches child test hosts, so the number of instances of the module is unknown. Orchestrators
    /// handshake before they launch their first child.
    /// </summary>
    public void OnOrchestratorHandshake(TestProgressModule module, bool sequentialAttempts)
        => Update(() =>
        {
            module.Orchestrated = true;
            module.SequentialAttempts |= sequentialAttempts;
            if (!module.SequentialAttempts)
            {
                // Concurrent or unknown fan-out has no single "current" instance to attribute a snapshot to.
                module.Reporting = false;
                module.Units = null;
            }
        });

    /// <summary>
    /// Records a test host handshake. Returns <see langword="true"/> when the displayed units of the module were reset.
    /// </summary>
    public bool OnTestHostHandshake(TestProgressModule module, string instanceId, int? attemptNumber)
    {
        bool reset = false;
        Update(() =>
        {
            if (attemptNumber is > 1)
            {
                module.LaterAttempt = true;
            }

            if (module.InstanceId is null)
            {
                module.InstanceId = instanceId;
                return;
            }

            if (string.Equals(module.InstanceId, instanceId, StringComparison.Ordinal))
            {
                return;
            }

            module.MultipleInstances = true;
            module.InstanceId = instanceId;
            module.SessionUid = null;
            reset = module.Units is not null;
            module.Units = null;
            if (!module.SequentialAttempts)
            {
                // A second host without an orchestrator breaks the single-instance assumption: stop attributing progress.
                module.Reporting = false;
            }
        });
        return reset;
    }

    public void OnSessionStarted(TestProgressModule module, string sessionUid)
    {
        lock (_lock)
        {
            module.StartedSessions.Add(sessionUid);
        }
    }

    public void OnSessionEnded(TestProgressModule module, string sessionUid)
    {
        lock (_lock)
        {
            module.EndedSessions.Add(sessionUid);
        }
    }

    public TestProgressUnits? GetUnits(TestProgressModule module)
    {
        lock (_lock)
        {
            return module.Units;
        }
    }

    public TestProgressSnapshotResult OnSnapshot(
        TestProgressModule module,
        string instanceId,
        string sessionUid,
        long completed,
        long total,
        bool isPlanSealed,
        out TestProgressUnits? units)
    {
        TestProgressSnapshotResult result = TestProgressSnapshotResult.Accepted;
        TestProgressUnits? accepted = null;
        Update(() =>
        {
            result = Validate(module, instanceId, sessionUid, completed, total, isPlanSealed);
            if (result != TestProgressSnapshotResult.Accepted)
            {
                return;
            }

            module.SessionUid = sessionUid;
            accepted = new TestProgressUnits(completed, total, isPlanSealed);
            module.Units = accepted;
        });

        units = accepted;
        return result;
    }

    private static TestProgressSnapshotResult Validate(
        TestProgressModule module,
        string instanceId,
        string sessionUid,
        long completed,
        long total,
        bool isPlanSealed)
    {
        if (!module.Reporting)
        {
            return TestProgressSnapshotResult.ModuleNotReporting;
        }

        if (!string.Equals(module.InstanceId, instanceId, StringComparison.Ordinal))
        {
            return TestProgressSnapshotResult.UnknownInstance;
        }

        // The producer flushes its latest snapshot before the session ends, so a snapshot outside the session is stale.
        if (!module.StartedSessions.Contains(sessionUid) || module.EndedSessions.Contains(sessionUid))
        {
            return TestProgressSnapshotResult.SessionNotActive;
        }

        if (module.SessionUid is not null && !string.Equals(module.SessionUid, sessionUid, StringComparison.Ordinal))
        {
            return TestProgressSnapshotResult.SessionMismatch;
        }

        if (completed < 0 || total < 0 || completed > total)
        {
            return TestProgressSnapshotResult.InvalidValues;
        }

        if (module.Units is not { } previous)
        {
            return TestProgressSnapshotResult.Accepted;
        }

        if (completed < previous.Completed || (!previous.IsPlanSealed && total < previous.Total))
        {
            return TestProgressSnapshotResult.Regression;
        }

        if (previous.IsPlanSealed && (!isPlanSealed || total != previous.Total))
        {
            return TestProgressSnapshotResult.ConflictingPlan;
        }

        return completed == previous.Completed && total == previous.Total && isPlanSealed == previous.IsPlanSealed
            ? TestProgressSnapshotResult.Unchanged
            : TestProgressSnapshotResult.Accepted;
    }

    private void Update(Action apply)
    {
        int? published;
        bool changed;
        lock (_lock)
        {
            apply();
            changed = Recompute();
            published = _runWidePercent;
        }

        if (changed)
        {
            onRunWideProgressChanged?.Invoke(published);
        }
    }

    private bool Recompute()
    {
        if (_frozen)
        {
            return false;
        }

        int? computed = ComputeRunWidePercent();
        if (computed is null)
        {
            if (_runWidePercent is null)
            {
                return false;
            }

            _lost = true;
            _runWidePercent = null;
            return true;
        }

        if (_lost || (_runWidePercent is { } current && computed <= current))
        {
            return false;
        }

        _runWidePercent = computed;
        return true;
    }

    private int? ComputeRunWidePercent()
    {
        // Every module of the command must have been launched; a missing module is unknown work, never zero.
        if (_lost || moduleCount <= 0 || _modules.Count != moduleCount)
        {
            return null;
        }

        long completed = 0;
        long total = 0;
        try
        {
            foreach (TestProgressModule module in _modules)
            {
                if (!module.IsRunWideEligible || module.Units is not { IsPlanSealed: true } units)
                {
                    return null;
                }

                completed = checked(completed + units.Completed);
                total = checked(total + units.Total);
            }
        }
        catch (OverflowException)
        {
            return null;
        }

        return total <= 0 ? null : (int)Math.Min(99m, Math.Floor(100m * completed / total));
    }
}
