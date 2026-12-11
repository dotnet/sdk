// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Microsoft.DotNet.Cli.Utils;

/// <summary>
///  Coordinates Ctrl+C, SIGTERM, and process-exit cancellation across the managed and Native AOT CLI entry points.
/// </summary>
/// <remarks>
///  The first Ctrl+C cancels <see cref="CancellationToken"/> cooperatively and starts an automatic escalation
///  timer (which callers can extend or suspend via <see cref="OverrideSoftCancellationTimeout"/>). A second
///  Ctrl+C, SIGTERM, or timer expiration cancels <see cref="ForcefulCancellationToken"/> and terminates the
///  process with the signal-derived exit code.
/// </remarks>
internal static class ProcessLifecycle
{
    private const int SigIntExitCode = 130;
    private const int SigTermExitCode = 143;
    private static readonly TimeSpan s_defaultSoftCancellationTimeout = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan s_forcefulExitFallbackTimeout = TimeSpan.FromMilliseconds(500);
    private static readonly object s_lock = new();
    private static readonly CancellationTokenSource s_cancellationTokenSource = new();
    private static readonly CancellationTokenSource s_forcefulCancellationTokenSource = new();
    private static readonly Dictionary<int, TimeSpan> s_softCancellationTimeoutOverrides = [];
#if NET
    private static PosixSignalRegistration? s_sigTermRegistration;
#endif
    private static Timer? s_forcefulCancellationTimer;
    private static Timer? s_forcefulExitTimer;
    private static int s_initializationCount;
    private static int s_nextTimeoutOverrideId;
    private static int s_forcefulCancellationTimerVersion;
    private static int s_cancellationRequested;
    private static int s_forcefulCancellationRequested;
    private static int s_signalExitCode;
    private static bool s_commandCompleted;
    private static bool s_signalOwnsProcessExit;

    public static CancellationToken CancellationToken => s_cancellationTokenSource.Token;

    internal static CancellationToken ForcefulCancellationToken => s_forcefulCancellationTokenSource.Token;

    internal static bool IsSignalTerminationRequested => Volatile.Read(ref s_signalExitCode) != 0;

    internal static bool IsSigTermRequested => Volatile.Read(ref s_signalExitCode) == SigTermExitCode;

    internal static bool IsForcefulCancellationRequested => Volatile.Read(ref s_forcefulCancellationRequested) != 0;

    internal static bool IsInitialized => Volatile.Read(ref s_initializationCount) != 0;

    internal static IDisposable Initialize()
    {
        lock (s_lock)
        {
            if (s_initializationCount++ == 0)
            {
                s_commandCompleted = false;
                Console.CancelKeyPress += HandleCancelKeyPress;
                AppDomain.CurrentDomain.ProcessExit += HandleProcessExit;
#if NET
                s_sigTermRegistration = PosixSignalRegistration.Create(PosixSignal.SIGTERM, HandleSigTerm);
#endif
            }
        }

        return new Initialization();
    }

    internal static IDisposable OverrideSoftCancellationTimeout(TimeSpan timeout)
    {
        if (timeout < TimeSpan.Zero && timeout != Timeout.InfiniteTimeSpan)
        {
            throw new ArgumentOutOfRangeException(nameof(timeout));
        }

        lock (s_lock)
        {
            int id = ++s_nextTimeoutOverrideId;
            s_softCancellationTimeoutOverrides.Add(id, timeout);
            ScheduleForcefulCancellation_NoLock();
            return new SoftCancellationTimeoutOverride(id);
        }
    }

    internal static CancellationToken GetProcessTerminationToken(CancellationToken cancellationToken)
        // System.CommandLine links the invocation token before passing it to command
        // actions, so lifecycle-originated tokens do not retain identity here.
        => IsInitialized
            ? s_forcefulCancellationTokenSource.Token
            : cancellationToken;

    internal static bool TryGetSignalExitCode(CancellationToken cancellationToken, out int exitCode)
    {
        exitCode = Volatile.Read(ref s_signalExitCode);
        return cancellationToken == s_cancellationTokenSource.Token && exitCode != 0;
    }

    // Called once the top-level command finishes so a completed result is preserved after a
    // first Ctrl+C rather than overwritten by automatic escalation during cleanup. Handlers
    // stay registered until Initialization.Dispose so an explicit second Ctrl+C or SIGTERM
    // during cleanup still forces immediate shutdown.
    internal static void CommandCompleted()
    {
        lock (s_lock)
        {
            s_commandCompleted = true;
            CancelForcefulCancellationTimer_NoLock();
        }
    }

    private static void HandleCancelKeyPress(object? sender, ConsoleCancelEventArgs eventArgs)
    {
        eventArgs.Cancel = true;

        if (!RequestSoftCancellation(SigIntExitCode))
        {
            ExitForSignal(SigIntExitCode);
        }
    }

#if NET
    private static void HandleSigTerm(PosixSignalContext context)
    {
        context.Cancel = true;
        ExitForSignal(SigTermExitCode);
    }
#endif

    private static void HandleProcessExit(object? sender, EventArgs eventArgs)
    {
        bool cancel;
        lock (s_lock)
        {
            cancel = s_cancellationRequested == 0;
            s_cancellationRequested = 1;
        }

        if (cancel)
        {
            s_cancellationTokenSource.Cancel();
        }
    }

    private static bool RequestSoftCancellation(int exitCode)
    {
        lock (s_lock)
        {
            if (s_cancellationRequested != 0 || s_initializationCount == 0)
            {
                return false;
            }

            s_cancellationRequested = 1;
            s_signalExitCode = exitCode;
            ScheduleForcefulCancellation_NoLock();
        }

        s_cancellationTokenSource.Cancel();
        return true;
    }

    // Claims process-exit ownership for the first forceful signal or timeout escalation.
    // Once set, Initialization.Dispose blocks the main thread so the CLI cannot return a
    // competing exit code to its host while Environment.Exit runs ProcessExit handlers.
    private static void ExitForSignal(int exitCode)
    {
        lock (s_lock)
        {
            if (s_signalOwnsProcessExit || s_initializationCount == 0)
            {
                return;
            }

            s_signalOwnsProcessExit = true;
            s_cancellationRequested = 1;
            Volatile.Write(ref s_signalExitCode, exitCode);
            Volatile.Write(ref s_forcefulCancellationRequested, 1);
            CancelForcefulCancellationTimer_NoLock();
        }

        try
        {
            s_forcefulCancellationTokenSource.Cancel();
        }
        finally
        {
            Environment.Exit(exitCode);
        }
    }

    private static void ScheduleForcefulCancellation_NoLock()
    {
        if (s_commandCompleted || s_initializationCount == 0 ||
            s_cancellationRequested == 0 || s_forcefulCancellationRequested != 0 || s_signalExitCode == 0)
        {
            return;
        }

        TimeSpan timeout = s_defaultSoftCancellationTimeout;
        foreach (TimeSpan timeoutOverride in s_softCancellationTimeoutOverrides.Values)
        {
            if (timeoutOverride == Timeout.InfiniteTimeSpan)
            {
                timeout = Timeout.InfiniteTimeSpan;
                break;
            }

            if (timeoutOverride > timeout)
            {
                timeout = timeoutOverride;
            }
        }

        CancelForcefulCancellationTimer_NoLock();
        if (timeout != Timeout.InfiniteTimeSpan)
        {
            int version = s_forcefulCancellationTimerVersion;
            s_forcefulCancellationTimer = new Timer(
                static state => ForceAfterSoftCancellationTimeout((int)state!),
                version,
                timeout,
                Timeout.InfiniteTimeSpan);
        }
    }

    private static void ForceAfterSoftCancellationTimeout(int version)
    {
        lock (s_lock)
        {
            if (version != s_forcefulCancellationTimerVersion ||
                s_initializationCount == 0 ||
                s_forcefulCancellationRequested != 0 ||
                s_signalExitCode == 0)
            {
                return;
            }

            Volatile.Write(ref s_forcefulCancellationRequested, 1);
            CancelForcefulCancellationTimer_NoLock();
            // Give forceful-token observers a bounded chance to terminate and reap child processes.
            s_forcefulExitTimer = new Timer(
                static _ => ExitForSignal(SigIntExitCode),
                null,
                s_forcefulExitFallbackTimeout,
                Timeout.InfiniteTimeSpan);
        }

        try
        {
            s_forcefulCancellationTokenSource.Cancel();
        }
        catch (AggregateException)
        {
            ExitForSignal(SigIntExitCode);
        }
    }

    private static void CancelForcefulCancellationTimer_NoLock()
    {
        s_forcefulCancellationTimerVersion++;
        s_forcefulCancellationTimer?.Dispose();
        s_forcefulCancellationTimer = null;
    }

    private sealed class Initialization : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            lock (s_lock)
            {
                if (s_initializationCount > 1)
                {
                    s_initializationCount--;
                    return;
                }

                if (!s_signalOwnsProcessExit)
                {
                    s_initializationCount = 0;
                    CancelForcefulCancellationTimer_NoLock();
                    s_forcefulExitTimer?.Dispose();
                    s_forcefulExitTimer = null;
                    Console.CancelKeyPress -= HandleCancelKeyPress;
                    AppDomain.CurrentDomain.ProcessExit -= HandleProcessExit;
#if NET
                    s_sigTermRegistration?.Dispose();
                    s_sigTermRegistration = null;
#endif
                    return;
                }
            }

            // The signal handler already owns process exit and is running exit
            // handlers. Do not return to the host and start a competing exit.
            Thread.Sleep(Timeout.Infinite);
        }
    }

    private sealed class SoftCancellationTimeoutOverride(int id) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            lock (s_lock)
            {
                s_softCancellationTimeoutOverrides.Remove(id);
                ScheduleForcefulCancellation_NoLock();
            }
        }
    }
}
