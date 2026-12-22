// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Threading.Channels;
using Microsoft.NET.TestFramework.Utilities;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.DotNet.Watch.UnitTests
{
    internal sealed class AwaitableProcess : IAsyncDisposable
    {
        private static readonly TimeSpan s_localTimeout = TimeSpan.FromMinutes(10);

        // On Helix, fail a wait before the work item is killed, so that the failure is attributed to the waiting test
        // and the run still reports its results and diagnostics (https://github.com/dotnet/sdk/issues/40074).
        // The deadline is measured from the start of the test process rather than from the start of each wait,
        // because a wait that starts late in the run would otherwise outlive the work item. It also precedes the
        // hang dump, which test/HelixTasks/CreateHelixTestWorkItems.cs requests after 80% of the work item timeout
        // without test progress and which terminates the test process.
        private const double HelixDeadlineFraction = 0.75;
        private static readonly DateTime? s_helixDeadline = GetHelixDeadline();

        private readonly List<string> _lines = [];

        private CancellationTokenSource? _disposalCompletionSource = new();
        private int _remainingOutputStreams = 2;

        private readonly Channel<string> _outputChannel = Channel.CreateUnbounded<string>(new()
        {
            SingleReader = true,
            SingleWriter = false
        });

        public int Id { get; }
        public Process Process { get; }
        public DebugTestOutputLogger Logger { get; }

        private readonly Task _processExitAwaiter;
        private readonly string _diagnosticsDirectory;
        private readonly List<Task> _pendingDiagnostics = [];
        private string? _lockedFile;
        private int _forcedTerminationReported;

        /// <param name="diagnosticsDirectory">
        /// Directory whose processes are reported when the process stalls. Defaults to the working directory.
        /// </param>
        public AwaitableProcess(ProcessStartInfo processStartInfo, DebugTestOutputLogger logger, string? diagnosticsDirectory = null)
        {
            Logger = logger;
            _diagnosticsDirectory = diagnosticsDirectory is { Length: > 0 } ? diagnosticsDirectory
                : processStartInfo.WorkingDirectory is { Length: > 0 } workingDirectory ? workingDirectory
                : Environment.CurrentDirectory;

            if (!processStartInfo.UseShellExecute && !RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                var flags = File.GetUnixFileMode(processStartInfo.FileName);
                if (!flags.HasFlag(UnixFileMode.UserExecute))
                {
                    File.SetUnixFileMode(processStartInfo.FileName, flags | UnixFileMode.UserExecute);
                }
            }

            processStartInfo.RedirectStandardOutput = true;
            processStartInfo.RedirectStandardError = true;
            processStartInfo.RedirectStandardInput = true;
            processStartInfo.StandardOutputEncoding = Encoding.UTF8;
            processStartInfo.StandardErrorEncoding = Encoding.UTF8;
            processStartInfo.InheritedHandles ??= [];

            Process = new Process
            {
                EnableRaisingEvents = true,
                StartInfo = processStartInfo,
            };

            Process.OutputDataReceived += OnData;
            Process.ErrorDataReceived += OnData;

            Process.Start();

            Process.BeginErrorReadLine();
            Process.BeginOutputReadLine();

            try
            {
                Id = Process.Id;
            }
            catch
            {
            }

            _processExitAwaiter = WaitForProcessExitAsync();
        }

        public IEnumerable<string> Output
            => _lines;

        private static DateTime? GetHelixDeadline()
        {
            if (Environment.GetEnvironmentVariable("HELIX_WORK_ITEM_TIMEOUT") is not { } value)
            {
                return null;
            }

            using var currentProcess = Process.GetCurrentProcess();
            return currentProcess.StartTime.ToUniversalTime() + TimeSpan.Parse(value) * HelixDeadlineFraction;
        }

        public void ClearOutput()
            => _lines.Clear();

        public async Task WaitForProcessExitAsync()
        {
            await Process.WaitForExitStatusAsync();
            Logger.Log($"Process {Id} exited");
        }

        public async Task<string> GetRequiredOutputLineAsync(Predicate<string> selector)
        {
            var line = await GetOutputLineAsync(selector);

            // process terminated without producing required output
            Assert.IsNotNull(line);

            return line;
        }

        public async Task<string?> GetOutputLineAsync(Predicate<string> selector)
        {
            var disposalCompletionSource = _disposalCompletionSource;
            ObjectDisposedException.ThrowIf(disposalCompletionSource == null, this);

            using var timeoutCancellation = new CancellationTokenSource();
            if (!Debugger.IsAttached)
            {
                var timeout = s_helixDeadline is { } deadline ? deadline - DateTime.UtcNow : s_localTimeout;
                timeoutCancellation.CancelAfter(timeout > TimeSpan.Zero ? timeout : TimeSpan.Zero);
            }

            using var outputReadCancellation = CancellationTokenSource.CreateLinkedTokenSource(
                disposalCompletionSource.Token,
                timeoutCancellation.Token);

            try
            {
                while (await _outputChannel.Reader.WaitToReadAsync(outputReadCancellation.Token))
                {
                    while (_outputChannel.Reader.TryRead(out var line))
                    {
                        _lines.Add(line);
                        if (selector(line))
                        {
                            return line;
                        }
                    }
                }
            }
            catch (OperationCanceledException)
            {
                if (timeoutCancellation.Token.IsCancellationRequested)
                {
                    await Task.Run(() => LogDiagnostics("Output wait reached its deadline", probeLockedFile: true));

                    Assert.Fail(s_helixDeadline is { } deadline
                        ? $"Output not found before {deadline:O}, {HelixDeadlineFraction:P0} of the Helix work item timeout after the test process started"
                        : $"Output not found within {s_localTimeout}");
                }

                if (disposalCompletionSource.Token.IsCancellationRequested)
                {
                    Assert.Fail($"Test disposed while waiting for output");
                }
            }

            return null;
        }

        public Task WaitUntilOutputCompleted()
            => GetOutputLineAsync(_ => false);

        private void OnData(object sender, DataReceivedEventArgs args)
        {
            if (args.Data is null)
            {
                if (Interlocked.Decrement(ref _remainingOutputStreams) == 0)
                {
                    _outputChannel.Writer.TryComplete();
                }
                return;
            }

            var line = args.Data;
            if (line.StartsWith("\x1b]"))
            {
                // strip terminal logger progress indicators from line
                line = line.StripTerminalLoggerProgressIndicators();
            }

            Logger.WriteLine(line);

            // Capture the machine state while the file is still locked, because the build fails once its retries are
            // exhausted and the owner may be gone by the time the test fails.
            if (WatchDiagnostics.TryGetLockedFilePath(line) is { } lockedFile &&
                Interlocked.CompareExchange(ref _lockedFile, lockedFile, null) == null)
            {
                StartDiagnostics($"Output reports a locked file: {lockedFile}");
            }
            else if (WatchDiagnostics.IsForcedTermination(line) &&
                Interlocked.Exchange(ref _forcedTerminationReported, 1) == 0)
            {
                StartDiagnostics($"Forced termination: {line}");
            }

            Assert.IsTrue(_outputChannel.Writer.TryWrite(line));
        }

        private void StartDiagnostics(string reason)
        {
            lock (_pendingDiagnostics)
            {
                _pendingDiagnostics.Add(Task.Run(() => LogDiagnostics(reason, probeLockedFile: false)));
            }
        }

        private void LogDiagnostics(string reason, bool probeLockedFile)
        {
            try
            {
                Logger.WriteLine(WatchDiagnostics.Capture(reason, _diagnosticsDirectory, _lockedFile, probeLockedFile, Id));
            }
            catch (Exception e)
            {
                Logger.WriteLine($"Failed to capture diagnostics ({reason}): {e.Message}");
            }
        }

        public async ValueTask DisposeAsync()
        {
            var disposalCompletionSource = Interlocked.Exchange(ref _disposalCompletionSource, null);
            ObjectDisposedException.ThrowIf(disposalCompletionSource == null, this);
            disposalCompletionSource.Cancel();

            Process.ErrorDataReceived -= OnData;
            Process.OutputDataReceived -= OnData;

            // Let in-flight diagnostics describe the processes before they are killed below.
            Task[] pendingDiagnostics;
            lock (_pendingDiagnostics)
            {
                pendingDiagnostics = [.. _pendingDiagnostics];
            }

            await Task.WhenAll(pendingDiagnostics);

            // Close stdin before killing the process to unblock any pending stdin reads
            // (e.g. PhysicalConsole.ListenToStandardInputAsync on Linux where stdin reads
            // don't unblock on process kill).
            try
            {
                Process.StandardInput?.Close();
            }
            catch
            {
            }

            try
            {
                Process.CancelErrorRead();
            }
            catch
            {
            }

            try
            {
                Process.CancelOutputRead();
            }
            catch
            {
            }

            try
            {
                Logger.Log($"Killing process tree for process {Id}");
                Process.Kill(entireProcessTree: true);
                Logger.Log($"Killed process tree for process {Id}");
            }
            catch (Exception e)
            {
                Logger.Log($"Failed to kill process tree for process {Id}: {e}");
            }

            // ensure process has exited without allowing cleanup to hang indefinitely
            if (await Task.WhenAny(_processExitAwaiter, Task.Delay(TimeSpan.FromSeconds(30))) != _processExitAwaiter)
            {
                Logger.Log($"Process {Id} did not exit within 30 seconds after kill");
            }

            Process.Dispose();

        }
    }
}
