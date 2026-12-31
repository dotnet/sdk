// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;
using System.Reflection;
using Microsoft.NET.TestFramework.Diagnostics;

namespace Microsoft.NET.Infrastructure.Tests;

/// <summary>
/// Validates the report-only test-state diagnostics. Every test drives its own engine over a fake ambient-state source,
/// so these tests never change the real process state and can run in parallel with other tests.
/// </summary>
[TestClass]
public class TestStateDiagnosticsTests
{
    private const string SecretValue = "do-not-report-this-value";

    [TestMethod]
    public void ChangeIsReportedWithTheOverlappingCohortNotTheTestThatEnds()
    {
        var (engine, source, sink, _) = Create();
        var (a, _) = BeginInOwnFlow(engine, "A");
        var (b, bFlow) = BeginInOwnFlow(engine, "B");

        RunInFlow(bFlow, () => engine.SetEnvironmentVariable("SDK_DIAG_VAR", SecretValue));
        engine.End(a, "Passed");

        var changed = sink.OfKind(TestStateEventKind.StateChanged).Should().ContainSingle().Subject;
        changed["boundaryTest"].Should().Be("A");
        AttemptIds(changed["cohort"]).Should().BeEquivalentTo([a.Id, b.Id]);
        changed["unknownWriterPossible"].Should().Be(true);

        var change = Items(changed["changes"]).Should().ContainSingle().Subject;
        Field(change, "key").Should().Be("SDK_DIAG_VAR");
        var write = Items(Field(change, "instrumentedWrites")).Should().ContainSingle().Subject;
        Field(Field(write, "writer"), "attempt").Should().Be(b.Id);

        sink.Events.Select(e => e.ToJson()).Should().NotContain(json => json.Contains(SecretValue));
        source.Environment["SDK_DIAG_VAR"].Should().Be(SecretValue);
    }

    [TestMethod]
    public void UninstrumentedChangeIsReportedWithTheCohortAndNoWriter()
    {
        var (engine, source, sink, _) = Create();
        var (a, _) = BeginInOwnFlow(engine, "A");
        var (b, _) = BeginInOwnFlow(engine, "B");

        source.CurrentDirectory = @"Q:\elsewhere";
        engine.End(b, "Passed");

        var changed = sink.OfKind(TestStateEventKind.StateChanged).Should().ContainSingle().Subject;
        AttemptIds(changed["cohort"]).Should().BeEquivalentTo([a.Id, b.Id]);
        var change = Items(changed["changes"]).Should().ContainSingle().Subject;
        Field(change, "resource").Should().Be(AmbientResource.CurrentDirectory);
        Items(Field(change, "instrumentedWrites")).Should().BeEmpty();
    }

    [TestMethod]
    public void TemporaryChangeRestoredBeforeTheNextBoundaryIsReportedAsTransient()
    {
        var (engine, source, sink, _) = Create();
        string original = source.CurrentDirectory;
        var (a, aFlow) = BeginInOwnFlow(engine, "A");
        var (b, _) = BeginInOwnFlow(engine, "B");

        RunInFlow(aFlow, () =>
        {
            engine.SetCurrentDirectory(@"Q:\temporary");
            engine.SetCurrentDirectory(original);
        });
        engine.End(a, "Passed");

        sink.OfKind(TestStateEventKind.StateChanged).Should().BeEmpty();
        var transient = sink.OfKind(TestStateEventKind.TransientWrite);
        transient.Should().HaveCount(2);
        foreach (var e in transient)
        {
            Field(Field(e["write"], "writer"), "attempt").Should().Be(a.Id);
            AttemptIds(e["exposedTo"]).Should().BeEquivalentTo([b.Id]);
        }
    }

    [TestMethod]
    public void QuiescentCheckpointReportsPersistentLeakWithTheBatch()
    {
        var (engine, _, sink, _) = Create(o => o.CheckpointEvery = 2);
        var (a, aFlow) = BeginInOwnFlow(engine, "A");
        RunInFlow(aFlow, () => engine.SetEnvironmentVariable("SDK_DIAG_LEAK", "1"));
        engine.End(a, "Passed");
        var (b, _) = BeginInOwnFlow(engine, "B");
        engine.End(b, "Passed");

        var (c, _) = BeginInOwnFlow(engine, "C");

        var leak = sink.OfKind(TestStateEventKind.PersistentLeak).Should().ContainSingle().Subject;
        AttemptIds(leak["batch"]).Should().BeEquivalentTo([a.Id, b.Id]);
        Field(Items(leak["changes"]).Should().ContainSingle().Subject, "key").Should().Be("SDK_DIAG_LEAK");

        engine.End(c, "Passed");
        var (d, _) = BeginInOwnFlow(engine, "D");
        engine.End(d, "Passed");
        BeginInOwnFlow(engine, "E");

        sink.OfKind(TestStateEventKind.CheckpointClean).Should().ContainSingle()
            .Which["batchSize"].Should().Be(2);
    }

    [TestMethod]
    public void CheckpointThatCannotDrainReportsNotQuiescentAndKeepsTheBatch()
    {
        var (engine, _, sink, _) = Create(o =>
        {
            o.CheckpointEvery = 1;
            o.CheckpointTimeout = TimeSpan.FromMilliseconds(50);
        });
        var (a, _) = BeginInOwnFlow(engine, "A");

        var (b, _) = BeginInOwnFlow(engine, "B");

        var notQuiescent = sink.OfKind(TestStateEventKind.CheckpointNotQuiescent).Should().ContainSingle().Subject;
        AttemptIds(notQuiescent["stillRunning"]).Should().BeEquivalentTo([a.Id]);
        sink.OfKind(TestStateEventKind.PersistentLeak).Should().BeEmpty();
        sink.OfKind(TestStateEventKind.CheckpointClean).Should().BeEmpty();

        var (c, _) = BeginInOwnFlow(engine, "C");
        sink.OfKind(TestStateEventKind.CheckpointNotQuiescent).Should().ContainSingle();

        engine.End(a, "Passed");
        engine.End(b, "Passed");
        engine.End(c, "Passed");
        BeginInOwnFlow(engine, "D");
        sink.OfKind(TestStateEventKind.CheckpointClean).Should().ContainSingle()
            .Which["batchSize"].Should().Be(3);
    }

    [TestMethod]
    public void DisabledCheckpointsDoNotRetainCompletedAttempts()
    {
        var (engine, _, _, _) = Create(o => o.HistoryCapacity = 1);
        var (a, _) = BeginInOwnFlow(engine, "A");
        engine.End(a, "Passed");
        var (b, _) = BeginInOwnFlow(engine, "B");
        engine.End(b, "Passed");

        var checkpointBatch = (ICollection<TestAttempt>)typeof(TestStateDiagnostics)
            .GetField("_checkpointBatch", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(engine)!;
        checkpointBatch.Should().BeEmpty();
    }

    [TestMethod]
    public void WriteFromWorkThatOutlivedItsTestIsReportedAsLate()
    {
        var (engine, _, sink, _) = Create();
        var (a, aFlow) = BeginInOwnFlow(engine, "A");
        var (b, _) = BeginInOwnFlow(engine, "B");
        engine.End(a, "Timeout");

        RunInFlow(aFlow, () => engine.SetEnvironmentVariable("SDK_DIAG_LATE", "1"));

        var late = sink.OfKind(TestStateEventKind.LateWrite).Should().ContainSingle().Subject;
        var write = late["write"];
        Field(Field(write, "writer"), "attempt").Should().Be(a.Id);
        Field(write, "writerCompleted").Should().Be(true);
        AttemptIds(late["running"]).Should().BeEquivalentTo([b.Id]);
    }

    [TestMethod]
    public void WriteFromSuppressedFlowHasNoIdentityAndKeepsTheWholeCohort()
    {
        var (engine, _, sink, _) = Create();
        var (a, aFlow) = BeginInOwnFlow(engine, "A");
        var (b, _) = BeginInOwnFlow(engine, "B");

        RunInFlow(aFlow, () =>
        {
            // A dedicated thread started under SuppressFlow cannot be inlined and inherits no AsyncLocal values.
            Thread worker;
            using (ExecutionContext.SuppressFlow())
            {
                worker = new Thread(() => engine.SetEnvironmentVariable("SDK_DIAG_SUPPRESSED", "1"));
                worker.Start();
            }

            worker.Join();
        });
        engine.End(a, "Passed");

        var changed = sink.OfKind(TestStateEventKind.StateChanged).Should().ContainSingle().Subject;
        AttemptIds(changed["cohort"]).Should().BeEquivalentTo([a.Id, b.Id]);
        var write = Items(Field(Items(changed["changes"]).Single(), "instrumentedWrites")).Should().ContainSingle().Subject;
        Field(write, "identityAvailable").Should().Be(false);
        Field(write, "writer").Should().BeNull();
    }

    [TestMethod]
    public void WriteWhileFlowIsSuppressedOnTheWritingThreadIsFlagged()
    {
        var (engine, _, sink, _) = Create();
        var (a, aFlow) = BeginInOwnFlow(engine, "A");

        RunInFlow(aFlow, () =>
        {
            using (ExecutionContext.SuppressFlow())
            {
                engine.SetEnvironmentVariable("SDK_DIAG_SUPPRESSED", "1");
            }
        });
        engine.End(a, "Passed");

        var write = Items(Field(Items(sink.OfKind(TestStateEventKind.StateChanged).Single()["changes"]).Single(), "instrumentedWrites")).Single();
        Field(write, "flowSuppressed").Should().Be(true);
        Field(Field(write, "writer"), "attempt").Should().Be(a.Id);
    }

    [TestMethod]
    public void CancelledTestThatEndsWithinGraceIsNotReportedAsUnresponsive()
    {
        var (engine, _, sink, clock) = Create(o => o.CancellationGrace = TimeSpan.FromSeconds(5));
        using var cancellation = new CancellationTokenSource();
        var (a, _) = BeginCancellableInOwnFlow(engine, "A", cancellation.Token);

        clock.Now = 1_000;
        cancellation.Cancel();
        clock.Now = 3_000;
        engine.PollWatchdog();
        engine.End(a, "Timeout");
        clock.Now = 60_000;
        engine.PollWatchdog();

        sink.OfKind(TestStateEventKind.TestEnded).Should().ContainSingle()
            .Which["cancellationRequested"].Should().Be(true);
        sink.OfKind(TestStateEventKind.UnresponsiveAfterCancellation).Should().BeEmpty();
    }

    [TestMethod]
    public void WatchdogReportsDeadlineAndUnresponsiveWorkerOnceWithConcurrentTests()
    {
        var (engine, _, sink, clock) = Create(o =>
        {
            o.Deadline = TimeSpan.FromSeconds(10);
            o.CancellationGrace = TimeSpan.FromSeconds(5);
        });
        using var cancellation = new CancellationTokenSource();
        var (a, _) = BeginCancellableInOwnFlow(engine, "A", cancellation.Token);
        clock.Now = 5_000;
        var (b, _) = BeginInOwnFlow(engine, "B");

        clock.Now = 11_000;
        engine.PollWatchdog();
        var deadline = sink.OfKind(TestStateEventKind.DeadlineExceeded).Should().ContainSingle().Subject;
        deadline["attempt"].Should().Be(a.Id);
        AttemptIds(deadline["concurrent"]).Should().BeEquivalentTo([b.Id]);

        cancellation.Cancel();
        clock.Now = 17_000;
        engine.PollWatchdog();
        engine.PollWatchdog();

        var unresponsive = sink.OfKind(TestStateEventKind.UnresponsiveAfterCancellation).Should().ContainSingle().Subject;
        unresponsive["attempt"].Should().Be(a.Id);
        unresponsive["sinceCancellationMs"].Should().Be(6_000L);
        sink.OfKind(TestStateEventKind.DeadlineExceeded).Select(e => e["attempt"]).Should().BeEquivalentTo(new object[] { a.Id, b.Id });

        engine.WriteSummary();
        engine.WriteSummary();
        AttemptIds(sink.OfKind(TestStateEventKind.SessionSummary).Should().ContainSingle().Subject["stillRunning"])
            .Should().BeEquivalentTo([a.Id, b.Id]);
    }

    [TestMethod]
    [ResourceLock(WellKnownResources.EnvironmentVariables)]
    public void UnwritableOutputDirectoryDisablesDefaultDiagnostics()
    {
        string root = Path.Combine(AppContext.BaseDirectory, "state-diagnostics-" + Guid.NewGuid().ToString("N"));
        string parentFile = Path.Combine(root, "not-a-directory");
        string? previousEnabled = Environment.GetEnvironmentVariable(TestStateDiagnosticsOptions.EnableVariable);
        string? previousDirectory = Environment.GetEnvironmentVariable(TestStateDiagnosticsOptions.OutputDirectoryVariable);
        try
        {
            Directory.CreateDirectory(root);
            File.WriteAllText(parentFile, string.Empty);
            Environment.SetEnvironmentVariable(TestStateDiagnosticsOptions.EnableVariable, "1");
            Environment.SetEnvironmentVariable(TestStateDiagnosticsOptions.OutputDirectoryVariable, parentFile);

            MethodInfo createDefault = typeof(TestStateDiagnostics).GetMethod("CreateDefault", BindingFlags.NonPublic | BindingFlags.Static)!;
            createDefault.Invoke(null, null).Should().BeNull();
        }
        finally
        {
            Environment.SetEnvironmentVariable(TestStateDiagnosticsOptions.EnableVariable, previousEnabled);
            Environment.SetEnvironmentVariable(TestStateDiagnosticsOptions.OutputDirectoryVariable, previousDirectory);
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [TestMethod]
    [ResourceLock(WellKnownResources.CurrentDirectory)]
    public void RelativeOutputPathIsResolvedBeforeTheCurrentDirectoryChanges()
    {
        string originalDirectory = Environment.CurrentDirectory;
        string root = Path.Combine(AppContext.BaseDirectory, "state-diagnostics-" + Guid.NewGuid().ToString("N"));
        string initialDirectory = Path.Combine(root, "initial");
        string changedDirectory = Path.Combine(root, "changed");
        try
        {
            Directory.CreateDirectory(initialDirectory);
            Directory.CreateDirectory(changedDirectory);
            Environment.CurrentDirectory = initialDirectory;
            const string relativePath = "diagnostics/events.jsonl";
            var sink = new JsonLinesTestStateDiagnosticsSink(relativePath);
            string expectedPath = Path.GetFullPath(relativePath);

            Environment.CurrentDirectory = changedDirectory;
            sink.Write(new TestStateEvent("test", 1, 0, []));

            sink.Path.Should().Be(expectedPath);
            File.ReadAllBytes(expectedPath)[0].Should().Be((byte)'{', "JSONL must start without a UTF-8 byte order mark");
            File.Exists(Path.Combine(changedDirectory, relativePath)).Should().BeFalse();
        }
        finally
        {
            Environment.CurrentDirectory = originalDirectory;
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [TestMethod]
    public void HelpersAndChildProcessCancellationFollowTheEngineOfTheCurrentFlow()
    {
        var (engine, source, _, _) = Create();
        using var cancellation = new CancellationTokenSource();
        string name = "SDK_DIAG_FACADE_" + Guid.NewGuid().ToString("N");

        CancellationToken outerToken = TestStateDiagnostics.CurrentTestCancellationToken;
        outerToken.Should().NotBe(cancellation.Token);
        RunInIsolatedFlow(() =>
        {
            TestStateDiagnostics.UseInCurrentFlow(engine);
            engine.Begin("A", fullName: null, cancellation.Token);

            TestStateDiagnostics.CurrentTestCancellationToken.Should().Be(cancellation.Token);
            TestAmbientState.SetEnvironmentVariable(name, "1");
        });

        source.Environment.Should().ContainKey(name);
        Environment.GetEnvironmentVariable(name).Should().BeNull();
        TestStateDiagnostics.CurrentTestCancellationToken.Should().Be(outerToken);
    }

    private static (TestStateDiagnostics Engine, FakeAmbientStateSource Source, InMemoryTestStateDiagnosticsSink Sink, ManualClock Clock) Create(
        Action<TestStateDiagnosticsOptions>? configure = null)
    {
        var options = new TestStateDiagnosticsOptions { StartWatchdogThread = false };
        configure?.Invoke(options);
        var source = new FakeAmbientStateSource();
        var sink = new InMemoryTestStateDiagnosticsSink();
        var clock = new ManualClock();
        return (new TestStateDiagnostics(options, source, sink, () => clock.Now), source, sink, clock);
    }

    /// <summary>Starts an attempt in a separate flow, as MSTest does for each test, and returns that flow.</summary>
    private static (TestAttempt Attempt, ExecutionContext Flow) BeginInOwnFlow(TestStateDiagnostics engine, string name)
        => BeginCancellableInOwnFlow(engine, name, CancellationToken.None);

    /// <summary>Like <see cref="BeginInOwnFlow"/>, with the simulated test's cancellation token rather than this test's.</summary>
    private static (TestAttempt Attempt, ExecutionContext Flow) BeginCancellableInOwnFlow(
        TestStateDiagnostics engine, string name, CancellationToken cancellationToken)
    {
        TestAttempt? attempt = null;
        ExecutionContext? flow = null;
        RunInIsolatedFlow(() =>
        {
            attempt = engine.Begin(name, "Tests." + name, cancellationToken);
            flow = ExecutionContext.Capture();
        });
        return (attempt!, flow!);
    }

    private static void RunInFlow(ExecutionContext flow, Action action)
        => ExecutionContext.Run(flow.CreateCopy(), _ => action(), null);

    private static void RunInIsolatedFlow(Action action)
        => ExecutionContext.Run(ExecutionContext.Capture()!, _ => action(), null);

    private static IReadOnlyList<object?> Items(object? value) => ((IEnumerable<object?>)value!).ToList();

    private static object? Field(object? fields, string name)
        => ((IEnumerable<KeyValuePair<string, object?>>)fields!).Single(p => p.Key == name).Value;

    private static IEnumerable<long> AttemptIds(object? attempts)
        => Items(attempts).Select(a => (long)Field(a, "attempt")!);

    private sealed class ManualClock
    {
        private long _now;

        public long Now
        {
            get => Volatile.Read(ref _now);
            set => Volatile.Write(ref _now, value);
        }
    }

    private sealed class FakeAmbientStateSource : IAmbientStateSource
    {
        private readonly object _lock = new();

        public Dictionary<string, string> Environment { get; } = new(AmbientStateSnapshot.EnvironmentKeyComparer) { ["PATH"] = "fake" };

        public string CurrentDirectory { get; set; } = @"Q:\original";

        public string DefaultThreadCurrentCulture { get; set; } = "<null>";

        public AmbientStateSnapshot Capture()
        {
            lock (_lock)
            {
                return new AmbientStateSnapshot(
                    CurrentDirectory,
                    new Dictionary<string, string>(Environment, AmbientStateSnapshot.EnvironmentKeyComparer),
                    DefaultThreadCurrentCulture,
                    "<null>",
                    "out",
                    "error",
                    "in");
            }
        }

        public void SetEnvironmentVariable(string name, string? value)
        {
            lock (_lock)
            {
                if (value is null)
                {
                    Environment.Remove(name);
                }
                else
                {
                    Environment[name] = value;
                }
            }
        }

        public void SetCurrentDirectory(string path)
        {
            lock (_lock)
            {
                CurrentDirectory = path;
            }
        }

        public void SetDefaultThreadCurrentCulture(CultureInfo? culture)
        {
            lock (_lock)
            {
                DefaultThreadCurrentCulture = culture is null ? "<null>" : culture.Name;
            }
        }
    }
}
