// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Globalization;
#if NET
using System.IO.Pipes;
using System.Net.Sockets;
using System.Runtime.InteropServices;
#endif

namespace Microsoft.NET.TestFramework.Commands
{
    /// <summary>
    /// Bounds how long a <see cref="TestCommand"/> waits for its child process. When the limit expires, it records
    /// why the command is stuck, captures a dump of a managed child, kills the child's process tree and fails the
    /// test, instead of letting the whole Helix work item hang until the test host hang dump.
    /// </summary>
    /// <remarks>
    /// Diagnostics avoid starting new processes where possible, because the hangs this investigates
    /// (https://github.com/dotnet/sdk/issues/57241) include a test host whose <see cref="Process.Start()"/> calls
    /// never return. If the test host never observes the child's exit, the command stays blocked after the watchdog
    /// fires; the report written here then complements the test host hang dump.
    /// </remarks>
    internal sealed class CommandHangWatchdog : IDisposable
    {
        public const string TimeoutEnvironmentVariable = "DOTNET_SDK_TEST_COMMAND_TIMEOUT_MINUTES";

        // Leaves time to collect diagnostics well before the 48-minute Helix hang dump.
        internal static readonly TimeSpan DefaultTimeout = TimeSpan.FromMinutes(20);

        private const int Running = 0;
        private const int Completed = 1;
        private const int TimedOut = 2;

        private static readonly TimeSpan s_diagnosticStepTimeout = TimeSpan.FromSeconds(30);
        private static readonly TimeSpan s_dumpTimeout = TimeSpan.FromMinutes(3);

        private readonly string _display;
        private readonly TimeSpan _timeout;
        private readonly string _diagnosticsDirectory;
        private readonly bool _collectDump;
        private readonly ITestOutputHelper _log;
        private readonly Timer _timer;
        private readonly ManualResetEventSlim _diagnosticsCollected = new(initialState: false);
        private Process? _process;
        private int _state;

        internal CommandHangWatchdog(string display, TimeSpan timeout, string diagnosticsDirectory, bool collectDump, ITestOutputHelper log)
        {
            _display = display;
            _timeout = timeout;
            _diagnosticsDirectory = diagnosticsDirectory;
            _collectDump = collectDump;
            _log = log;
            _timer = new Timer(OnTimeout, state: null, timeout, Timeout.InfiniteTimeSpan);
        }

        public string? ReportPath { get; private set; }

        /// <summary>
        /// Gets the timeout configured through <see cref="TimeoutEnvironmentVariable"/>, or <see langword="null"/> when
        /// the watchdog is disabled (a value of zero or less, or a debugger attached to the test host).
        /// </summary>
        public static TimeSpan? GetConfiguredTimeout()
        {
            string? value = Environment.GetEnvironmentVariable(TimeoutEnvironmentVariable);
            if (!string.IsNullOrWhiteSpace(value) &&
                double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double minutes))
            {
                return minutes > 0 ? TimeSpan.FromMinutes(minutes) : null;
            }

            return Debugger.IsAttached ? null : DefaultTimeout;
        }

        public static CommandHangWatchdog? Start(string display, TimeSpan? timeout, string? diagnosticsDirectory, bool collectDump, ITestOutputHelper log)
        {
            if (timeout is not { } limit || limit <= TimeSpan.Zero)
            {
                return null;
            }

            diagnosticsDirectory ??= Environment.GetEnvironmentVariable("HELIX_WORKITEM_UPLOAD_ROOT")
                ?? Path.Combine(Path.GetTempPath(), "dotnet-sdk-test-command-hangs");

            return new CommandHangWatchdog(display, limit, diagnosticsDirectory, collectDump, log);
        }

        public void OnProcessStarted(Process process) => Volatile.Write(ref _process, process);

        /// <summary>
        /// Called after the command returns. Throws when the watchdog fired, so the test fails with the location of
        /// the diagnostics rather than with an unexplained exit code from the killed process.
        /// </summary>
        public void Complete()
        {
            if (Interlocked.CompareExchange(ref _state, Completed, Running) == Running)
            {
                _timer.Dispose();
                return;
            }

            _diagnosticsCollected.Wait();
            throw new TimeoutException(
                $"Command '{_display}' did not exit within {_timeout} and was terminated. Hang diagnostics: {ReportPath}");
        }

        public void Dispose()
        {
            Interlocked.CompareExchange(ref _state, Completed, Running);
            _timer.Dispose();
        }

        /// <summary>Runs the timeout handling immediately; for tests that cannot wait for the timer.</summary>
        internal void TriggerTimeout() => OnTimeout(state: null);

        private void OnTimeout(object? state)
        {
            if (Interlocked.CompareExchange(ref _state, TimedOut, Running) != Running)
            {
                return;
            }

            try
            {
                CollectDiagnosticsAndTerminate();
            }
            catch (Exception ex)
            {
                TryLog($"Collecting hang diagnostics for '{_display}' failed: {ex}");
            }
            finally
            {
                _diagnosticsCollected.Set();
            }
        }

        private void CollectDiagnosticsAndTerminate()
        {
            var report = new StringBuilder();
            int hostProcessId = GetCurrentProcessId();
            Process? process = Volatile.Read(ref _process);
            int? childProcessId = TryGetProcessId(process);
            string timestamp = DateTime.UtcNow.ToString("yyyyMMddTHHmmssfffZ", CultureInfo.InvariantCulture);

            report.AppendLine(_timeout == Timeout.InfiniteTimeSpan
                ? $"Hang diagnostics requested for: {_display}"
                : $"Command did not exit within {_timeout}: {_display}");
            report.AppendLine($"UTC time: {DateTime.UtcNow:O}");
            report.AppendLine($"Test host process ID: {hostProcessId}");

            List<int> descendants = [];
            if (childProcessId is not { } pid)
            {
                report.AppendLine(
                    "Child process: not started. Process.Start has not returned, so the test host is blocked inside " +
                    "process launch; the test host hang dump shows where.");
            }
            else
            {
                report.AppendLine($"Child process ID: {pid}");
                report.AppendLine($"Child state: {DescribeChildState(pid)}");
                report.AppendLine();
                report.AppendLine("Process tree:");
                descendants = AppendProcessTree(report, pid);
            }

            Directory.CreateDirectory(_diagnosticsDirectory);
            ReportPath = Path.Combine(
                _diagnosticsDirectory,
                $"command-hang-{hostProcessId}-{childProcessId?.ToString(CultureInfo.InvariantCulture) ?? "unstarted"}-{timestamp}.txt");

            // Write what is known before steps that can block, so the evidence survives if they do.
            File.WriteAllText(ReportPath, report.ToString());

            if (childProcessId is { } childId)
            {
                if (_collectDump)
                {
                    string dumpPath = Path.Combine(_diagnosticsDirectory, $"command-hang-{childId}-{timestamp}.dmp");
                    report.AppendLine();
                    report.AppendLine($"Child dump: {TryWriteDump(childId, dumpPath)}");
                }

                report.AppendLine();
                report.AppendLine($"Termination: {TerminateTree(process!, childId, descendants)}");
                File.WriteAllText(ReportPath, report.ToString());
            }

            TryLog(report.ToString());
            TryLog($"Hang diagnostics written to {ReportPath}");
        }

        private void TryLog(string message)
        {
            try
            {
                _log.WriteLine(message);
            }
            catch (Exception)
            {
                // The test output may already be closed; the report file holds the same information.
            }
        }

        private static int GetCurrentProcessId()
        {
#if NET
            return Environment.ProcessId;
#else
            using Process current = Process.GetCurrentProcess();
            return current.Id;
#endif
        }

        private static int? TryGetProcessId(Process? process)
        {
            try
            {
                return process?.Id;
            }
            catch (InvalidOperationException)
            {
                return null;
            }
        }

        /// <summary>
        /// Reports whether the child has exited without the test host observing it. Uses a non-reaping
        /// <c>waitid</c> so that the runtime can still collect the exit status itself.
        /// </summary>
        internal static string DescribeChildState(int pid)
        {
#if NET
            if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
            {
                string? linuxState = OperatingSystem.IsLinux() ? TryReadLinuxProcessStat(pid)?.State : null;
                string waitState = UnixNative.DescribeWaitState(pid);
                return linuxState is null ? waitState : $"{waitState} (/proc state '{linuxState}')";
            }
#endif
            try
            {
                using Process child = Process.GetProcessById(pid);
                return child.HasExited ? "exited" : "running";
            }
            catch (ArgumentException)
            {
                return "not found (exited and reaped)";
            }
        }

        /// <summary>
        /// Appends the child and its descendants to the report and returns the descendant process IDs.
        /// </summary>
        private static List<int> AppendProcessTree(StringBuilder report, int rootPid)
        {
            List<ProcessEntry>? processes = null;
#if NET
            if (OperatingSystem.IsLinux())
            {
                processes = ReadLinuxProcesses();
            }
            else if (OperatingSystem.IsMacOS())
            {
                processes = RunPs(report);
            }
#endif
            if (processes is null)
            {
                report.AppendLine("  (process tree is only collected on Linux and macOS)");
                return [];
            }

            List<int> descendants = [];
            var children = processes.ToLookup(p => p.ParentPid);
            var pending = new Queue<int>();
            pending.Enqueue(rootPid);
            var visited = new HashSet<int>();
            while (pending.Count > 0)
            {
                int pid = pending.Dequeue();
                if (!visited.Add(pid))
                {
                    continue;
                }

                if (pid != rootPid)
                {
                    descendants.Add(pid);
                }

                foreach (ProcessEntry child in children[pid])
                {
                    pending.Enqueue(child.Pid);
                }
            }

            foreach (ProcessEntry entry in processes.Where(p => visited.Contains(p.Pid)))
            {
                report.AppendLine($"  pid={entry.Pid} ppid={entry.ParentPid} state={entry.State} {entry.CommandLine}");
            }

            return descendants;
        }

        private static string TerminateTree(Process process, int pid, List<int> descendants)
        {
            try
            {
#if NET
                if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
                {
                    // Kill a snapshot of the tree one process at a time rather than with Process.Kill(entireProcessTree),
                    // which can hang on macOS (https://github.com/dotnet/runtime/issues/131944).
                    foreach (int descendant in descendants)
                    {
                        UnixNative.SendKill(descendant);
                    }

                    UnixNative.SendKill(pid);
                    return $"sent SIGKILL to {pid} and {descendants.Count} descendant(s)";
                }

                process.Kill(entireProcessTree: true);
#else
                process.Kill();
#endif
                return $"killed {pid}";
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                return $"failed: {ex.Message}";
            }
        }

        /// <summary>
        /// Asks the child's .NET runtime to write a dump of itself through its diagnostics server. Unlike a dump tool,
        /// this needs no new process in the test host.
        /// </summary>
        private static string TryWriteDump(int pid, string dumpPath)
        {
#if NET
            Task<string> dumpTask = Task.Run(() => DiagnosticsIpc.WriteDump(pid, dumpPath));
            if (!dumpTask.Wait(s_dumpTimeout))
            {
                return $"the child's diagnostics server did not finish within {s_dumpTimeout}";
            }

            return dumpTask.Result;
#else
            return "not supported on .NET Framework";
#endif
        }

        private readonly record struct ProcessEntry(int Pid, int ParentPid, string State, string CommandLine);

#if NET
        private static (int ParentPid, string State, string Command)? TryReadLinuxProcessStat(int pid)
        {
            string stat;
            try
            {
                stat = File.ReadAllText($"/proc/{pid}/stat");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return null;
            }

            // Format: "pid (comm) state ppid ...". comm can contain spaces and parentheses.
            int commStart = stat.IndexOf('(');
            int commEnd = stat.LastIndexOf(')');
            if (commStart < 0 || commEnd < commStart)
            {
                return null;
            }

            string[] fields = stat.Substring(commEnd + 2).Split(' ');
            if (fields.Length < 2 || !int.TryParse(fields[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int parentPid))
            {
                return null;
            }

            return (parentPid, fields[0], stat.Substring(commStart + 1, commEnd - commStart - 1));
        }

        private static List<ProcessEntry> ReadLinuxProcesses()
        {
            List<ProcessEntry> processes = [];
            foreach (string directory in Directory.EnumerateDirectories("/proc"))
            {
                if (!int.TryParse(Path.GetFileName(directory), NumberStyles.Integer, CultureInfo.InvariantCulture, out int pid) ||
                    TryReadLinuxProcessStat(pid) is not { } stat)
                {
                    continue;
                }

                string commandLine;
                try
                {
                    commandLine = File.ReadAllText($"/proc/{pid}/cmdline").Replace('\0', ' ').Trim();
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    commandLine = string.Empty;
                }

                processes.Add(new ProcessEntry(pid, stat.ParentPid, stat.State, commandLine.Length > 0 ? commandLine : $"[{stat.Command}]"));
            }

            return processes;
        }

        /// <summary>
        /// macOS has no /proc, so list processes with <c>ps</c>. Starting it can block when process launch is wedged
        /// in the test host, which is itself reported.
        /// </summary>
        private static List<ProcessEntry>? RunPs(StringBuilder report)
        {
            Task<string> psTask = Task.Run(() =>
            {
                var startInfo = new ProcessStartInfo("ps", "-A -o pid=,ppid=,stat=,etime=,command=")
                {
                    RedirectStandardOutput = true,
                    UseShellExecute = false,
                };

                using Process ps = Process.Start(startInfo)!;
                string output = ps.StandardOutput.ReadToEnd();
                ps.WaitForExit();
                return output;
            });

            if (!psTask.Wait(s_diagnosticStepTimeout))
            {
                report.AppendLine($"  'ps' did not complete within {s_diagnosticStepTimeout}; process launch appears to be blocked in the test host.");
                return null;
            }

            List<ProcessEntry> processes = [];
            foreach (string line in psTask.Result.Split('\n'))
            {
                string[] fields = line.Trim().Split((char[]?)null, 5, StringSplitOptions.RemoveEmptyEntries);
                if (fields.Length == 5 &&
                    int.TryParse(fields[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int pid) &&
                    int.TryParse(fields[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int parentPid))
                {
                    processes.Add(new ProcessEntry(pid, parentPid, fields[2], $"elapsed={fields[3]} {fields[4]}"));
                }
            }

            return processes;
        }

        private static class UnixNative
        {
            private const int P_PID = 1;
            private const int WNOHANG = 1;
            private const int WEXITED = 4;
            private const int CLD_EXITED = 1;
            private const int CLD_DUMPED = 3;
            private const int ECHILD = 10;
            private const int SIGKILL = 9;

            public static string DescribeWaitState(int pid)
            {
                // siginfo_t is at most 128 bytes on Linux and macOS; si_code follows si_signo and si_errno.
                byte[] info = new byte[128];
                int noWait = OperatingSystem.IsMacOS() ? 0x20 : 0x01000000;
                int siPidOffset = OperatingSystem.IsMacOS() ? 12 : 16;

                int result = OperatingSystem.IsMacOS()
                    ? WaitIdMac(P_PID, (uint)pid, info, WEXITED | WNOHANG | noWait)
                    : WaitIdLinux(P_PID, (uint)pid, info, WEXITED | WNOHANG | noWait);

                if (result != 0)
                {
                    int errno = Marshal.GetLastPInvokeError();
                    return errno == ECHILD
                        ? "already reaped, or not a child of the test host"
                        : $"waitid failed with errno {errno}";
                }

                int siCode = BitConverter.ToInt32(info, 8);
                int siPid = BitConverter.ToInt32(info, siPidOffset);
                if (siPid == pid && siCode is >= CLD_EXITED and <= CLD_DUMPED)
                {
                    return "EXITED BUT NOT REAPED (zombie): the child finished, but the test host never observed its exit";
                }

                return "running (has not exited)";
            }

            public static void SendKill(int pid)
            {
                if ((OperatingSystem.IsMacOS() ? KillMac(pid, SIGKILL) : KillLinux(pid, SIGKILL)) != 0)
                {
                    int errno = Marshal.GetLastPInvokeError();
                    const int ESRCH = 3;
                    if (errno != ESRCH)
                    {
                        throw new System.ComponentModel.Win32Exception(errno);
                    }
                }
            }

            [DllImport("libc", EntryPoint = "waitid", SetLastError = true)]
            private static extern int WaitIdLinux(int idtype, uint id, byte[] infop, int options);

            [DllImport("libSystem.dylib", EntryPoint = "waitid", SetLastError = true)]
            private static extern int WaitIdMac(int idtype, uint id, byte[] infop, int options);

            [DllImport("libc", EntryPoint = "kill", SetLastError = true)]
            private static extern int KillLinux(int pid, int signal);

            [DllImport("libSystem.dylib", EntryPoint = "kill", SetLastError = true)]
            private static extern int KillMac(int pid, int signal);
        }

        /// <summary>
        /// Minimal client for the runtime diagnostics IPC protocol's dump command
        /// (https://github.com/dotnet/diagnostics/blob/main/documentation/design-docs/ipc-protocol.md).
        /// </summary>
        internal static class DiagnosticsIpc
        {
            private const byte DumpCommandSet = 0x01;
            private const byte GenerateCoreDumpCommand = 0x01;
            private const byte ServerCommandSet = 0xFF;
            private const byte ServerOkResponse = 0x00;
            private const uint DumpTypeWithHeap = 2;
            private const int HeaderSize = 20;
            private static readonly byte[] s_magic = Encoding.ASCII.GetBytes("DOTNET_IPC_V1\0");

            public static string WriteDump(int pid, string dumpPath)
            {
                Stream? stream;
                try
                {
                    stream = Connect(pid);
                }
                catch (Exception ex) when (ex is IOException or SocketException or TimeoutException or UnauthorizedAccessException)
                {
                    return $"could not connect to the child's diagnostics server: {ex.Message}";
                }

                if (stream is null)
                {
                    return "no diagnostics server found; the child is not a .NET process or has diagnostics disabled";
                }

                using (stream)
                {
                    stream.Write(CreateRequest(dumpPath));
                    stream.Flush();

                    byte[] header = new byte[HeaderSize];
                    stream.ReadExactly(header);
                    int payloadSize = BitConverter.ToUInt16(header, 14) - HeaderSize;
                    byte[] payload = new byte[Math.Max(payloadSize, 0)];
                    stream.ReadExactly(payload);

                    if (header[16] == ServerCommandSet && header[17] == ServerOkResponse)
                    {
                        return dumpPath;
                    }

                    string hresult = payload.Length >= 4 ? $"0x{BitConverter.ToUInt32(payload, 0):X8}" : "unknown";
                    return $"the child's diagnostics server returned error {hresult}";
                }
            }

            internal static byte[] CreateRequest(string dumpPath)
            {
                byte[] path = Encoding.Unicode.GetBytes(dumpPath + "\0");
                using var buffer = new MemoryStream();
                using var writer = new BinaryWriter(buffer);
                writer.Write(s_magic);
                writer.Write((ushort)(HeaderSize + sizeof(uint) + path.Length + sizeof(uint) + sizeof(uint)));
                writer.Write(DumpCommandSet);
                writer.Write(GenerateCoreDumpCommand);
                writer.Write((ushort)0);
                writer.Write((uint)(path.Length / sizeof(char)));
                writer.Write(path);
                writer.Write(DumpTypeWithHeap);
                writer.Write(0u);
                writer.Flush();
                return buffer.ToArray();
            }

            private static Stream? Connect(int pid)
            {
                if (OperatingSystem.IsWindows())
                {
                    var pipe = new NamedPipeClientStream(".", $"dotnet-diagnostic-{pid}", PipeDirection.InOut);
                    try
                    {
                        pipe.Connect((int)s_diagnosticStepTimeout.TotalMilliseconds);
                        return pipe;
                    }
                    catch (TimeoutException)
                    {
                        pipe.Dispose();
                        return null;
                    }
                }

                string? socketPath = Directory
                    .EnumerateFiles(Path.GetTempPath(), $"dotnet-diagnostic-{pid}-*-socket")
                    .OrderByDescending(File.GetLastWriteTimeUtc)
                    .FirstOrDefault();
                if (socketPath is null)
                {
                    return null;
                }

                var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                try
                {
                    socket.Connect(new UnixDomainSocketEndPoint(socketPath));
                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }
            }
        }
#endif
    }
}
