// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

// Counts why build shapes would refuse each project in a repository, using the
// same checks as a build. Nothing is built, so passing here is an upper bound:
// a build can still find a reason to stop.
internal static class Survey
{
    private sealed record Entry(string Repository, string Project, HashSet<string> Problems);

    public static int Run(string[] repositories)
    {
        List<Entry> entries = [];
        foreach (string argument in repositories)
        {
            string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(argument));
            string name = Path.GetFileName(root);
            foreach (string project in Directory.EnumerateFiles(root, "*.csproj", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
            {
                HashSet<string> problems = [];
                try
                {
                    ShapeGraph.Read(project, (kind, _) =>
                    {
                        // Directories are checked in parallel.
                        lock (problems)
                        {
                            problems.Add(kind);
                        }
                    });
                }
                catch (Exception e) when (NotRegularException.From(e) != null || e is System.Xml.XmlException or IOException)
                {
                    problems.Add("unreadable graph");
                }
                entries.Add(new(name, Path.GetRelativePath(root, project), problems));
            }
        }

        Console.WriteLine("repository,projects,accepted");
        foreach (var group in entries.GroupBy(e => e.Repository))
        {
            Console.WriteLine($"{group.Key},{group.Count()},{group.Count(e => e.Problems.Count == 0)}");
        }
        Console.WriteLine($"total,{entries.Count},{entries.Count(e => e.Problems.Count == 0)}");

        // Fixing the most common problem first shows how many must go before builds start to pass.
        Console.WriteLine("\nstep,problem,repositories,projects,accepted_once_fixed");
        HashSet<string> remaining = [.. entries.SelectMany(e => e.Problems)];
        for (int step = 1; remaining.Count > 0; step++)
        {
            string next = remaining.OrderByDescending(p => entries.Count(e => e.Problems.Contains(p))).ThenBy(p => p, StringComparer.Ordinal).First();
            remaining.Remove(next);
            var affected = entries.Where(e => e.Problems.Contains(next)).ToArray();
            Console.WriteLine($"{step},{next},{affected.Select(e => e.Repository).Distinct().Count()},{affected.Length},{entries.Count(e => !e.Problems.Overlaps(remaining))}");
        }
        return 0;
    }
}
