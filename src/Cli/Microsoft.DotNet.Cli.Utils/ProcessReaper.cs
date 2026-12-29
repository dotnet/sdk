// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.Win32.SafeHandles;
#if !TARGET_WINDOWS && NET
using System.ComponentModel;
#endif
#if TARGET_WINDOWS
using Windows.Win32.System.JobObjects;
#endif

namespace Microsoft.DotNet.Cli.Utils;

/// <summary>
///  Responsible for reaping a target process if the current process terminates.
/// </summary>
/// <remarks>
///  <para>
///   On Windows, a job object will be used to ensure the termination of the target
///   process (and its tree) even if the current process is rudely terminated.
///  </para>
///  <para>
///   On POSIX systems, the reaper will handle SIGTERM and attempt to forward the
///   signal to the target process only.
///  </para>
///  <para>
///   The reaper also suppresses SIGINT in the current process to allow the target
///   process to handle the signal.
///  </para>
/// </remarks>
internal class ProcessReaper : IDisposable
{
#if !TARGET_WINDOWS && NET
    private static readonly TimeSpan s_forcefulSigTermGracePeriod = TimeSpan.FromSeconds(1);

    // Spent only when the write is blocked. Long enough for a busy machine to schedule the write,
    // and together with the grace period shorter than the 5 seconds dotnet-watch waits before SIGKILL.
    private static readonly TimeSpan s_exitDiagnosticTimeout = TimeSpan.FromSeconds(2);
#endif
    private readonly Process _process;

#if TARGET_WINDOWS
    private sealed class WindowsProcessReaper : ProcessReaper
    {
        public WindowsProcessReaper(Process process) : base(process)
        {
            // Ensure Ctrl+C handling is enabled in this process.
            //
            // When a parent process (e.g. dotnet-watch) launches us with CREATE_NEW_PROCESS_GROUP,
            // Ctrl+C handlers are disabled in the new process group. We re-enable them so that
            // HandleCancelKeyPress fires when the parent sends CTRL_C_EVENT.
            // This is safe to call unconditionally — it's a no-op if Ctrl+C is already enabled.
            //
            // See https://learn.microsoft.com/windows/console/setconsolectrlhandler
            EnableWindowsCtrlCHandling();
        }

        private unsafe static void EnableWindowsCtrlCHandling()
        {
            PInvoke.SetConsoleCtrlHandler(null, false);
        }

        private SafeWaitHandle? _job;

        public override void NotifyProcessStarted()
        {
            // Limit the use of job objects to versions of Windows that support nested jobs (i.e. Windows 8/2012 or later).
            // Ideally, we would check for some new API export or OS feature instead of the OS version,
            // but nested jobs are transparently implemented with respect to the Job Objects API.
            // Note: Windows 8.1 and later may report as Windows 8 (see https://docs.microsoft.com/windows/desktop/sysinfo/operating-system-version).
            //       However, for the purpose of this check that is still sufficient.
            if (Environment.OSVersion.Version.Major > 6 ||
                (Environment.OSVersion.Version.Major == 6 && Environment.OSVersion.Version.Minor >= 2))
            {
                _job = AssignProcessToJobObject((HANDLE)_process.Handle);
            }
        }

        public override void TerminateProcess()
        {
            if (_job is not null &&
                PInvoke.TerminateJobObject((HANDLE)_job.DangerousGetHandle(), uint.MaxValue))
            {
                return;
            }

            base.TerminateProcess();
        }

        private static SafeWaitHandle? AssignProcessToJobObject(HANDLE process)
        {
            HANDLE job = PInvoke.CreateJobObject(null, null);
            if (job.IsNull)
            {
                return null;
            }

            if (!SetKillOnJobClose(job, true))
            {
                PInvoke.CloseHandle(job);
                return null;
            }

            if (!PInvoke.AssignProcessToJobObject(job, process))
            {
                PInvoke.CloseHandle(job);
                return null;
            }

            return new(job, ownsHandle: true);
        }

        private static unsafe bool SetKillOnJobClose(HANDLE job, bool value)
        {
            JOBOBJECT_EXTENDED_LIMIT_INFORMATION information = new();
            if (value)
            {
                information.BasicLimitInformation.LimitFlags = JOB_OBJECT_LIMIT.JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE;
            }

            return PInvoke.SetInformationJobObject(
                job,
                JOBOBJECTINFOCLASS.JobObjectExtendedLimitInformation,
                &information,
                (uint)sizeof(JOBOBJECT_EXTENDED_LIMIT_INFORMATION));
        }

        public override void Dispose()
        {
            if (_job is null)
            {
                base.Dispose();
                return;
            }

            // Clear the kill on close flag because the child process terminated successfully
            // If this fails, then we have no choice but to terminate any remaining processes in the job
            SetKillOnJobClose((HANDLE)_job.DangerousGetHandle(), false);

            _job.Dispose();
            _job = null;

            base.Dispose();
        }
    }
#endif

    // The Unix reaper is only relevant to a Unix runtime, which is always a modern .NET
    // (NET) target. .NET Framework (net472) runs only on Windows and must not compile this
    // code. TARGET_WINDOWS reflects the build's TargetOS, not the runtime, and is not
    // defined when net472 is cross-compiled on a non-Windows build - hence "&& NET" here
    // rather than relying on TARGET_WINDOWS alone.
#if !TARGET_WINDOWS && NET
    private sealed class UnixProcessReaper : ProcessReaper
    {
        private readonly PosixSignalRegistration _sigTermRegistration;

        // Coordinates Dispose (typically the main thread) with HandleProcessExit,
        // which is raised on the AppDomain.ProcessExit thread when the CLI itself is
        // shutting down (for example when a SIGTERM handler calls Environment.Exit).
        //
        // A System.Threading.Lock is used here rather than a Mutex on purpose. The prior
        // Mutex based design disposed the mutex in Dispose while a concurrent ProcessExit
        // callback could still call WaitOne on it, throwing "Cannot access a disposed
        // object" during shutdown (dotnet/sdk#55096). A managed lock has no disposable
        // wait handle to race on, and the _shuttingDown flag closes the window so a
        // ProcessExit callback that starts after Dispose has run simply becomes a no-op.
        private readonly Lock _shutdownLock = new();
        private bool _shuttingDown;
        private int _sigTermRequested;

        public UnixProcessReaper(Process process) : base(process)
        {
            AppDomain.CurrentDomain.ProcessExit += HandleProcessExit;
            _sigTermRegistration = PosixSignalRegistration.Create(
                PosixSignal.SIGTERM,
                context =>
                {
                    if (ProcessLifecycle.IsInitialized)
                    {
                        return;
                    }

                    context.Cancel = true;
                    Volatile.Write(ref _sigTermRequested, 1);
                    Environment.Exit(143);
                });
        }

        public override bool ForwardsSigTermOnProcessExit => true;

        public override void Dispose()
        {
            _sigTermRegistration.Dispose();
            AppDomain.CurrentDomain.ProcessExit -= HandleProcessExit;

            // If a ProcessExit driven shutdown is already running on another thread,
            // block here until it finishes so we don't race with the CLR shutdown from
            // the signal handler. Setting _shuttingDown also makes any ProcessExit
            // callback that starts after this point a no-op.
            lock (_shutdownLock)
            {
                _shuttingDown = true;
            }

            base.Dispose();
        }

        private void HandleProcessExit(object? sender, EventArgs args)
        {
            lock (_shutdownLock)
            {
                if (_shuttingDown)
                {
                    // Dispose has already run (or is running on another thread); there
                    // is nothing to do and the process state may already be torn down.
                    return;
                }

                _shuttingDown = true;

                try
                {
                    ProcessExitStatus? exitStatus = null;
                    bool forwardSigTermWithGrace =
                        ProcessLifecycle.IsSigTermRequested ||
                        Volatile.Read(ref _sigTermRequested) != 0;

                    // The child shares this process's output, so the diagnostic names it. It is
                    // written last, so a blocked console write can't delay the signal, the wait
                    // or the kill, and can delay the exit only briefly.
                    int processId = _process.Id;
                    string diagnostic;

                    if (ProcessLifecycle.IsForcefulCancellationRequested &&
                        !ProcessLifecycle.IsSigTermRequested)
                    {
                        TerminateProcess();
                        diagnostic = $"Killed child process {processId} and its descendants because forceful cancellation was requested.";
                    }
                    else
                    {
                        // Forward SIGTERM before escalating so the child observes the
                        // same hard-shutdown signal as the CLI.
                        Stopwatch stopwatch = Stopwatch.StartNew();
                        if (!_process.Signal(PosixSignal.SIGTERM))
                        {
                            diagnostic = $"Child process {processId} exited before SIGTERM could be forwarded to it.";
                        }
                        else if (!forwardSigTermWithGrace)
                        {
                            diagnostic = $"Forwarded SIGTERM to child process {processId}.";
                        }
                        else if (_process.TryWaitForExitStatus(s_forcefulSigTermGracePeriod, out exitStatus))
                        {
                            diagnostic = $"Forwarded SIGTERM to child process {processId}, which exited after {stopwatch.ElapsedMilliseconds} ms.";
                        }
                        else
                        {
                            TerminateProcess();
                            diagnostic = $"Forwarded SIGTERM to child process {processId}, which did not exit within {s_forcefulSigTermGracePeriod.TotalMilliseconds} ms. Killed it and its descendants.";
                        }
                    }

                    exitStatus ??= _process.WaitForExitStatus();

                    if (!ProcessLifecycle.IsSignalTerminationRequested)
                    {
                        Environment.ExitCode = exitStatus.ExitCode;
                    }

                    // The exit code alone can't tell a child that handled SIGTERM from one that the
                    // signal terminated: both can report 143.
                    string terminatedBy = exitStatus.Signal is { } signal ? $", terminated by {signal}" : "";
                    WriteVerboseBeforeExit($"{diagnostic} Exit code: {exitStatus.ExitCode}{terminatedBy}.");
                }
                catch (InvalidOperationException)
                {
                    // The process hasn't started yet, or no exit code is available;
                    // nothing to signal or wait for.
                }
                catch (Win32Exception ex)
                {
                    // The signal could not be delivered (for example, insufficient
                    // permissions). Don't wait on a process we couldn't signal.
                    WriteVerboseBeforeExit($"Exception forwarding SIGTERM to child process {_process.Id}:\n{ex}");
                }
            }
        }

        /// <summary>
        ///  Writes a verbose message without letting a blocked write keep this process from exiting.
        /// </summary>
        /// <remarks>
        ///  <para>
        ///   The write blocks if nothing reads this process's output, or if another thread is blocked
        ///   in a <see cref="Reporter"/> write and so holds the lock that all reporters share.
        ///  </para>
        /// </remarks>
        private static void WriteVerboseBeforeExit(string message)
        {
            // Checked here because the null reporter used otherwise takes the shared lock too.
            if (!CommandLoggingContext.IsVerbose)
            {
                return;
            }

            Thread writer = new(() =>
            {
                try
                {
                    Reporter.Verbose.WriteLine(message);
                }
                catch (IOException)
                {
                    // The output is gone. An unhandled exception here would replace the exit code.
                }
            })
            {
                IsBackground = true
            };

            writer.Start();
            writer.Join(s_exitDiagnosticTimeout);
        }
    }
#endif

    /// <inheritdoc cref="ProcessReaper(Process)"/>
    public static ProcessReaper Create(Process process)
    {
#if TARGET_WINDOWS
        return new WindowsProcessReaper(process);
#elif NET
        return new UnixProcessReaper(process);
#else
        // .NET Framework only runs on Windows, so the Unix reaper is never relevant and
        // the CsWin32 based Windows reaper is only compiled for Windows TargetOS builds.
        // This branch is reached only when the net472 target is cross-compiled on a
        // non-Windows build (not a shipping configuration); fall back to the base reaper,
        // which still suppresses Ctrl+C so the target process can handle it.
        return new ProcessReaper(process);
#endif
    }

    /// <summary>
    ///  Creates a new process reaper.
    /// </summary>
    /// <param name="process">
    ///  The target process to reap if the current process terminates. The process should not yet be started.
    /// </param>
    private ProcessReaper(Process process)
    {
        _process = process;

        // The tests need the event handlers registered prior to spawning the child to prevent a race
        // where the child writes output the test expects before the intermediate dotnet process
        // has registered the event handlers to handle the signals the tests will generate.
        Console.CancelKeyPress += HandleCancelKeyPress;
    }

    /// <summary>
    ///  Call to notify the reaper that the process has started.
    /// </summary>
    public virtual void NotifyProcessStarted() { }

    /// <summary>
    ///  Whether the reaper forwards SIGTERM to the target process, with a grace period before
    ///  escalating, when the current process exits after receiving SIGTERM.
    /// </summary>
    public virtual bool ForwardsSigTermOnProcessExit => false;

    public virtual void TerminateProcess()
    {
#if NET
        _process.Kill(entireProcessTree: true);
#else
        _process.Kill();
#endif
    }

    public virtual void Dispose()
    {
        Console.CancelKeyPress -= HandleCancelKeyPress;
    }

    internal static void ForwardSigTermAndTerminate(IEnumerable<Process> processes)
    {
#if !TARGET_WINDOWS && NET
        var activeProcesses = new List<Process>();
        foreach (Process process in processes)
        {
            try
            {
                if (!process.HasExited)
                {
                    activeProcesses.Add(process);
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
            {
                Reporter.Verbose.WriteLine($"Exception checking child process state during SIGTERM forwarding:\n{ex}");
            }
        }

        var signaledProcesses = new HashSet<Process>();

        foreach (Process process in activeProcesses)
        {
            try
            {
                if (process.Signal(PosixSignal.SIGTERM))
                {
                    signaledProcesses.Add(process);
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
            {
                Reporter.Verbose.WriteLine($"Exception forwarding SIGTERM to child process:\n{ex}");
            }
        }

        Stopwatch stopwatch = Stopwatch.StartNew();
        foreach (Process process in activeProcesses)
        {
            if (signaledProcesses.Contains(process))
            {
                TimeSpan remaining = s_forcefulSigTermGracePeriod - stopwatch.Elapsed;
                if (remaining > TimeSpan.Zero)
                {
                    try
                    {
                        if (process.WaitForExit((int)Math.Ceiling(remaining.TotalMilliseconds)))
                        {
                            continue;
                        }
                    }
                    catch (InvalidOperationException ex)
                    {
                        Reporter.Verbose.WriteLine($"Exception waiting for child process after SIGTERM:\n{ex}");
                        continue;
                    }
                }
            }

            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
            {
                Reporter.Verbose.WriteLine($"Exception killing child process after SIGTERM grace period:\n{ex}");
            }
        }
#else
        foreach (Process process in processes)
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill();
                }
            }
            catch (InvalidOperationException ex)
            {
                Reporter.Verbose.WriteLine($"Exception killing child process:\n{ex}");
            }
        }
#endif
    }

    private void HandleCancelKeyPress(object? sender, ConsoleCancelEventArgs e)
    {
        // Ignore SIGINT/SIGQUIT so that the process can handle the signal
        e.Cancel = true;

        // For WinExe apps (WinForms, WPF, MAUI) that don't respond to Ctrl+C,
        // CloseMainWindow() posts WM_CLOSE to gracefully shut them down.
        // For console apps this is a no-op (returns false) since they have no main window.
        try
        {
            _process.CloseMainWindow();
        }
        catch (InvalidOperationException)
        {
            // The process hasn't started yet or has already exited; nothing to signal
        }
    }
}
