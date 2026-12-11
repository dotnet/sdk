// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text;
using System.Text.RegularExpressions;
using Microsoft.DotNet.Cli.Commands.Run;
using Microsoft.DotNet.Cli.Commands.Test;
using Microsoft.DotNet.Cli.Commands.Test.IPC;
using Microsoft.DotNet.Cli.Commands.Test.IPC.Models;
using Microsoft.DotNet.Cli.Commands.Test.IPC.Serializers;
using Microsoft.DotNet.Cli.Commands.Test.Terminal;
using Microsoft.Testing.Platform.OutputDevice.Terminal;
using Moq;
using TestExitCode = Microsoft.DotNet.Cli.Commands.Test.ExitCode;

namespace dotnet.Tests.CommandTests.Test;

[TestClass]
public partial class TestProgressTests : IDisposable
{
    private readonly List<IDisposable> _disposables = [];

    public TestContext TestContext { get; set; } = null!;

    public void Dispose()
    {
        foreach (IDisposable disposable in _disposables)
        {
            disposable.Dispose();
        }
    }

    // ---- Wire contract ----

    [TestMethod]
    public void Serializer_RoundTripsEveryField()
    {
        var serializer = new TestProgressSnapshotSerializer();
        var original = new TestProgressSnapshot("exec", "inst", "session", CompletedUnits: 2, TotalUnits: 8_000_000_000, IsPlanSealed: true);

        TestProgressSnapshot deserialized = RoundTrip(serializer, original);

        deserialized.Should().Be(original);
    }

    [TestMethod]
    public void Serializer_KeepsMissingFieldsMissingInsteadOfDefaultingThemToZero()
    {
        var serializer = new TestProgressSnapshotSerializer();

        TestProgressSnapshot deserialized = RoundTrip(
            serializer, new TestProgressSnapshot("exec", "inst", SessionUid: null, CompletedUnits: null, TotalUnits: 5, IsPlanSealed: null));

        deserialized.Should().Be(new TestProgressSnapshot("exec", "inst", null, null, 5, null));
    }

    [TestMethod]
    public void Serializer_UsesIdTwentyBecauseNineteenBelongsToTheHostControllerPipe()
    {
        // Serializer 19 is TestHostControllerProgressRequestSerializer in Microsoft.Testing.Platform. It only exists on the
        // private test host controller pipe and is intentionally not registered here, so the id must stay 20.
        new TestProgressSnapshotSerializer().Id.Should().Be(20);
        TestProgressSnapshotFieldsId.MessagesSerializerId.Should().Be(20);
        HandshakeMessagePropertyNames.TestProgressSupported.Should().Be(25);
    }

    [TestMethod]
    public void Serializer_FieldIdsMatchTheNegotiatedContract()
    {
        TestProgressSnapshotFieldsId.ExecutionId.Should().Be(1);
        TestProgressSnapshotFieldsId.InstanceId.Should().Be(2);
        TestProgressSnapshotFieldsId.SessionUid.Should().Be(3);
        TestProgressSnapshotFieldsId.CompletedUnits.Should().Be(4);
        TestProgressSnapshotFieldsId.TotalUnits.Should().Be(5);
        TestProgressSnapshotFieldsId.IsPlanSealed.Should().Be(6);
    }

    [TestMethod]
    public void Serializer_DecodesTheNegotiatedBytesAndSkipsUnknownFields()
    {
        // Execution id 1, instance id 2, session 3, completed 4 (8 bytes), total 5 (8 bytes), sealed 6 (1 byte), plus a future field.
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write((ushort)7);
            WriteString(writer, 1, "exec");
            WriteString(writer, 2, "inst");
            WriteString(writer, 3, "session");
            writer.Write((ushort)4);
            writer.Write(sizeof(long));
            writer.Write(2L);
            writer.Write((ushort)5);
            writer.Write(sizeof(long));
            writer.Write(8_000_000_000L);
            writer.Write((ushort)6);
            writer.Write(sizeof(bool));
            writer.Write(true);
            writer.Write((ushort)100);
            writer.Write(sizeof(int));
            writer.Write(42);
        }

        stream.Position = 0;
        var actual = (TestProgressSnapshot)new TestProgressSnapshotSerializer().Deserialize(stream);

        actual.Should().Be(new TestProgressSnapshot("exec", "inst", "session", 2, 8_000_000_000, true));

        static void WriteString(BinaryWriter writer, ushort id, string value)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(value);
            writer.Write(id);
            writer.Write(bytes.Length);
            writer.Write(bytes);
        }
    }

    [TestMethod]
    public void Serializer_RejectsATruncatedNumericField()
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write((ushort)1);
            writer.Write(TestProgressSnapshotFieldsId.CompletedUnits);
            writer.Write(sizeof(int));
            writer.Write(184);
        }

        stream.Position = 0;
        Action deserialize = () => new TestProgressSnapshotSerializer().Deserialize(stream);

        deserialize.Should().Throw<EndOfStreamException>();
    }

    [TestMethod]
    public async Task RegisteredSerializer_DeliversTheSnapshotOverARealNamedPipe()
    {
        CancellationToken cancellationToken = TestContext.CancellationToken;
        string pipeName = NamedPipeServer.GetPipeName(Guid.NewGuid().ToString("N"));
        var received = new TaskCompletionSource<IRequest>(TaskCreationOptions.RunContinuationsAsynchronously);
        var server = new NamedPipeServer(
            pipeName,
            (_, request) =>
            {
                received.TrySetResult(request);
                return Task.FromResult<IResponse>(VoidResponse.CachedInstance);
            },
            System.IO.Pipes.NamedPipeServerStream.MaxAllowedServerInstances,
            cancellationToken,
            skipUnknownMessages: false);
        var client = new NamedPipeClient(pipeName);
        try
        {
            server.RegisterAllSerializers();
            client.RegisterSerializer(new VoidResponseSerializer(), typeof(VoidResponse));
            client.RegisterSerializer(new TestProgressSnapshotSerializer(), typeof(TestProgressSnapshot));
            Task connection = server.WaitConnectionAsync(cancellationToken);
            await client.ConnectAsync(cancellationToken);
            await connection;

            var snapshot = new TestProgressSnapshot("exec", "inst", "session", 1, 2, true);
            await client.RequestReplyAsync<TestProgressSnapshot, VoidResponse>(snapshot, cancellationToken);

            (await received.Task.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken)).Should().Be(snapshot);
        }
        finally
        {
            client.Dispose();
            server.Dispose();
        }
    }

    // ---- Tracker ----

    [TestMethod]
    public void RunWidePercent_SumsRawCountsInsteadOfAveragingModulePercentages()
    {
        var percents = new List<int?>();
        var tracker = new TestProgressTracker(2, percents.Add);
        TestProgressModule first = Start(tracker);
        TestProgressModule second = Start(tracker);

        Snapshot(tracker, first, 1, 2).Should().Be(TestProgressSnapshotResult.Accepted);
        tracker.RunWidePercent.Should().BeNull("the second module has not reported its plan yet");
        Snapshot(tracker, second, 90, 100).Should().Be(TestProgressSnapshotResult.Accepted);

        // floor(100 * 91 / 102) = 89, not the 70 that averaging 50% and 90% would give.
        tracker.RunWidePercent.Should().Be(89);
        percents.Should().Equal(89);
    }

    [TestMethod]
    public void RunWidePercent_StaysIndeterminateUntilEveryModuleOfTheCommandWasLaunched()
    {
        var tracker = new TestProgressTracker(2);
        TestProgressModule first = Start(tracker);
        Snapshot(tracker, first, 0, 4);

        tracker.RunWidePercent.Should().BeNull("a module that has not started is unknown work, not zero work");

        Snapshot(tracker, Start(tracker), 4, 4);
        tracker.RunWidePercent.Should().Be(50);
    }

    [TestMethod]
    public void RunWidePercent_RequiresSealedPlansAndNeverTreatsAMissingSnapshotAsZero()
    {
        var tracker = new TestProgressTracker(2);
        TestProgressModule reporting = Start(tracker);
        TestProgressModule legacy = Start(tracker);

        Snapshot(tracker, reporting, 2, 4, isPlanSealed: false);
        tracker.RunWidePercent.Should().BeNull();
        Snapshot(tracker, reporting, 2, 4);
        tracker.RunWidePercent.Should().BeNull("the other module never reported, even if it exited cleanly with exit code 0");

        Snapshot(tracker, legacy, 0, 0);
        tracker.RunWidePercent.Should().Be(50, "an explicit sealed empty plan is known work of zero");
    }

    [TestMethod]
    public void RunWidePercent_IsCappedBelowOneHundredAndNeverDecreases()
    {
        var percents = new List<int?>();
        var tracker = new TestProgressTracker(1, percents.Add);
        TestProgressModule module = Start(tracker);

        Snapshot(tracker, module, 0, 3);
        Snapshot(tracker, module, 1, 3);
        Snapshot(tracker, module, 1, 3).Should().Be(TestProgressSnapshotResult.Unchanged);
        Snapshot(tracker, module, 3, 3);

        percents.Should().Equal(0, 33, 99);
    }

    [TestMethod]
    public void RunWidePercent_IsNeverDeterminateForAnAllEmptyRun()
    {
        var tracker = new TestProgressTracker(2);
        Snapshot(tracker, Start(tracker), 0, 0).Should().Be(TestProgressSnapshotResult.Accepted);
        Snapshot(tracker, Start(tracker, instance: "i2", session: "s2"), 0, 0, instance: "i2", session: "s2").Should().Be(TestProgressSnapshotResult.Accepted);

        tracker.RunWidePercent.Should().BeNull();
    }

    [TestMethod]
    public void Snapshots_CannotShrinkAnUnsealedTotal()
    {
        var tracker = new TestProgressTracker(1);
        TestProgressModule module = Start(tracker);
        Snapshot(tracker, module, 1, 6, isPlanSealed: false).Should().Be(TestProgressSnapshotResult.Accepted);

        Snapshot(tracker, module, 1, 4, isPlanSealed: false).Should().Be(TestProgressSnapshotResult.Regression);
        Snapshot(tracker, module, 1, 8, isPlanSealed: false).Should().Be(TestProgressSnapshotResult.Accepted);
    }

    [TestMethod]
    public void RunWidePercent_IsNeverDeterminateWhenRetryMayRun()
    {
        var tracker = new TestProgressTracker(1);
        TestProgressModule module = tracker.RegisterModule(retryMayRun: true);
        tracker.OnTestHostHandshake(module, "i1", 1);
        tracker.OnSessionStarted(module, "s1");

        Snapshot(tracker, module, 1, 2).Should().Be(TestProgressSnapshotResult.Accepted);

        tracker.RunWidePercent.Should().BeNull();
    }

    [TestMethod]
    public void Orchestrator_RemovesTheModuleFromTheRunWidePercentButRetryKeepsPerAttemptProgress()
    {
        var percents = new List<int?>();
        var tracker = new TestProgressTracker(1, percents.Add);
        TestProgressModule module = tracker.RegisterModule(retryMayRun: false);
        tracker.OnOrchestratorHandshake(module, sequentialAttempts: true);
        tracker.OnTestHostHandshake(module, "attempt-1", 1);
        tracker.OnSessionStarted(module, "s1");

        tracker.OnSnapshot(module, "attempt-1", "s1", 1, 4, true, out TestProgressUnits? first).Should().Be(TestProgressSnapshotResult.Accepted);
        first.Should().Be(new TestProgressUnits(1, 4, true));
        tracker.RunWidePercent.Should().BeNull("the SDK cannot know how many attempts or instances follow");

        // The next attempt resets the visible module progress; the previous attempt can no longer report.
        tracker.OnTestHostHandshake(module, "attempt-2", 2).Should().BeTrue();
        tracker.GetUnits(module).Should().BeNull();
        tracker.OnSnapshot(module, "attempt-1", "s1", 4, 4, true, out _).Should().Be(TestProgressSnapshotResult.UnknownInstance);
        tracker.OnSessionStarted(module, "s2");
        tracker.OnSnapshot(module, "attempt-2", "s2", 0, 1, true, out TestProgressUnits? second).Should().Be(TestProgressSnapshotResult.Accepted);
        second.Should().Be(new TestProgressUnits(0, 1, true));
        percents.Should().BeEmpty();
    }

    [TestMethod]
    public void UnknownOrchestrator_StopsAttributingProgressToTheModule()
    {
        var tracker = new TestProgressTracker(1);
        TestProgressModule module = tracker.RegisterModule(retryMayRun: false);
        tracker.OnOrchestratorHandshake(module, sequentialAttempts: false);
        tracker.OnTestHostHandshake(module, "i1", 1);
        tracker.OnSessionStarted(module, "s1");

        Snapshot(tracker, module, 1, 2).Should().Be(TestProgressSnapshotResult.ModuleNotReporting);
        tracker.RunWidePercent.Should().BeNull();
    }

    [TestMethod]
    public void RunWidePercent_IsLostForeverWhenASecondHostAppearsWithoutAnOrchestrator()
    {
        var percents = new List<int?>();
        var tracker = new TestProgressTracker(1, percents.Add);
        TestProgressModule module = Start(tracker);
        Snapshot(tracker, module, 1, 2);
        tracker.RunWidePercent.Should().Be(50);

        tracker.OnTestHostHandshake(module, "late-shard", 1).Should().BeTrue();

        tracker.RunWidePercent.Should().BeNull();
        percents.Should().Equal(50, null);
        Snapshot(tracker, module, 2, 2, instance: "late-shard").Should().Be(TestProgressSnapshotResult.ModuleNotReporting);
        tracker.RunWidePercent.Should().BeNull();
    }

    [TestMethod]
    public void RunWidePercent_IsLostWhenALaterAttemptStartsAndNeverResumes()
    {
        var percents = new List<int?>();
        var tracker = new TestProgressTracker(1, percents.Add);
        TestProgressModule module = Start(tracker);
        Snapshot(tracker, module, 1, 4);

        tracker.OnTestHostHandshake(module, "i1", attemptNumber: 2);
        tracker.OnSessionStarted(module, "s9");
        Snapshot(tracker, module, 4, 4);

        percents.Should().Equal(25, null);
        tracker.RunWidePercent.Should().BeNull();
    }

    [TestMethod]
    public void RunWidePercent_IsLostWhenMoreModulesRegisterThanTheCommandSelected()
    {
        var tracker = new TestProgressTracker(1);
        Snapshot(tracker, Start(tracker), 1, 2);
        tracker.RunWidePercent.Should().Be(50);

        tracker.RegisterModule(retryMayRun: false);

        tracker.RunWidePercent.Should().BeNull();
    }

    [TestMethod]
    public void Snapshots_AreIgnoredWithoutChangingProgressWhenTheyAreStaleOrInconsistent()
    {
        var tracker = new TestProgressTracker(1);
        TestProgressModule module = tracker.RegisterModule(retryMayRun: false);
        tracker.OnTestHostHandshake(module, "i1", 1);

        Snapshot(tracker, module, 0, 2).Should().Be(TestProgressSnapshotResult.SessionNotActive, "the session has not started");
        tracker.OnSessionStarted(module, "s1");
        Snapshot(tracker, module, 0, 2, instance: "other").Should().Be(TestProgressSnapshotResult.UnknownInstance);
        Snapshot(tracker, module, 3, 2).Should().Be(TestProgressSnapshotResult.InvalidValues);
        Snapshot(tracker, module, -1, 2).Should().Be(TestProgressSnapshotResult.InvalidValues);
        Snapshot(tracker, module, 1, 4).Should().Be(TestProgressSnapshotResult.Accepted);
        tracker.OnSessionStarted(module, "s2");
        Snapshot(tracker, module, 1, 4, session: "s2").Should().Be(TestProgressSnapshotResult.SessionMismatch);
        Snapshot(tracker, module, 0, 4).Should().Be(TestProgressSnapshotResult.Regression);
        Snapshot(tracker, module, 2, 5).Should().Be(TestProgressSnapshotResult.ConflictingPlan);
        Snapshot(tracker, module, 2, 4, isPlanSealed: false).Should().Be(TestProgressSnapshotResult.ConflictingPlan);
        tracker.OnSessionEnded(module, "s1");
        Snapshot(tracker, module, 4, 4).Should().Be(TestProgressSnapshotResult.SessionNotActive, "the final snapshot must be flushed before the session ends");

        tracker.GetUnits(module).Should().Be(new TestProgressUnits(1, 4, true));
        tracker.RunWidePercent.Should().Be(25);
    }

    [TestMethod]
    public void RunWidePercent_DoesNotOverflowOnHugeUntrustedCounts()
    {
        var tracker = new TestProgressTracker(2);
        Snapshot(tracker, Start(tracker), 1, long.MaxValue);
        Snapshot(tracker, Start(tracker), 1, long.MaxValue);

        tracker.RunWidePercent.Should().BeNull();
    }

    [TestMethod]
    public void Freeze_StopsRunWidePublicationSoCancellationNeverAdvancesProgress()
    {
        var percents = new List<int?>();
        var tracker = new TestProgressTracker(1, percents.Add);
        TestProgressModule module = Start(tracker);
        Snapshot(tracker, module, 1, 4);

        tracker.Freeze();
        Snapshot(tracker, module, 4, 4);

        percents.Should().Equal(25);
        tracker.RunWidePercent.Should().Be(25);
    }

    // ---- Handler ----

    [TestMethod]
    public void Handler_AdvertisesProgressOnlyToATestHostOfARunThatShowsIt()
    {
        var tracker = new TestProgressTracker(1);
        (TestApplicationHandler handler, _) = CreateHandler(tracker);

        handler.ShouldAdvertiseTestProgress(Handshake()).Should().BeTrue();
        handler.ShouldAdvertiseTestProgress(Handshake(executionMode: null)).Should().BeTrue("older hosts omit the execution mode");
        handler.ShouldAdvertiseTestProgress(Handshake(hostType: "TestHostController")).Should().BeFalse();
        handler.ShouldAdvertiseTestProgress(Handshake(hostType: "TestHostOrchestrator")).Should().BeFalse();
        handler.ShouldAdvertiseTestProgress(Handshake(executionMode: HandshakeMessageExecutionModes.Discover)).Should().BeFalse();

        (TestApplicationHandler withoutTracker, _) = CreateHandler(tracker: null);
        withoutTracker.ShouldAdvertiseTestProgress(Handshake()).Should().BeFalse();

        foreach ((bool isHelp, bool isDiscovery, bool collectTestMap, bool affectedTests) in new[]
        {
            (true, false, false, false), (false, true, false, false), (false, false, true, false), (false, false, false, true),
        })
        {
            (TestApplicationHandler notRun, _) = CreateHandler(new TestProgressTracker(1), isHelp, isDiscovery, collectTestMap, affectedTests);
            notRun.ShouldAdvertiseTestProgress(Handshake()).Should().BeFalse();
        }
    }

    [TestMethod]
    public void Handler_ShowsAcceptedSnapshotsAndAggregatesTheRunWidePercent()
    {
        var percents = new List<int?>();
        var tracker = new TestProgressTracker(1, percents.Add);
        (TestApplicationHandler handler, TerminalTestReporter reporter) = CreateHandler(tracker);
        StartHost(handler);

        handler.OnTestProgressReceived(new TestProgressSnapshot("exec-1", "inst-1", "session", 0, 4, true));
        reporter.GetModuleProgress("exec-1").Should().Be(new TestProgressUnits(0, 4, true));
        handler.OnTestProgressReceived(new TestProgressSnapshot("exec-1", "inst-1", "session", 3, 4, true));

        reporter.GetModuleProgress("exec-1").Should().Be(new TestProgressUnits(3, 4, true));
        percents.Should().Equal(0, 75);
    }

    [TestMethod]
    public void Handler_KeepsUnitsSeparateFromResults()
    {
        var tracker = new TestProgressTracker(1);
        (TestApplicationHandler handler, TerminalTestReporter reporter) = CreateHandler(tracker);
        StartHost(handler);

        handler.OnTestResultMessages_EightFoldedRowsOfTwoTests();
        handler.OnTestProgressReceived(new TestProgressSnapshot("exec-1", "inst-1", "session", 2, 2, true));

        reporter.TotalTests.Should().Be(8);
        reporter.GetModuleProgress("exec-1").Should().Be(new TestProgressUnits(2, 2, true));
        tracker.RunWidePercent.Should().Be(99);
    }

    [TestMethod]
    public void Handler_IgnoresInvalidSnapshotsWithoutThrowingBecauseTheRequestLoopFailsFastOnExceptions()
    {
        var tracker = new TestProgressTracker(1);
        (TestApplicationHandler handler, TerminalTestReporter reporter) = CreateHandler(tracker);

        // Before any handshake and before the session started.
        handler.OnTestProgressReceived(new TestProgressSnapshot("exec-1", "inst-1", "session", 1, 2, true));
        handler.OnHandshakeReceived(Handshake(), gotSupportedVersion: true).Should().BeTrue();
        handler.OnTestProgressReceived(new TestProgressSnapshot("exec-1", "inst-1", "session", 1, 2, true));
        handler.OnSessionEventReceived(new TestSessionEvent(SessionEventTypes.TestSessionStart, "session", "exec-1"), "inst-1");

        TestProgressSnapshot[] bad =
        [
            new(null, null, null, null, null, null),
            new("other-exec", "inst-1", "session", 1, 2, true),
            new("exec-1", null, "session", 1, 2, true),
            new("exec-1", "inst-1", null, 1, 2, true),
            new("exec-1", "inst-1", "session", null, 2, true),
            new("exec-1", "inst-1", "session", 1, null, true),
            new("exec-1", "inst-1", "session", 1, 2, null),
            new("exec-1", "inst-1", "session", 5, 2, true),
            new("exec-1", "inst-1", "other-session", 1, 2, true),
            new("exec-1", "unknown-instance", "session", 1, 2, true),
        ];
        foreach (TestProgressSnapshot snapshot in bad)
        {
            handler.OnTestProgressReceived(snapshot);
        }

        reporter.GetModuleProgress("exec-1").Should().BeNull("nothing valid was received, and missing is never zero");
        tracker.RunWidePercent.Should().BeNull();
    }

    [TestMethod]
    public void Handler_NeverThrowsEvenWhenTheProgressConsumerFailsBecauseTheRequestLoopFailsFastOnExceptions()
    {
        var tracker = new TestProgressTracker(1, _ => throw new InvalidOperationException("consumer failure"));
        (TestApplicationHandler handler, _) = CreateHandler(tracker);
        StartHost(handler);

        Action receive = () => handler.OnTestProgressReceived(new TestProgressSnapshot("exec-1", "inst-1", "session", 1, 2, true));

        receive.Should().NotThrow();
    }

    [TestMethod]
    public void Handler_IgnoresSnapshotsAfterTheSessionEnded()
    {
        var tracker = new TestProgressTracker(1);
        (TestApplicationHandler handler, TerminalTestReporter reporter) = CreateHandler(tracker);
        StartHost(handler);
        handler.OnTestProgressReceived(new TestProgressSnapshot("exec-1", "inst-1", "session", 1, 2, true));

        handler.OnSessionEventReceived(new TestSessionEvent(SessionEventTypes.TestSessionEnd, "session", "exec-1"), "inst-1");
        handler.OnTestProgressReceived(new TestProgressSnapshot("exec-1", "inst-1", "session", 2, 2, true));

        reporter.GetModuleProgress("exec-1").Should().Be(new TestProgressUnits(1, 2, true));
        tracker.RunWidePercent.Should().Be(50);
    }

    [TestMethod]
    public void Handler_ATestHostControllerKeepsTheModuleEligibleForTheRunWidePercent()
    {
        var percents = new List<int?>();
        var tracker = new TestProgressTracker(1, percents.Add);
        (TestApplicationHandler handler, _) = CreateHandler(tracker);
        handler.OnHandshakeReceived(Handshake(hostType: "TestHostController", includeInstanceId: false), gotSupportedVersion: true).Should().BeTrue();
        StartHost(handler);

        handler.OnTestProgressReceived(new TestProgressSnapshot("exec-1", "inst-1", "session", 1, 2, true));

        percents.Should().Equal(50);
    }

    [TestMethod]
    [DataRow("RetryOrchestrator")]
    [DataRow("ShardingOrchestrator")]
    public void Handler_AnyOrchestratorRemovesTheModuleFromTheRunWidePercent(string orchestratorFeature)
    {
        var percents = new List<int?>();
        var tracker = new TestProgressTracker(1, percents.Add);
        (TestApplicationHandler handler, TerminalTestReporter reporter) = CreateHandler(tracker);
        handler.OnHandshakeReceived(
            Handshake(hostType: "TestHostOrchestrator", orchestratorFeature: orchestratorFeature, includeInstanceId: false), gotSupportedVersion: true).Should().BeTrue();
        StartHost(handler);

        handler.OnTestProgressReceived(new TestProgressSnapshot("exec-1", "inst-1", "session", 1, 2, true));

        percents.Should().BeEmpty("the SDK cannot know how many attempts, shards or instances follow");
        reporter.GetModuleProgress("exec-1").Should().Be(
            orchestratorFeature == "RetryOrchestrator" ? new TestProgressUnits(1, 2, true) : null);
    }

    // ---- Rendering ----

    [TestMethod]
    [DataRow(120, true, true)]
    [DataRow(40, true, false)]
    [DataRow(30, false, false)]
    public void AnsiProgress_ShowsLogicalUnitsNextToTheModuleAndDropsThemBeforeTheModuleIdentity(int width, bool showsIdentity, bool showsUnits)
    {
        var console = new CapturingConsole();
        var terminal = new AnsiTerminal(console, baseDirectory: null);
        IStopwatch clock = Mock.Of<IStopwatch>(stopwatch => stopwatch.Elapsed == TimeSpan.FromSeconds(1));
        var progress = new TestProgressState(1, "Tests.dll", "net9.0", "x64", clock, false)
        {
            ProgressUnits = new TestProgressUnits(2, 8, true),
        };
        var frame = new AnsiTerminalTestProgressFrame(width, 30);

        terminal.StartUpdate();
        frame.AppendTestWorkerProgress(progress, new AnsiTerminalTestProgressFrame.RenderedProgressItem(1, 0), terminal);
        terminal.StopUpdate();

        string output = AnsiRegex().Replace(console.GetOutput(), string.Empty);
        output.Should().Contain("Tests.dll");
        if (showsIdentity)
        {
            output.Should().Contain("(net9.0|x64)");
        }
        else
        {
            output.Should().NotContain("(net9.0|x64)");
        }

        if (showsUnits)
        {
            output.Should().Contain("(net9.0|x64) 2/8");
        }
        else
        {
            output.Should().NotContain("2/8");
        }

        output.Length.Should().BeLessThanOrEqualTo(width);
        Console.WriteLine($"Actual ANSI renderer, width={width}: {output}");
    }

    [TestMethod]
    public void AnsiProgress_NeverShowsUnitsOfAnUnsealedPlan()
    {
        var console = new CapturingConsole();
        var terminal = new AnsiTerminal(console, baseDirectory: null);
        IStopwatch clock = Mock.Of<IStopwatch>(stopwatch => stopwatch.Elapsed == TimeSpan.FromSeconds(1));
        var progress = new TestProgressState(1, "Tests.dll", "net9.0", "x64", clock, false)
        {
            ProgressUnits = new TestProgressUnits(2, 8, false),
        };

        terminal.StartUpdate();
        new AnsiTerminalTestProgressFrame(120, 30).AppendTestWorkerProgress(
            progress, new AnsiTerminalTestProgressFrame.RenderedProgressItem(1, 0), terminal);
        terminal.StopUpdate();

        AnsiRegex().Replace(console.GetOutput(), string.Empty).Should().NotContain("2/8");
    }

    [TestMethod]
    public void AnsiProgress_ShowsNothingForAModuleThatNeverReportedProgress()
    {
        var console = new CapturingConsole();
        var terminal = new AnsiTerminal(console, baseDirectory: null);
        IStopwatch clock = Mock.Of<IStopwatch>(stopwatch => stopwatch.Elapsed == TimeSpan.FromSeconds(1));
        var progress = new TestProgressState(1, "Tests.dll", "net9.0", "x64", clock, false);

        terminal.StartUpdate();
        new AnsiTerminalTestProgressFrame(120, 30).AppendTestWorkerProgress(
            progress, new AnsiTerminalTestProgressFrame.RenderedProgressItem(1, 0), terminal);
        terminal.StopUpdate();

        AnsiRegex().Replace(console.GetOutput(), string.Empty).Should().NotMatchRegex(@"\d+/\d+ ");
    }

    // ---- Command wiring ----

    [TestMethod]
    [DataRow(false, false, false, false, true, true, true, true)]
    [DataRow(false, false, false, false, false, true, true, true)]
    [DataRow(false, false, false, false, true, true, false, true)]
    [DataRow(false, false, false, false, false, true, false, false)]
    [DataRow(false, false, false, false, true, false, false, false)]
    [DataRow(false, false, false, false, true, false, true, true)]
    [DataRow(true, false, false, false, true, true, true, false)]
    [DataRow(false, true, false, false, true, true, true, false)]
    [DataRow(false, false, true, false, true, true, true, false)]
    [DataRow(false, false, false, true, true, true, true, false)]
    public void CreateProgressTracker_ExistsOnlyForARealRunThatShowsProgress(
        bool isHelp, bool isDiscovery, bool collectTestMap, bool affectedTests, bool programStatusEnabled, bool progressEnabled, bool showModuleProgress, bool expected)
    {
        var testOptions = new TestOptions(isHelp, isDiscovery, TestListFormat.Text) { CollectTestMap = collectTestMap, AffectedTests = affectedTests };
        ProgramStatusReporter programStatus = programStatusEnabled ? new ProgramStatusReporter(_ => { }) : ProgramStatusReporter.Disabled;

        (MicrosoftTestingPlatformTestCommand.CreateProgressTracker(testOptions, testModuleCount: 2, programStatus, progressEnabled, showModuleProgress) is not null)
            .Should().Be(expected);
    }

    [TestMethod]
    public void CreateProgressTracker_ReportsRunWideProgressThroughTheProgramStatusWhenEnabled()
    {
        var reports = new List<string>();
        var programStatus = new ProgramStatusReporter(reports.Add);
        programStatus.ReportWorking();
        TestProgressTracker tracker = MicrosoftTestingPlatformTestCommand.CreateProgressTracker(
            new TestOptions(IsHelp: false, IsDiscovery: false, TestListFormat.Text), 1, programStatus, progressEnabled: true, showModuleProgress: false)!;

        TestProgressModule module = Start(tracker);
        Snapshot(tracker, module, 1, 2);
        programStatus.ReportCompleted(TestExitCode.Success, userCancelled: false);

        reports.Should().Equal(
            "\u001b]7501;state=working:app=dotnet-test\u001b\\",
            "\u001b]7501;state=working:progress=50:app=dotnet-test\u001b\\",
            "\u001b]7501;state=done:app=dotnet-test\u001b\\");
    }

    [TestMethod]
    public void CreateProgressTracker_NeverReportsProgressTheUserTurnedOffToTheProgramStatus()
    {
        var reports = new List<string>();
        var programStatus = new ProgramStatusReporter(reports.Add);
        programStatus.ReportWorking();
        TestProgressTracker tracker = MicrosoftTestingPlatformTestCommand.CreateProgressTracker(
            new TestOptions(IsHelp: false, IsDiscovery: false, TestListFormat.Text), 1, programStatus, progressEnabled: false, showModuleProgress: true)!;

        Snapshot(tracker, Start(tracker), 1, 2);

        tracker.RunWidePercent.Should().Be(50);
        reports.Should().Equal("\u001b]7501;state=working:app=dotnet-test\u001b\\");
    }

    [TestMethod]
    [DataRow("NoAnsi", true, true, false)]
    [DataRow("SimpleAnsi", true, true, false)]
    [DataRow("NoAnsi", false, true, false)]
    [DataRow("NoAnsi", true, false, true)]
    [DataRow("SimpleAnsi", false, false, true)]
    public void Reporter_DropsTheTrackerNobodyCanConsumeInsteadOfAdvertisingProgress(
        string ansiMode, bool showProgress, bool requiresLiveRenderer, bool expectedKept)
    {
        var tracker = new TestProgressTracker(1);
        var reporter = new TerminalTestReporter(
            new CapturingConsole(),
            new TerminalTestReporterOptions
            {
                AnsiMode = Enum.Parse<AnsiMode>(ansiMode),
                ShowProgress = showProgress,
                ProgressTracker = tracker,
                ProgressTrackerRequiresLiveRenderer = requiresLiveRenderer,
            });
        _disposables.Add(reporter);

        (reporter.ProgressTracker == tracker).Should().Be(expectedKept);
        (CreateHandler(reporter.ProgressTracker).Handler.ShouldAdvertiseTestProgress(Handshake())).Should().Be(expectedKept);
    }

    [TestMethod]
    public void ProgramStatus_NeverShowsAPercentageTheTrackerAlreadyLostWhenItsCallbackArrivesLate()
    {
        var reports = new List<string>();
        var programStatus = new ProgramStatusReporter(reports.Add);
        programStatus.ReportWorking();
        using var firstValueReachedCallback = new ManualResetEventSlim();
        using var releaseFirstValue = new ManualResetEventSlim();
        var tracker = new TestProgressTracker(1, percent =>
        {
            if (percent is not null)
            {
                firstValueReachedCallback.Set();
                releaseFirstValue.Wait(TimeSpan.FromSeconds(30), TestContext.CancellationToken).Should().BeTrue();
            }

            programStatus.ReportProgress(percent);
        });
        TestProgressModule module = Start(tracker);

        Task firstValue = Task.Run(() => Snapshot(tracker, module, 1, 2), TestContext.CancellationToken);
        firstValueReachedCallback.Wait(TimeSpan.FromSeconds(30), TestContext.CancellationToken).Should().BeTrue();
        tracker.OnTestHostHandshake(module, "late-shard", 1).Should().BeTrue();
        tracker.RunWidePercent.Should().BeNull();
        releaseFirstValue.Set();
        firstValue.Wait(TimeSpan.FromSeconds(30), TestContext.CancellationToken).Should().BeTrue();
        programStatus.ReportCompleted(TestExitCode.Success, userCancelled: false);

        reports.Should().Equal(
            "\u001b]7501;state=working:app=dotnet-test\u001b\\",
            "\u001b]7501;state=done:app=dotnet-test\u001b\\");
    }

    private static TestProgressModule Start(TestProgressTracker tracker, string instance = "i1", string session = "s1")
    {
        TestProgressModule module = tracker.RegisterModule(retryMayRun: false);
        tracker.OnTestHostHandshake(module, instance, 1);
        tracker.OnSessionStarted(module, session);
        return module;
    }

    private static TestProgressSnapshotResult Snapshot(
        TestProgressTracker tracker,
        TestProgressModule module,
        long completed,
        long total,
        bool isPlanSealed = true,
        string instance = "i1",
        string session = "s1")
        => tracker.OnSnapshot(module, instance, session, completed, total, isPlanSealed, out _);

    private static T RoundTrip<T>(INamedPipeSerializer serializer, T value)
        where T : class
    {
        using var stream = new MemoryStream();
        serializer.Serialize(value, stream);
        stream.Position = 0;
        return (T)serializer.Deserialize(stream);
    }

    private static HandshakeMessage Handshake(
        string hostType = "TestHost",
        string? executionMode = HandshakeMessageExecutionModes.Run,
        string? orchestratorFeature = null,
        bool includeInstanceId = true)
    {
        var properties = new Dictionary<byte, string>
        {
            [HandshakeMessagePropertyNames.PID] = "1234",
            [HandshakeMessagePropertyNames.Architecture] = "x64",
            [HandshakeMessagePropertyNames.Framework] = ".NET 9.0.0",
            [HandshakeMessagePropertyNames.OS] = "Windows",
            [HandshakeMessagePropertyNames.SupportedProtocolVersions] = ProtocolConstants.SupportedVersions,
            [HandshakeMessagePropertyNames.HostType] = hostType,
            [HandshakeMessagePropertyNames.ModulePath] = TargetPath,
            [HandshakeMessagePropertyNames.ExecutionId] = "exec-1",
        };

        if (includeInstanceId)
        {
            properties[HandshakeMessagePropertyNames.InstanceId] = "inst-1";
        }

        if (executionMode is not null)
        {
            properties[HandshakeMessagePropertyNames.ExecutionMode] = executionMode;
        }

        if (orchestratorFeature is not null)
        {
            properties[HandshakeMessagePropertyNames.OrchestratorFeature] = orchestratorFeature;
        }

        return new HandshakeMessage(properties);
    }

    private static void StartHost(TestApplicationHandler handler)
    {
        handler.OnHandshakeReceived(Handshake(), gotSupportedVersion: true).Should().BeTrue();
        handler.OnSessionEventReceived(new TestSessionEvent(SessionEventTypes.TestSessionStart, "session", "exec-1"), "inst-1");
    }

    private (TestApplicationHandler Handler, TerminalTestReporter Reporter) CreateHandler(
        TestProgressTracker? tracker,
        bool isHelp = false,
        bool isDiscovery = false,
        bool collectTestMap = false,
        bool affectedTests = false)
    {
        var reporter = new TerminalTestReporter(
            new CapturingConsole(),
            new TerminalTestReporterOptions { AnsiMode = AnsiMode.SimpleAnsi, ShowProgress = false, ProgressTracker = tracker });
        _disposables.Add(reporter);
        reporter.TestExecutionStarted(DateTimeOffset.UtcNow, workerCount: 1, isDiscovery, isHelp, isRetry: false);

        var module = new TestModule(
            RunProperties: new RunProperties("dotnet", TargetPath, "/repo"),
            ProjectFullPath: "/repo/MyTest.csproj",
            TargetFramework: "net9.0",
            IsTestingPlatformApplication: true,
            LaunchSettings: null,
            TargetPath: TargetPath,
            DotnetRootArchVariableName: null,
            EnvironmentVariables: new Dictionary<string, string>());
        var testOptions = new TestOptions(isHelp, isDiscovery, TestListFormat.Text)
        {
            CollectTestMap = collectTestMap,
            AffectedTests = affectedTests,
        };

        return (new TestApplicationHandler(reporter, module, testOptions), reporter);
    }

    private const string TargetPath = "/repo/bin/Debug/net9.0/MyTest.dll";

    [GeneratedRegex("\u001b\\[[0-9;?]*[A-Za-z]")]
    private static partial Regex AnsiRegex();
}

internal static class TestProgressHandlerExtensions
{
    // Two folded parent tests whose rows produce four results each: two logical units, eight results.
    public static void OnTestResultMessages_EightFoldedRowsOfTwoTests(this TestApplicationHandler handler)
    {
        SuccessfulTestResultMessage[] rows =
        [
            .. Enumerable.Range(0, 8).Select(index => new SuccessfulTestResultMessage(
                $"parent-{index / 4}[{index % 4}]", $"Parent{index / 4} (row {index % 4})", TestStates.Passed, null, null, null, null, "session")),
        ];
        handler.OnTestResultsReceived(new TestResultMessages("exec-1", "inst-1", rows, []));
    }
}
