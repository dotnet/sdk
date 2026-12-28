// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Globalization;

namespace Microsoft.NET.TestFramework.Diagnostics;

/// <summary>
/// Report-only detection of shared ambient-state changes and per-test deadline overruns that stays sound when tests run
/// in parallel.
/// </summary>
/// <remarks>
/// <para>
/// Every test start and end is a lifecycle boundary. At each boundary the engine snapshots the process state and compares
/// it with the previous boundary. A difference is reported together with the cohort of attempts that were running in that
/// interval. Any writer that was running when the write happened belongs to that cohort, so the cohort is a sound
/// candidate set. The engine never blames the test that happens to finish and never restores state, because other tests
/// may depend on it while they run. Work that lost its test identity (suppressed flow, native callbacks, long-lived
/// workers) can also write, so <c>unknownWriterPossible</c> is always reported.
/// </para>
/// <para>
/// Writes through <see cref="TestAmbientState"/> are attributed precisely: the writer's attempt flows via
/// <see cref="AsyncLocal{T}"/>, and its shared completion flag identifies writes from work that outlived its test.
/// </para>
/// </remarks>
public sealed class TestStateDiagnostics : IDisposable
{
    private const int MaxListedAttempts = 32;
    private const int MaxListedRecentlyCompleted = 8;

    private static readonly Lazy<TestStateDiagnostics?> s_default = new(CreateDefault, LazyThreadSafetyMode.ExecutionAndPublication);

    private readonly AsyncLocal<TestAttempt?> _current = new();
    private readonly object _lock = new();
    private readonly TestStateDiagnosticsOptions _options;
    private readonly IAmbientStateSource _source;
    private readonly ITestStateDiagnosticsSink _sink;
    private readonly Func<long> _clock;
    private readonly Dictionary<long, TestAttempt> _active = [];
    private readonly Queue<TestAttempt> _history = new();
    private readonly List<TestAttempt> _checkpointBatch = [];
    private readonly Dictionary<string, int> _eventCounts = new(StringComparer.Ordinal);
    private readonly Thread? _watchdog;
    private readonly ManualResetEventSlim _disposed = new(initialState: false);

    private List<WriteRecord> _pendingWrites = [];
    private AmbientStateSnapshot _lastSnapshot;
    private AmbientStateSnapshot _checkpointBaseline;
    private long _lastObservedSequence;
    private long _sequence;
    private long _nextAttemptId;
    private int _startsSinceCheckpoint;
    private bool _checkpointInProgress;
    private bool _checkpointDeferredUntilQuiescent;
    private int _summaryWritten;

    public TestStateDiagnostics(
        TestStateDiagnosticsOptions options,
        IAmbientStateSource source,
        ITestStateDiagnosticsSink sink,
        Func<long>? clockMilliseconds = null)
    {
        _options = options;
        _source = source;
        _sink = sink;

        if (clockMilliseconds is null)
        {
            var stopwatch = Stopwatch.StartNew();
            _clock = () => stopwatch.ElapsedMilliseconds;
        }
        else
        {
            _clock = clockMilliseconds;
        }

        _lastSnapshot = _checkpointBaseline = source.Capture();
        Emit(TestStateEventKind.SessionStarted, 0,
            ("checkpointEvery", options.CheckpointEvery),
            ("deadlineMs", (long)options.Deadline.TotalMilliseconds),
            ("cancellationGraceMs", (long)options.CancellationGrace.TotalMilliseconds));

        if (options.StartWatchdogThread)
        {
            _watchdog = new Thread(RunWatchdog) { IsBackground = true, Name = "SDK test state watchdog" };
            _watchdog.Start();
        }
    }

    private static readonly AsyncLocal<TestStateDiagnostics?> s_flowOverride = new();

    /// <summary>
    /// The engine for the current flow: one installed by <see cref="UseInCurrentFlow"/>, otherwise the process-wide engine,
    /// which is null unless <see cref="TestStateDiagnosticsOptions.EnableVariable"/> is set.
    /// </summary>
    public static TestStateDiagnostics? Default => s_flowOverride.Value ?? s_default.Value;

    /// <summary>
    /// Routes <see cref="Default"/> to <paramref name="engine"/> for the calling flow only, so the diagnostics can be tested
    /// without affecting tests that run in parallel. Must be called from a synchronous method.
    /// </summary>
    public static void UseInCurrentFlow(TestStateDiagnostics? engine) => s_flowOverride.Value = engine;

    /// <summary>The cancellation token of the test running in the current flow, when diagnostics opted into linking it.</summary>
    public static CancellationToken CurrentTestCancellationToken
        => Default is { } engine && engine._options.LinkTestCancellationToChildProcesses && engine.CurrentAttempt is { } attempt
            ? attempt.CancellationToken
            : CancellationToken.None;

    public TestAttempt? CurrentAttempt => _current.Value;

    public TestStateDiagnosticsOptions Options => _options;

    /// <summary>
    /// Starts an attempt and makes it the current one for this flow. Must be called from a synchronous method:
    /// <see cref="AsyncLocal{T}"/> values set inside an async method do not flow back to its caller.
    /// </summary>
    public TestAttempt Begin(string displayName, string? fullName, CancellationToken cancellationToken)
    {
        TestAttempt attempt;
        lock (_lock)
        {
            if (_options.CheckpointEvery > 0)
            {
                bool waitedForCheckpoint = false;
                while (_checkpointInProgress)
                {
                    waitedForCheckpoint = true;
                    Monitor.Wait(_lock);
                }

                if (!waitedForCheckpoint
                    && !_checkpointDeferredUntilQuiescent
                    && _startsSinceCheckpoint >= _options.CheckpointEvery)
                {
                    RunCheckpointLocked();
                }
            }

            long sequence = ++_sequence;
            ObserveLocked(sequence, TestStateEventKind.TestStarted, displayName);

            attempt = new TestAttempt(++_nextAttemptId, displayName, fullName, sequence, _clock(), cancellationToken);
            _active.Add(attempt.Id, attempt);
            if (_options.CheckpointEvery > 0)
            {
                _checkpointBatch.Add(attempt);
                _startsSinceCheckpoint++;
            }

            Emit(TestStateEventKind.TestStarted, sequence,
                ("attempt", attempt.Id),
                ("test", attempt.DisplayName),
                ("fullName", attempt.FullName),
                ("concurrent", _active.Count - 1));
        }

        attempt.ObserveCancellation(_clock);
        _current.Value = attempt;
        return attempt;
    }

    public void End(TestAttempt attempt, string? outcome)
    {
        lock (_lock)
        {
            if (attempt.IsCompleted || !_active.ContainsKey(attempt.Id))
            {
                return;
            }

            long sequence = ++_sequence;

            // The ending attempt belongs to the cohort of the interval that it closes, so observe before deactivating it.
            ObserveLocked(sequence, TestStateEventKind.TestEnded, attempt.DisplayName);
            _active.Remove(attempt.Id);

            long now = _clock();
            attempt.Complete(sequence, now, outcome);
            _history.Enqueue(attempt);
            while (_history.Count > Math.Max(1, _options.HistoryCapacity))
            {
                _history.Dequeue();
            }

            if (_active.Count == 0)
            {
                _checkpointDeferredUntilQuiescent = false;
            }

            Emit(TestStateEventKind.TestEnded, sequence,
                ("attempt", attempt.Id),
                ("test", attempt.DisplayName),
                ("outcome", outcome),
                ("durationMs", now - attempt.StartTimestamp),
                ("cancellationRequested", attempt.CancellationRequestedTimestamp != 0));

            if (_checkpointInProgress && _active.Count == 0)
            {
                Monitor.PulseAll(_lock);
            }
        }
    }

    public void SetEnvironmentVariable(string name, string? value)
        => Write(AmbientResource.Environment, name, () => _source.SetEnvironmentVariable(name, value));

    public void SetCurrentDirectory(string path)
        => Write(AmbientResource.CurrentDirectory, null, () => _source.SetCurrentDirectory(path));

    public void SetDefaultThreadCurrentCulture(CultureInfo? culture)
        => Write(AmbientResource.DefaultThreadCurrentCulture, null, () => _source.SetDefaultThreadCurrentCulture(culture));

    /// <summary>Checks running attempts against the deadline and cancellation grace. The watchdog thread calls this periodically.</summary>
    public void PollWatchdog()
    {
        long now = _clock();
        lock (_lock)
        {
            foreach (var attempt in _active.Values)
            {
                long elapsed = now - attempt.StartTimestamp;
                if (_options.Deadline > TimeSpan.Zero
                    && elapsed > (long)_options.Deadline.TotalMilliseconds
                    && attempt.TryMarkDeadlineReported())
                {
                    Emit(TestStateEventKind.DeadlineExceeded, _sequence,
                        ("attempt", attempt.Id),
                        ("test", attempt.DisplayName),
                        ("fullName", attempt.FullName),
                        ("elapsedMs", elapsed),
                        ("deadlineMs", (long)_options.Deadline.TotalMilliseconds),
                        ("cancellationRequested", attempt.CancellationRequestedTimestamp != 0),
                        ("concurrent", Describe(_active.Values.Where(a => a != attempt))),
                        ("recentlyCompleted", DescribeRecentlyCompleted()));
                }

                long cancelledAt = attempt.CancellationRequestedTimestamp;
                if (cancelledAt != 0
                    && now - cancelledAt > (long)_options.CancellationGrace.TotalMilliseconds
                    && attempt.TryMarkUnresponsiveReported())
                {
                    Emit(TestStateEventKind.UnresponsiveAfterCancellation, _sequence,
                        ("attempt", attempt.Id),
                        ("test", attempt.DisplayName),
                        ("fullName", attempt.FullName),
                        ("elapsedMs", elapsed),
                        ("sinceCancellationMs", now - cancelledAt),
                        ("graceMs", (long)_options.CancellationGrace.TotalMilliseconds),
                        ("concurrent", Describe(_active.Values.Where(a => a != attempt))));
                }
            }
        }
    }

    /// <summary>Writes a summary including attempts that never ended (hung tests or tests abandoned by a timeout).</summary>
    public void WriteSummary()
    {
        if (Interlocked.Exchange(ref _summaryWritten, 1) != 0)
        {
            return;
        }

        lock (_lock)
        {
            long sequence = ++_sequence;
            ObserveLocked(sequence, TestStateEventKind.SessionSummary, boundaryName: null);
            Emit(TestStateEventKind.SessionSummary, sequence,
                ("attempts", _nextAttemptId),
                ("stillRunning", Describe(_active.Values)),
                ("eventCounts", _eventCounts.OrderBy(p => p.Key, StringComparer.Ordinal)
                    .Select(p => new KeyValuePair<string, object?>(p.Key, p.Value)).ToList()));
        }
    }

    public void Dispose()
    {
        _disposed.Set();
        _watchdog?.Join(TimeSpan.FromSeconds(5));
    }

    private void Write(string resource, string? key, Action write)
    {
        TestAttempt? attempt = _current.Value;
        bool flowSuppressed = ExecutionContext.IsFlowSuppressed();
        lock (_lock)
        {
            write();
            long sequence = ++_sequence;
            var record = new WriteRecord(
                resource,
                key,
                sequence,
                attempt,
                writerCompleted: attempt?.IsCompleted ?? false,
                flowSuppressed,
                concurrent: _active.Values.Where(a => a != attempt).ToArray());
            _pendingWrites.Add(record);

            if (record.WriterCompleted)
            {
                Emit(TestStateEventKind.LateWrite, sequence,
                    ("resource", resource),
                    ("key", key),
                    ("write", record.Describe()),
                    ("running", Describe(_active.Values)));
            }
        }
    }

    private void ObserveLocked(long sequence, string boundary, string? boundaryName)
    {
        AmbientStateSnapshot snapshot = _source.Capture();
        List<AmbientStateChange> changes = AmbientStateSnapshot.Compare(_lastSnapshot, snapshot);
        List<WriteRecord> writes = _pendingWrites;
        _pendingWrites = [];
        var matched = new HashSet<WriteRecord>();

        if (changes.Count > 0)
        {
            var describedChanges = new List<object?>();
            foreach (var change in changes)
            {
                var writers = writes.Where(w => change.Matches(w.Resource, w.Key)).ToList();
                matched.UnionWith(writers);
                describedChanges.Add(Fields(
                    ("resource", change.Resource),
                    ("key", change.Key),
                    ("kind", change.Kind.ToString()),
                    ("before", change.Before),
                    ("after", change.After),
                    ("instrumentedWrites", writers.Select(w => (object?)w.Describe()).ToList())));
            }

            Emit(TestStateEventKind.StateChanged, sequence,
                ("boundary", boundary),
                ("boundaryTest", boundaryName),
                ("fromSeq", _lastObservedSequence),
                ("toSeq", sequence),
                ("changes", describedChanges),
                ("cohort", Describe(_active.Values)),
                ("recentlyCompleted", DescribeRecentlyCompleted()),
                ("unknownWriterPossible", true));
        }

        foreach (var write in writes)
        {
            if (!matched.Contains(write) && write.Concurrent.Length > 0)
            {
                Emit(TestStateEventKind.TransientWrite, sequence,
                    ("resource", write.Resource),
                    ("key", write.Key),
                    ("write", write.Describe()),
                    ("exposedTo", Describe(write.Concurrent)));
            }
        }

        _lastSnapshot = snapshot;
        _lastObservedSequence = sequence;
    }

    private void RunCheckpointLocked()
    {
        _checkpointInProgress = true;
        try
        {
            var stopwatch = Stopwatch.StartNew();
            while (_active.Count > 0)
            {
                TimeSpan remaining = _options.CheckpointTimeout - stopwatch.Elapsed;
                if (remaining <= TimeSpan.Zero)
                {
                    break;
                }

                Monitor.Wait(_lock, remaining);
            }

            long sequence = ++_sequence;
            if (_active.Count > 0)
            {
                // Keep the batch and the baseline: the next checkpoint widens the window instead of guessing.
                _checkpointDeferredUntilQuiescent = true;
                Emit(TestStateEventKind.CheckpointNotQuiescent, sequence,
                    ("waitedMs", stopwatch.ElapsedMilliseconds),
                    ("stillRunning", Describe(_active.Values)));
            }
            else
            {
                ObserveLocked(sequence, "Checkpoint", boundaryName: null);
                List<AmbientStateChange> leaks = AmbientStateSnapshot.Compare(_checkpointBaseline, _lastSnapshot);
                if (leaks.Count > 0)
                {
                    Emit(TestStateEventKind.PersistentLeak, sequence,
                        ("changes", leaks.Select(c => (object?)Fields(
                            ("resource", c.Resource),
                            ("key", c.Key),
                            ("kind", c.Kind.ToString()),
                            ("before", c.Before),
                            ("after", c.After))).ToList()),
                        ("batch", Describe(_checkpointBatch)),
                        ("unknownWriterPossible", true));
                }
                else
                {
                    Emit(TestStateEventKind.CheckpointClean, sequence, ("batchSize", _checkpointBatch.Count));
                }

                _checkpointBaseline = _lastSnapshot;
                _checkpointBatch.Clear();
            }

            _startsSinceCheckpoint = 0;
        }
        finally
        {
            _checkpointInProgress = false;
            Monitor.PulseAll(_lock);
        }
    }

    private void RunWatchdog()
    {
        while (!_disposed.Wait(_options.WatchdogInterval))
        {
            try
            {
                PollWatchdog();
            }
            catch (Exception)
            {
                // The watchdog is diagnostic only; it must never crash the test process.
            }
        }
    }

    private List<object?> DescribeRecentlyCompleted()
        => _history.Reverse().Take(MaxListedRecentlyCompleted).Select(a => (object?)DescribeAttempt(a)).ToList();

    private static List<object?> Describe(IEnumerable<TestAttempt> attempts)
    {
        var list = attempts.OrderBy(a => a.Id).Select(a => (object?)DescribeAttempt(a)).ToList();
        if (list.Count > MaxListedAttempts)
        {
            int omitted = list.Count - MaxListedAttempts;
            list = list.Take(MaxListedAttempts).ToList();
            list.Add(Fields(("omitted", omitted)));
        }

        return list;
    }

    private static IReadOnlyList<KeyValuePair<string, object?>> DescribeAttempt(TestAttempt attempt)
        => Fields(
            ("attempt", attempt.Id),
            ("test", attempt.DisplayName),
            ("startSeq", attempt.StartSequence),
            ("endSeq", attempt.IsCompleted ? attempt.EndSequence : null));

    private static IReadOnlyList<KeyValuePair<string, object?>> Fields(params (string Name, object? Value)[] fields)
        => fields.Select(f => new KeyValuePair<string, object?>(f.Name, f.Value)).ToArray();

    private void Emit(string kind, long sequence, params (string Name, object? Value)[] fields)
    {
        _eventCounts[kind] = _eventCounts.TryGetValue(kind, out int count) ? count + 1 : 1;
        try
        {
            _sink.Write(new TestStateEvent(kind, sequence, _clock(), Fields(fields)));
        }
        catch (Exception)
        {
            // Diagnostics are best effort and must never fail a test.
        }
    }

    private static TestStateDiagnostics? CreateDefault()
    {
        if (!TestStateDiagnosticsOptions.IsEnabledInEnvironment)
        {
            return null;
        }

        string directory = Environment.GetEnvironmentVariable(TestStateDiagnosticsOptions.OutputDirectoryVariable) is { Length: > 0 } configured
            ? configured
            : Environment.GetEnvironmentVariable("HELIX_WORKITEM_UPLOAD_ROOT") is { Length: > 0 } helix
                ? helix
                : Path.Combine(AppContext.BaseDirectory, "TestResults");

        string assemblyName = System.Reflection.Assembly.GetEntryAssembly()?.GetName().Name ?? "unknown";
        int processId;
        using (var process = Process.GetCurrentProcess())
        {
            processId = process.Id;
        }

        string path = Path.Combine(directory, $"state-diagnostics-{assemblyName}-{processId.ToString(CultureInfo.InvariantCulture)}.jsonl");
        JsonLinesTestStateDiagnosticsSink sink;
        try
        {
            sink = new JsonLinesTestStateDiagnosticsSink(path);
        }
        catch (Exception exception) when (IsFileSystemException(exception))
        {
            try
            {
                Console.Error.WriteLine($"Test state diagnostics disabled: cannot initialize output at '{path}': {exception.Message}");
            }
            catch (Exception writeException) when (writeException is IOException or ObjectDisposedException)
            {
                // An unavailable error stream must not turn diagnostics setup into a test failure.
            }

            return null;
        }

        var engine = new TestStateDiagnostics(
            TestStateDiagnosticsOptions.FromEnvironment(),
            ProcessAmbientStateSource.Instance,
            sink);
        AppDomain.CurrentDomain.ProcessExit += (_, _) => engine.WriteSummary();
        return engine;
    }

    private static bool IsFileSystemException(Exception exception)
        => exception is IOException
            or UnauthorizedAccessException
            or System.Security.SecurityException
            or ArgumentException
            or NotSupportedException;

    private sealed class WriteRecord
    {
        public WriteRecord(string resource, string? key, long sequence, TestAttempt? writer, bool writerCompleted, bool flowSuppressed, TestAttempt[] concurrent)
        {
            Resource = resource;
            Key = key;
            Sequence = sequence;
            Writer = writer;
            WriterCompleted = writerCompleted;
            FlowSuppressed = flowSuppressed;
            Concurrent = concurrent;
        }

        public string Resource { get; }

        public string? Key { get; }

        public long Sequence { get; }

        public TestAttempt? Writer { get; }

        public bool WriterCompleted { get; }

        public bool FlowSuppressed { get; }

        public TestAttempt[] Concurrent { get; }

        public IReadOnlyList<KeyValuePair<string, object?>> Describe()
            => Fields(
                ("seq", Sequence),
                ("writer", Writer is null ? null : DescribeAttempt(Writer)),
                ("identityAvailable", Writer is not null),
                ("writerCompleted", WriterCompleted),
                ("flowSuppressed", FlowSuppressed),
                ("concurrentCount", Concurrent.Length));
    }
}
