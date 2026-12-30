// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.ComponentModel;
using System.Runtime.InteropServices;

namespace IncrementalBuild;

internal static class ChildCpu
{
    // Linux LP64 struct rusage: two timevals followed by fourteen long counters.
    [StructLayout(LayoutKind.Sequential, Size = 18 * sizeof(long))]
    private struct Usage
    {
        public long UserSeconds, UserMicroseconds, SystemSeconds, SystemMicroseconds;
    }

    [DllImport("libc", SetLastError = true)]
    private static extern int getrusage(int who, out Usage usage);

    // The paired runner waits for exactly one child at a time. This excludes
    // the driver and long-lived servers, unlike sampling every dotnet process.
    public static double? Milliseconds()
    {
        if (!OperatingSystem.IsLinux() || !Environment.Is64BitProcess)
        {
            return null;
        }
        const int Children = -1;
        if (getrusage(Children, out Usage usage) != 0)
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        }
        return (usage.UserSeconds + usage.SystemSeconds) * 1000 +
            (usage.UserMicroseconds + usage.SystemMicroseconds) / 1000.0;
    }
}
