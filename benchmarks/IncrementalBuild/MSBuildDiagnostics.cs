// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace IncrementalBuild;

internal static class MSBuildDiagnostics
{
    public static void Collect(Workload app, string directory)
    {
        directory = Path.GetFullPath(directory);
        app.Sdk("-mt");
        app.Verify();
        Profile noop = Measure("noop", expectedCompilers: 0);
        app.Edit(-12345);
        Profile body = Measure("body", expectedCompilers: 1);

        var summary = new
        {
            ProjectCount = app.Projects,
            Scope = "Instrumented dotnet build -mt --no-restore. CliWallMs excludes verification. " +
                "InclusiveMs sums rounded MSBuild PerformanceSummary rows; times are nonexclusive " +
                "and overlap across nesting and parallel work. Csc and Copy are included in Tasks. " +
                "Copy calls count task invocations, not files copied.",
            Noop = noop,
            Body = body
        };
        File.WriteAllText(Path.Combine(directory, "summary.json"),
            JsonSerializer.Serialize(summary, new JsonSerializerOptions { WriteIndented = true }));

        Profile Measure(string name, int expectedCompilers)
        {
            string prefix = Path.Combine(directory, name);
            string binlog = prefix + ".binlog";
            string profile = prefix + ".tsv";
            long start = Stopwatch.GetTimestamp();
            string output = app.Sdk("-mt", "--no-restore", "-clp:PerformanceSummary",
                $"-bl:{binlog};ProjectImports=None", $"-profileEvaluation:{profile}");
            double wallMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            File.WriteAllText(prefix + ".log", output);
            app.Verify();
            if (new FileInfo(binlog).Length == 0 || !File.ReadLines(profile).Skip(1).Any())
            {
                throw new InvalidDataException($"Missing MSBuild diagnostics for {name}.");
            }

            return Parse(app.Projects, name, output, wallMs, expectedCompilers);
        }
    }

    internal static Profile Parse(int projectCount, string name, string output, double wallMs, int expectedCompilers)
    {
        string[] lines = output.ReplaceLineEndings("\n").Split('\n');
        List<Row> evaluations = ReadRows(lines, "Project Evaluation");
        // Project rows have indented per-target breakdowns. Don't count those calls twice.
        List<Row> projects = ReadRows(lines, "Project").FindAll(row => row.Name.EndsWith(".csproj", StringComparison.Ordinal));
        List<Row> targets = ReadRows(lines, "Target");
        List<Row> tasks = ReadRows(lines, "Task");
        Totals csc = Total(tasks.Where(row => row.Name == "Csc"));
        Totals copy = Total(tasks.Where(row => row.Name == "Copy"));
        if (evaluations.Count != projectCount || projects.Count != projectCount ||
            csc.Calls != expectedCompilers || copy.Calls == 0)
        {
            throw new InvalidDataException($"Unexpected {name} profile: {evaluations.Count} evaluation rows, " +
                $"{projects.Count} project rows, {csc.Calls} Csc and {copy.Calls} Copy calls.");
        }
        return new Profile(wallMs, Total(evaluations), Total(projects), Total(targets), Total(tasks), csc, copy,
            targets, tasks);
    }

    internal sealed record Row(string Name, long Calls, long InclusiveMs);
    internal sealed record Totals(long Calls, long InclusiveMs);
    internal sealed record Profile(double CliWallMs, Totals ProjectEvaluations, Totals Projects, Totals Targets,
        Totals Tasks, Totals Csc, Totals Copy, List<Row> TargetRows, List<Row> TaskRows);

    private static Totals Total(IEnumerable<Row> rows) => new(rows.Sum(r => r.Calls), rows.Sum(r => r.InclusiveMs));

    private static List<Row> ReadRows(string[] lines, string section)
    {
        int header = Array.IndexOf(lines, section + " Performance Summary:");
        if (header < 0 || header + 1 >= lines.Length || string.IsNullOrWhiteSpace(lines[header + 1]))
        {
            throw new InvalidDataException($"Missing {section} performance summary. Set DOTNET_CLI_UI_LANGUAGE=en-US.");
        }

        List<Row> rows = [];
        for (int i = header + 1; i < lines.Length && !string.IsNullOrWhiteSpace(lines[i]); i++)
        {
            Match match = Regex.Match(lines[i], @"^\s*(\d+)\s+ms\s+(.+?)\s+(\d+)\s+calls\s*$");
            if (!match.Success)
            {
                throw new InvalidDataException($"Malformed {section} performance summary at line {i + 1}.");
            }
            rows.Add(new Row(match.Groups[2].Value, long.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture),
                long.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture)));
        }
        return rows;
    }
}
