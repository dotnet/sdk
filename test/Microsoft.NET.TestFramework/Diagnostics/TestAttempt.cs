// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Microsoft.NET.TestFramework.Diagnostics;

/// <summary>
/// Identity of one execution of one test (each data row and retry is a separate attempt).
/// </summary>
/// <remarks>
/// The attempt flows through <see cref="AsyncLocal{T}"/>, so work started by the test (awaits, <c>Task.Run</c>,
/// new threads) still sees it after the test ends. <see cref="IsCompleted"/> is shared state, which lets that late
/// work be reported as coming from a completed attempt instead of being blamed on a test that is running now.
/// </remarks>
public sealed class TestAttempt
{
    private long _endSequence;
    private long _endTimestamp;
    private long _cancellationRequestedTimestamp;
    private int _deadlineReported;
    private int _unresponsiveReported;
    private CancellationTokenRegistration _registration;

    internal TestAttempt(long id, string displayName, string? fullName, long startSequence, long startTimestamp, CancellationToken cancellationToken)
    {
        Id = id;
        DisplayName = displayName;
        FullName = fullName;
        StartSequence = startSequence;
        StartTimestamp = startTimestamp;
        CancellationToken = cancellationToken;
    }

    public long Id { get; }

    public string DisplayName { get; }

    public string? FullName { get; }

    public long StartSequence { get; }

    public long StartTimestamp { get; }

    public CancellationToken CancellationToken { get; }

    /// <summary>Logical clock value of the end boundary; 0 while the attempt is running.</summary>
    public long EndSequence => Volatile.Read(ref _endSequence);

    public long EndTimestamp => Volatile.Read(ref _endTimestamp);

    public bool IsCompleted => EndSequence != 0;

    public string? Outcome { get; private set; }

    internal long CancellationRequestedTimestamp => Volatile.Read(ref _cancellationRequestedTimestamp);

    internal void ObserveCancellation(Func<long> timestamp)
    {
        if (CancellationToken.CanBeCanceled)
        {
            // 0 means "not cancelled", so a cancellation observed at clock value 0 is recorded as 1.
            _registration = CancellationToken.Register(
                () => Interlocked.CompareExchange(ref _cancellationRequestedTimestamp, Math.Max(1, timestamp()), 0));
        }
    }

    internal void Complete(long sequence, long timestamp, string? outcome)
    {
        _registration.Dispose();
        Outcome = outcome;
        Volatile.Write(ref _endTimestamp, timestamp);
        Volatile.Write(ref _endSequence, sequence);
    }

    internal bool TryMarkDeadlineReported() => Interlocked.Exchange(ref _deadlineReported, 1) == 0;

    internal bool TryMarkUnresponsiveReported() => Interlocked.Exchange(ref _unresponsiveReported, 1) == 0;

    public override string ToString() => $"#{Id} {DisplayName}";
}
