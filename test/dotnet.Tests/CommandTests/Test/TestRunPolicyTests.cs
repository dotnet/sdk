// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.DotNet.Cli.Commands.Test;

namespace dotnet.Tests.CommandTests.Test;

[TestClass]
public class TestRunPolicyTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public async Task MaximumFailedTestsCancelsWhenThresholdIsReached()
    {
        CancellationToken cancellationToken = TestContext.CancellationToken;
        TestRunCancellationReason? callbackReason = null;
        using var policy = new TestRunPolicy(
            maximumFailedTests: 3,
            timeout: null,
            onCancellation: reason => callbackReason = reason);

        policy.ReportFailedTests(2);

        policy.Token.IsCancellationRequested.Should().BeFalse();
        policy.Reason.Should().Be(TestRunCancellationReason.None);

        policy.ReportFailedTests(1);

        TestRunCancellationReason reason = await policy.Cancellation.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
        reason.Should().Be(TestRunCancellationReason.MaximumFailedTests);
        policy.Token.IsCancellationRequested.Should().BeTrue();
        policy.FailedTests.Should().Be(3);
        callbackReason.Should().Be(TestRunCancellationReason.MaximumFailedTests);
    }

    [TestMethod]
    public async Task FailureCountingIsIndependentOfRetryBookkeeping()
    {
        CancellationToken cancellationToken = TestContext.CancellationToken;
        using var policy = new TestRunPolicy(maximumFailedTests: 2, timeout: null);

        policy.ReportFailedTests(1);
        policy.ReportFailedTests(1);

        TestRunCancellationReason reason = await policy.Cancellation.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
        reason.Should().Be(TestRunCancellationReason.MaximumFailedTests);
        policy.FailedTests.Should().Be(2);
    }

    [TestMethod]
    public async Task TimeoutStartsWithFirstTestApplication()
    {
        CancellationToken cancellationToken = TestContext.CancellationToken;
        var timeProvider = new ManualTimeProvider();
        using var policy = new TestRunPolicy(
            maximumFailedTests: null,
            timeout: TimeSpan.FromMilliseconds(100),
            timeProvider: timeProvider);

        timeProvider.Advance(TimeSpan.FromMilliseconds(200));
        policy.Reason.Should().Be(TestRunCancellationReason.None);
        policy.Cancellation.IsCompleted.Should().BeFalse();
        policy.Token.IsCancellationRequested.Should().BeFalse();

        policy.OnTestApplicationStarted();

        timeProvider.Advance(TimeSpan.FromMilliseconds(99));
        policy.Reason.Should().Be(TestRunCancellationReason.None);
        policy.Cancellation.IsCompleted.Should().BeFalse();
        policy.Token.IsCancellationRequested.Should().BeFalse();

        timeProvider.Advance(TimeSpan.FromMilliseconds(1));
        policy.Cancellation.IsCompleted.Should().BeTrue();
        TestRunCancellationReason reason = await policy.Cancellation.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
        reason.Should().Be(TestRunCancellationReason.Timeout);
        policy.Token.IsCancellationRequested.Should().BeTrue();
    }

    [TestMethod]
    public async Task StartingAdditionalTestApplicationsDoesNotRestartTimeout()
    {
        CancellationToken cancellationToken = TestContext.CancellationToken;
        var timeProvider = new ManualTimeProvider();
        using var policy = new TestRunPolicy(
            maximumFailedTests: null,
            timeout: TimeSpan.FromMilliseconds(100),
            timeProvider: timeProvider);

        policy.OnTestApplicationStarted();
        timeProvider.Advance(TimeSpan.FromMilliseconds(50));
        policy.OnTestApplicationStarted();

        timeProvider.Advance(TimeSpan.FromMilliseconds(49));
        policy.Reason.Should().Be(TestRunCancellationReason.None);
        policy.Cancellation.IsCompleted.Should().BeFalse();

        timeProvider.Advance(TimeSpan.FromMilliseconds(1));
        policy.Cancellation.IsCompleted.Should().BeTrue();
        TestRunCancellationReason reason = await policy.Cancellation.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
        reason.Should().Be(TestRunCancellationReason.Timeout);
    }

    [TestMethod]
    public void ExitingOneOfMultipleActiveApplicationsKeepsTimeoutRunning()
    {
        var timeProvider = new ManualTimeProvider();
        using var policy = new TestRunPolicy(maximumFailedTests: null, timeout: TimeSpan.FromSeconds(1), timeProvider: timeProvider);
        policy.OnTestApplicationStarted();
        policy.OnTestApplicationStarted();

        policy.OnTestApplicationExited();

        policy.Reason.Should().Be(TestRunCancellationReason.None);
        policy.Token.IsCancellationRequested.Should().BeFalse();

        timeProvider.Advance(TimeSpan.FromSeconds(1));

        policy.Reason.Should().Be(TestRunCancellationReason.Timeout);
    }

    [TestMethod]
    public void ExitingWithoutMatchingStartThrows()
    {
        using var policy = new TestRunPolicy(maximumFailedTests: null, timeout: TimeSpan.FromSeconds(1));

        Assert.ThrowsExactly<InvalidOperationException>(policy.OnTestApplicationExited);
    }

    [TestMethod]
    public void ExitingAtDeadlineCancelsEvenIfTimerCallbackHasNotRun()
    {
        var timeProvider = new ManualTimeProvider();
        using var policy = new TestRunPolicy(maximumFailedTests: null, timeout: TimeSpan.FromSeconds(1), timeProvider: timeProvider);
        policy.OnTestApplicationStarted();
        timeProvider.Advance(TimeSpan.FromSeconds(1), dispatchTimer: false);

        policy.OnTestApplicationExited();

        policy.Reason.Should().Be(TestRunCancellationReason.Timeout);
        policy.Token.IsCancellationRequested.Should().BeTrue();
    }

    [TestMethod]
    public void QueuedTimeoutCallbackDoesNotCancelAfterLastApplicationExits()
    {
        var timeProvider = new ManualTimeProvider();
        using var policy = new TestRunPolicy(maximumFailedTests: null, timeout: TimeSpan.FromSeconds(1), timeProvider: timeProvider);
        policy.OnTestApplicationStarted();
        policy.OnTestApplicationExited();

        timeProvider.DispatchQueuedTimerCallback();

        policy.Reason.Should().Be(TestRunCancellationReason.None);
        policy.Token.IsCancellationRequested.Should().BeFalse();
    }

    [TestMethod]
    public void StartingApplicationAfterDisposalDoesNotScheduleTimer()
    {
        var timeProvider = new ManualTimeProvider();
        var policy = new TestRunPolicy(maximumFailedTests: null, timeout: TimeSpan.FromSeconds(1), timeProvider: timeProvider);
        policy.Dispose();

        policy.OnTestApplicationStarted();

        timeProvider.HasCreatedTimer.Should().BeFalse();
    }

    [TestMethod]
    public async Task TimeoutOnlyCountsTimeWithActiveTestApplications()
    {
        CancellationToken cancellationToken = TestContext.CancellationToken;
        var timeProvider = new ManualTimeProvider();
        using var policy = new TestRunPolicy(
            maximumFailedTests: null,
            timeout: TimeSpan.FromMilliseconds(300),
            timeProvider: timeProvider);

        policy.OnTestApplicationStarted();
        timeProvider.Advance(TimeSpan.FromMilliseconds(100));
        policy.OnTestApplicationExited();

        timeProvider.Advance(TimeSpan.FromSeconds(1));
        policy.Reason.Should().Be(TestRunCancellationReason.None);

        policy.OnTestApplicationStarted();
        timeProvider.Advance(TimeSpan.FromMilliseconds(200));
        TestRunCancellationReason reason = await policy.Cancellation.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);

        reason.Should().Be(TestRunCancellationReason.Timeout);
    }

    [TestMethod]
    public async Task CompletingPolicyPreventsLateTimeout()
    {
        CancellationToken cancellationToken = TestContext.CancellationToken;
        using var policy = new TestRunPolicy(maximumFailedTests: null, timeout: TimeSpan.FromMilliseconds(100));

        policy.OnTestApplicationStarted();
        TestRunCancellationReason reason = policy.Complete();
        await Task.Delay(200, cancellationToken);

        reason.Should().Be(TestRunCancellationReason.None);
        policy.Reason.Should().Be(TestRunCancellationReason.None);
        policy.Token.IsCancellationRequested.Should().BeFalse();
    }

    [TestMethod]
    public void CompletingPolicyPreservesCancellationReason()
    {
        using var policy = new TestRunPolicy(maximumFailedTests: 1, timeout: null);

        policy.ReportFailedTests(1);

        policy.Complete().Should().Be(TestRunCancellationReason.MaximumFailedTests);
    }

    [TestMethod]
    public async Task ConcurrentStartAndExitAtTimeoutBoundaryDoesNotThrow()
    {
        // Regression: OnTestApplicationExited can drive the remaining timeout non-positive a moment
        // before it flips Reason to Timeout. A test application starting in that window must not
        // construct a Timer with a negative due time (which previously threw and corrupted the
        // active-application accounting).
        CancellationToken cancellationToken = TestContext.CancellationToken;
        using var policy = new TestRunPolicy(maximumFailedTests: null, timeout: TimeSpan.FromMilliseconds(30));

        var workers = new Task[3];
        for (int w = 0; w < workers.Length; w++)
        {
            workers[w] = Task.Run(async () =>
            {
                while (policy.Reason == TestRunCancellationReason.None)
                {
                    policy.OnTestApplicationStarted();
                    await Task.Delay(1, cancellationToken);
                    policy.OnTestApplicationExited();
                }
            }, cancellationToken);
        }

        await Task.WhenAll(workers).WaitAsync(TimeSpan.FromSeconds(30), cancellationToken);

        policy.Reason.Should().Be(TestRunCancellationReason.Timeout);
    }

    private sealed class ManualTimeProvider : TimeProvider
    {
        private readonly Lock _lock = new();
        private ManualTimer? _timer;
        private long _timestamp;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Volatile.Read(ref _timestamp);

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            lock (_lock)
            {
                _timer = new ManualTimer(this, callback, state);
                _timer.Change(dueTime, period);
                return _timer;
            }
        }

        public bool HasCreatedTimer => _timer is not null;

        public void Advance(TimeSpan elapsed, bool dispatchTimer = true)
        {
            long timestamp = Interlocked.Add(ref _timestamp, elapsed.Ticks);
            if (dispatchTimer)
            {
                _timer?.InvokeIfDue(timestamp);
            }
        }

        public void DispatchQueuedTimerCallback() => _timer!.InvokeCallback();

        private sealed class ManualTimer(
            ManualTimeProvider timeProvider,
            TimerCallback callback,
            object? state) : ITimer
        {
            private long _dueTimestamp = long.MaxValue;
            private bool _disposed;

            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                lock (timeProvider._lock)
                {
                    if (_disposed)
                    {
                        return false;
                    }

                    _dueTimestamp = dueTime == Timeout.InfiniteTimeSpan
                        ? long.MaxValue
                        : timeProvider.GetTimestamp() + dueTime.Ticks;
                    return true;
                }
            }

            public void Dispose()
            {
                lock (timeProvider._lock)
                {
                    _disposed = true;
                    _dueTimestamp = long.MaxValue;
                }
            }

            public ValueTask DisposeAsync()
            {
                Dispose();
                return ValueTask.CompletedTask;
            }

            public void InvokeIfDue(long timestamp)
            {
                lock (timeProvider._lock)
                {
                    if (_disposed || timestamp < _dueTimestamp)
                    {
                        return;
                    }

                    _dueTimestamp = long.MaxValue;
                }

                InvokeCallback();
            }

            public void InvokeCallback() => callback(state);
        }
    }
}
