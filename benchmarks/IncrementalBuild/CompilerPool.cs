// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace IncrementalBuild;

internal sealed class CompilerPool
{
    private readonly ParallelOptions _options;

    public CompilerPool(int workers)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(workers);
        _options = new() { MaxDegreeOfParallelism = workers };
    }

    // The caller schedules independent projects and promotes references only
    // after the entire batch succeeds.
    public int[] Compile(IReadOnlyList<(string Project, string Response)> batch)
    {
        int[] results = new int[batch.Count];
        Parallel.For(0, batch.Count, _options, i =>
        {
            (string project, string response) = batch[i];
            try
            {
                results[i] = new CompilerHost(project).Compile(response);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"{project}: {e.Message}");
                results[i] = 1;
            }
        });
        return results;
    }
}
