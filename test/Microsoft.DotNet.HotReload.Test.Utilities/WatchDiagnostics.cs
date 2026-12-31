// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.Versioning;
using System.Text.RegularExpressions;

namespace Microsoft.DotNet.Watch.UnitTests;

/// <summary>
/// Captures machine state that explains why a watched build or launch stalls on Windows, such as a file lock held by
/// an unknown owner (https://github.com/dotnet/sdk/issues/40074). Diagnostics are logged only; they never affect the outcome.
/// </summary>
internal static partial class WatchDiagnostics
{
    private static readonly TimeSpan s_captureLimit = TimeSpan.FromSeconds(60);

    // Lists the watched process tree and every process that belongs to the test directory, so that an orphaned, suspended,
    // or terminating process holding a file is identified even when Restart Manager attributes the lock to "System (4)".
    // Then reports the antivirus configuration and file system filter drivers, which own kernel-mode handles. Listing filter
    // drivers requires elevation.
    private const string Script = """
        $ErrorActionPreference = 'Continue'
        $ProgressPreference = 'SilentlyContinue'
        $dir = $env:WATCH_DIAGNOSTICS_DIRECTORY
        $locked = $env:WATCH_DIAGNOSTICS_LOCKED_FILE
        $rootId = [int]$env:WATCH_DIAGNOSTICS_ROOT_PROCESS_ID
        $lockedName = if ($locked) { [IO.Path]::GetFileName($locked) } else { $null }
        $(if ($rootId -gt 0) { "Processes descending from PID $rootId, " } else { 'Processes ' }) + "started from or referencing '$dir'" + $(if ($lockedName) { " or named '$lockedName'" }) + ':'
        $all = @(Get-CimInstance Win32_Process)
        $selected = [ordered]@{}
        foreach ($p in $all) {
            if (($rootId -gt 0 -and $p.ProcessId -eq $rootId) -or
                ($p.ExecutablePath -and $p.ExecutablePath.StartsWith($dir, [StringComparison]::OrdinalIgnoreCase)) -or
                ($p.CommandLine -and $p.CommandLine.IndexOf($dir, [StringComparison]::OrdinalIgnoreCase) -ge 0) -or
                ($lockedName -and $p.Name -ieq $lockedName)) { $selected[$p.ProcessId] = $p }
        }
        $queue = [Collections.Generic.Queue[object]]::new()
        $children = @{}
        foreach ($p in $all) { if (-not $children.ContainsKey($p.ParentProcessId)) { $children[$p.ParentProcessId] = @() }; $children[$p.ParentProcessId] += $p }
        if ($rootId -gt 0) { $all | Where-Object { $_.ProcessId -eq $rootId } | ForEach-Object { $queue.Enqueue($_) } }
        while ($queue.Count -gt 0) {
            $parent = $queue.Dequeue()
            foreach ($child in @($children[$parent.ProcessId]) | Where-Object { $_ -and $_.CreationDate -ge $parent.CreationDate }) {
                if (-not $selected.Contains($child.ProcessId)) { $selected[$child.ProcessId] = $child }
                $queue.Enqueue($child)
            }
        }
        $processes = @($selected.Values)
        if ($processes.Count -eq 0) { '  <none>' }
        foreach ($p in $processes) {
            $threads = @(Get-CimInstance Win32_Thread -Filter "ProcessHandle='$($p.ProcessId)'")
            $suspended = @($threads | Where-Object { $_.ThreadWaitReason -eq 5 }).Count
            $commandLine = if ($p.CommandLine -and $p.CommandLine.Length -gt 400) { $p.CommandLine.Substring(0, 400) + '...' } else { $p.CommandLine }
            '  PID {0}, parent {1}, started {2:O}, threads {3}, suspended {4}: {5}' -f $p.ProcessId, $p.ParentProcessId, $p.CreationDate.ToUniversalTime(), $threads.Count, $suspended, $commandLine
        }
        if ($locked -and $env:WATCH_DIAGNOSTICS_PROBE_LOCKED_FILE -eq '1') {
            try { [IO.File]::Open($locked, 'Open', 'Write', 'ReadWrite, Delete').Dispose(); "Locked file is now writable: $locked" }
            catch { "Locked file is still not writable: $($_.Exception.Message)" }
        }
        'Microsoft Defender:'
        try { (Get-MpComputerStatus | Select-Object AMRunningMode, AMProductVersion, RealTimeProtectionEnabled, OnAccessProtectionEnabled, BehaviorMonitorEnabled | Format-List | Out-String -Width 300).Trim() }
        catch { "  status unavailable: $($_.Exception.Message)" }
        try { (Get-MpPreference | Select-Object CloudBlockLevel, CloudExtendedTimeout, MAPSReporting, ExclusionPath | Format-List | Out-String -Width 300).Trim() }
        catch { "  preferences unavailable: $($_.Exception.Message)" }
        'File system filter drivers:'
        (fltmc filters 2>&1 | Out-String -Width 300).Trim()
        """;

    [GeneratedRegex(@"The process cannot access the file '(?<path>[^']+)' because it is being used by another process")]
    private static partial Regex LockedFilePattern();

    [GeneratedRegex(@"Terminating process \d+ \(Kill\)")]
    private static partial Regex ForcedTerminationPattern();

    /// <summary>
    /// Returns true if <paramref name="line"/> reports that dotnet watch force-killed a process because it did not exit
    /// gracefully, which is when a half-started application or a lingering file lock is observable.
    /// </summary>
    public static bool IsForcedTermination(string line)
        => ForcedTerminationPattern().IsMatch(line);

    /// <summary>
    /// Returns the path of the file that <paramref name="line"/> reports as locked by another process, such as an
    /// MSBuild copy failure (MSB3026, MSB3027, MSB3021).
    /// </summary>
    public static string? TryGetLockedFilePath(string line)
        => LockedFilePattern().Match(line) is { Success: true } match ? match.Groups["path"].Value : null;

    /// <summary>
    /// Returns the lock owners that Restart Manager reports for <paramref name="path"/>, formatted like MSBuild's
    /// "The file is locked by" message. Kernel-mode handles are reported as "System (4)".
    /// </summary>
    [SupportedOSPlatform("windows")]
    public static string GetLockOwners(string path)
    {
        if (RmStartSession(out var session, 0, new StringBuilder(64)) != 0)
        {
            return "<Restart Manager unavailable>";
        }

        try
        {
            if (RmRegisterResources(session, 1, [path], 0, IntPtr.Zero, 0, null) != 0)
            {
                return "<Restart Manager unavailable>";
            }

            uint count = 0;
            uint reasons = 0;
            var result = RmGetList(session, out var needed, ref count, null, ref reasons);
            if (needed == 0)
            {
                return "";
            }

            var processes = new RM_PROCESS_INFO[needed];
            count = needed;
            result = RmGetList(session, out _, ref count, processes, ref reasons);
            return result == 0
                ? string.Join(", ", processes.Take((int)count).Select(p => $"{p.strAppName} ({p.Process.dwProcessId})"))
                : $"<Restart Manager error {result}>";
        }
        finally
        {
            _ = RmEndSession(session);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RM_UNIQUE_PROCESS
    {
        public int dwProcessId;
        public System.Runtime.InteropServices.ComTypes.FILETIME ProcessStartTime;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct RM_PROCESS_INFO
    {
        public RM_UNIQUE_PROCESS Process;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string strAppName;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string strServiceShortName;

        public int ApplicationType;
        public uint AppStatus;
        public uint TSSessionId;

        [MarshalAs(UnmanagedType.Bool)]
        public bool bRestartable;
    }

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmStartSession(out uint pSessionHandle, int dwSessionFlags, StringBuilder strSessionKey);

    [DllImport("rstrtmgr.dll")]
    private static extern int RmEndSession(uint pSessionHandle);

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmRegisterResources(uint pSessionHandle, uint nFiles, string[] rgsFilenames, uint nApplications, IntPtr rgApplications, uint nServices, string[]? rgsServiceNames);

    [DllImport("rstrtmgr.dll")]
    private static extern int RmGetList(uint dwSessionHandle, out uint pnProcInfoNeeded, ref uint pnProcInfo, [In, Out] RM_PROCESS_INFO[]? rgAffectedApps, ref uint lpdwRebootReasons);

    public static string Capture(string reason, string directory, string? lockedFile, bool probeLockedFile, int rootProcessId = 0)
    {
        var header = $"[DIAGNOSTICS {DateTime.UtcNow:O}] {reason}";

        if (!OperatingSystem.IsWindows())
        {
            return $"{header}{Environment.NewLine}Diagnostics are only captured on Windows.";
        }

        if (lockedFile != null)
        {
            header += $"{Environment.NewLine}Restart Manager lock owners: {GetLockOwners(lockedFile)}";
        }

        var startInfo = new ProcessStartInfo("powershell.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };

        startInfo.ArgumentList.Add("-NoProfile");
        startInfo.ArgumentList.Add("-NonInteractive");
        startInfo.ArgumentList.Add("-ExecutionPolicy");
        startInfo.ArgumentList.Add("Bypass");
        startInfo.ArgumentList.Add("-EncodedCommand");
        startInfo.ArgumentList.Add(Convert.ToBase64String(Encoding.Unicode.GetBytes(Script)));
        startInfo.Environment["WATCH_DIAGNOSTICS_DIRECTORY"] = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        startInfo.Environment["WATCH_DIAGNOSTICS_LOCKED_FILE"] = lockedFile ?? "";
        startInfo.Environment["WATCH_DIAGNOSTICS_PROBE_LOCKED_FILE"] = probeLockedFile ? "1" : "0";
        startInfo.Environment["WATCH_DIAGNOSTICS_ROOT_PROCESS_ID"] = rootProcessId.ToString(CultureInfo.InvariantCulture);

        using var process = Process.Start(startInfo)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();

        if (!process.WaitForExit(s_captureLimit))
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch
            {
            }

            return $"{header}{Environment.NewLine}Diagnostics did not complete within {s_captureLimit}.";
        }

        return $"{header}{Environment.NewLine}{output.Result.TrimEnd()}{Environment.NewLine}{error.Result.TrimEnd()}".TrimEnd();
    }
}
