// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace IncrementalBuild;

internal static class BenchmarkGuard
{
    public static int Run(Func<int> benchmark)
    {
        using var gate = new Mutex(false, "IncrementalBuild.Lab.Benchmark",
            new NamedWaitHandleOptions { CurrentUserOnly = true, CurrentSessionOnly = false });
        try
        {
            if (!gate.WaitOne(0))
            {
                Console.Error.WriteLine("Another build lab benchmark is running. Run benchmarks one at a time.");
                return 1;
            }
        }
        catch (AbandonedMutexException)
        {
            // We own the mutex now. Recheck disk space even after a crashed benchmark.
            Console.Error.WriteLine("Previous benchmark exited unexpectedly. Check for leftover scratch files.");
        }

        try
        {
            CheckSpace();
            return benchmark();
        }
        catch (IOException e)
        {
            Console.Error.WriteLine(e.Message);
            return 1;
        }
        finally
        {
            gate.ReleaseMutex();
        }
    }

    public static void CheckSpace()
    {
        if (OperatingSystem.IsLinux())
        {
            // A virtual workspace can report much more space than its backing root filesystem.
            const long GiB = 1L << 30;
            long free = new DriveInfo("/").AvailableFreeSpace;
            if (free < 3 * GiB)
            {
                throw new IOException($"Stopping benchmark: {free / (double)GiB:F2} GiB free on /; need at least 3 GiB.");
            }
        }
    }
}
