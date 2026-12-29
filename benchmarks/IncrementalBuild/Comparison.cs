// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;

namespace IncrementalBuild;

internal static class Comparison
{
    private const string Header = "projects,round,case,wall_ms,driver_ms,compilers,copies";
    private const string ThroughRunHeader = Header + ",through_run_ms";
    private const string TaggedHeader = ThroughRunHeader + ",files,layout,variant,rounds,sdk";
    internal const string CurrentHeader = TaggedHeader + ",original_projects,migration_ms";
    internal static int ExpectedCopies(string edit, int projects, bool common) =>
        common || projects == 1 ? 2 : edit == "library" ? 4 : 2 * projects;
    private sealed record Work(int Files, string Layout, string Sdk, int OriginalProjects);
    private sealed record Sample(decimal Build, decimal? ThroughRun);
    private sealed record Summary(int N, Stats Build, Stats? ThroughRun);
    private sealed record Series(string Name, int Projects, string Edit, bool Cli, Sample Initial,
        Summary Noops, Summary Edits, Work? Workload, string? Variant);

    internal sealed record Stats(decimal Median, decimal P95)
    {
        public override string ToString() => $"{Median:0.#####} / {P95:0.#####}";
    }

    public static int Run(string[] args)
    {
        if (args.Length == 0)
        {
            Console.Error.WriteLine("Usage: IncrementalBuild report <results.csv> [more.csv ...]");
            return 2;
        }

        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        List<Series> series = [];
        foreach (string path in args)
        {
            try
            {
                string name = System.Net.WebUtility.HtmlEncode(Path.GetFileName(path))
                    .Replace("|", "&#124;").ReplaceLineEndings(" ");
                if (series.Any(s => s.Name == name))
                {
                    throw new InvalidDataException($"Duplicate variant '{name}'; use distinct CSV file names.");
                }
                series.Add(Read(name, File.ReadAllLines(path)));
            }
            catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException)
            {
                Console.Error.WriteLine($"{path}: {e.Message}");
                return 2;
            }
        }

        Report(series);
        return 0;
    }

    private static Series Read(string name, string[] lines)
    {
        bool migration = lines.FirstOrDefault() == CurrentHeader;
        bool current = migration || lines.FirstOrDefault() == TaggedHeader;
        bool throughRun = current || lines.FirstOrDefault() == ThroughRunHeader;
        if (!throughRun && lines.FirstOrDefault() != Header)
        {
            throw new InvalidDataException($"Line 1: expected {CurrentHeader} or a legacy lab header.");
        }

        int line = 1;
        int projects = 0;
        bool cli = false;
        string? edit = null;
        Work? workload = null;
        string? variant = null;
        string[]? metadata = null;
        int rounds = 0;
        Sample initial = Next(-1, "initial");
        List<Sample> noops = [], edits = [];
        for (int round = 0; round <= 1 || line < lines.Length; round++)
        {
            Sample noop = Next(round, "noop");
            Sample change = Next(round, edit);
            if (round > 0)
            {
                noops.Add(noop);
                edits.Add(change);
            }
        }
        if (current && noops.Count != rounds)
        {
            throw Error($"Expected {rounds} measured rounds; found {noops.Count}.");
        }
        return new(name, projects, edit!, cli, initial, Summarize(noops), Summarize(edits), workload, variant);

        Summary Summarize(List<Sample> samples) => new(samples.Count, Distribution(samples.Select(s => s.Build)),
            throughRun ? Distribution(samples.Select(s => s.ThroughRun!.Value)) : null);

        Sample Next(int round, string? expected)
        {
            line++;
            string request = $"round {round}, case {expected ?? "body, library, api or constant"}";
            if (line > lines.Length)
            {
                throw Error($"Truncated CSV: missing {request}.");
            }
            string[] fields = lines[line - 1].Split(',');
            int width = migration ? 15 : current ? 13 : throughRun ? 8 : 7;
            if (fields.Length != width)
            {
                throw Error($"Expected {width} fields for {request}, got {fields.Length}.");
            }
            if (round == -1)
            {
                projects = Count(fields[0], "projects");
                if (projects is 0 or 2)
                {
                    throw Error("Expected 1 or at least 3 projects.");
                }
                cli = fields[4].Length == 0;
                if (current)
                {
                    metadata = fields[8..];
                    int original = migration ? Count(fields[13], "original_projects") : projects;
                    workload = new(Count(fields[8], "files"), fields[9], fields[12], original);
                    variant = fields[10];
                    rounds = Count(fields[11], "rounds");
                    if (original < projects || (original > projects && projects < 3) ||
                        (migration && Time(fields[14], "migration_ms") > Time(fields[3], "wall_ms")) ||
                        workload.Files < Math.Max(1, original - 2) || workload.Layout is not ("common" or "default") ||
                        string.IsNullOrWhiteSpace(workload.Sdk) || (cli
                            ? variant is not ("mt" or "restore" or "default" or "fresh")
                            : variant is not ("journal-hosted" or "scan-hosted" or "journal-external" or "scan-external"
                                or "journal-hosted-parallel" or "scan-hosted-parallel")))
                    {
                        throw Error("Invalid workload, layout, SDK or variant.");
                    }
                }
            }
            else if (current && !fields.AsSpan(8).SequenceEqual(metadata))
            {
                throw Error("Workload metadata changed during the run.");
            }
            if (fields[0] != projects.ToString() || fields[1] != round.ToString() ||
                (expected == null ? fields[2] is not ("body" or "library" or "api" or "constant") : fields[2] != expected))
            {
                throw Error($"Expected {projects} projects, {request}.");
            }
            if (expected == null)
            {
                edit = fields[2];
            }

            decimal build = Time(fields[3], "wall_ms");
            decimal? total = throughRun ? Time(fields[7], "through_run_ms") : null;
            if (total < build)
            {
                throw Error("through_run_ms cannot be less than wall_ms.");
            }
            if (cli && fields[4].Length != 0)
            {
                throw Error("CLI rows must have an empty driver_ms.");
            }
            if (!cli && Time(fields[4], "driver_ms") > build + 0.001m)
            {
                throw Error("driver_ms exceeds wall_ms.");
            }
            if (cli || round == -1)
            {
                if (fields[5].Length != 0 || fields[6].Length != 0)
                {
                    throw Error("CLI and initial rows must have empty compilers and copies.");
                }
            }
            else
            {
                int compilers = fields[2] switch { "noop" => 0, "body" or "library" => 1, _ => projects };
                int copies = Count(fields[6], "copies");
                if (workload != null && (workload.Layout == "common" ? copies != 2 * compilers :
                    fields[2] is "body" or "library" && copies != ExpectedCopies(fields[2], projects, false)))
                {
                    throw Error($"Unexpected deployment count for {workload.Layout} layout.");
                }
                if (Count(fields[5], "compilers") != compilers || (compilers == 0 && copies != 0))
                {
                    throw Error($"Expected {compilers} compilers for {fields[2]} and no copies for no-ops.");
                }
            }
            return new(build, total);
        }

        InvalidDataException Error(string message) => new($"Line {line}: {message}");

        int Count(string field, string column) =>
            int.TryParse(field, NumberStyles.None, CultureInfo.InvariantCulture, out int value)
                ? value : throw Error($"Expected a nonnegative integer in {column}.");

        decimal Time(string field, string column) =>
            decimal.TryParse(field, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal value) &&
            value <= TimeSpan.MaxValue.Ticks / TimeSpan.TicksPerMillisecond && decimal.Round(value, 4) == value
                ? value : throw Error($"Expected nonnegative milliseconds (up to four decimal places) in {column}.");
    }

    internal static Stats Distribution(IEnumerable<decimal> values)
    {
        decimal[] sorted = values.Order().ToArray();
        int n = sorted.Length;
        return new((sorted[(n - 1) / 2] + sorted[n / 2]) / 2, sorted[(int)Math.Ceiling(.95m * n) - 1]);
    }

    private static void Report(List<Series> series)
    {
        Console.WriteLine("""
            # Incremental build lab

            ## First request (round -1, n=1)

            Session: cold driver and SDK Rebuild. Only the legacy seven-column timer excludes process launch.
            CLI fresh: initial build includes implicit restore. Other CLI controls are already primed.
            Project counts shown as input -> compiled indicate source migration, included in first use.
            Each CLI request starts a process. Shared caches and servers may already be warm.

            | Variant | Lifecycle | Layout | Projects | Edit | Build ms | Through app exit ms |
            |---|---|---|---:|---|---:|---:|
            """);
        foreach (Series s in series)
        {
            string projects = s.Workload is { } work && work.OriginalProjects != s.Projects
                ? $"{work.OriginalProjects} -> {s.Projects}" : s.Projects.ToString();
            Console.WriteLine($"| {s.Name} | {(s.Cli ? "CLI" : "Session")} {s.Variant} | {s.Workload?.Layout ?? "unknown"} | {projects} | {s.Edit} | " +
                $"{s.Initial.Build} | {s.Initial.ThroughRun?.ToString() ?? "—"} |");
        }

        Console.WriteLine("""

            ## Warm requests (positive rounds only)

            Median / nearest-rank p95 in ms. Round 0 is warmup. Through app exit includes the build
            and running and checking the app; — means unavailable or not applicable.

            | Variant | Projects | Case | n | Build | Through app exit | CLI baseline | Break-even build | Break-even through exit |
            |---|---:|---|---:|---:|---:|---|---:|---:|
            """);
        foreach (Series s in series)
        {
            Series? baseline = s.Cli ? null : series.FirstOrDefault(b => b.Cli &&
                b.Projects == s.Projects && b.Edit == s.Edit && s.Workload != null && b.Workload == s.Workload);
            Row($"noop ({s.Edit})", s.Noops, baseline?.Noops);
            Row(s.Edit, s.Edits, baseline?.Edits);

            void Row(string scenario, Summary warm, Summary? control)
            {
                string build = BreakEven(s.Initial.Build - baseline?.Initial.Build, warm.Build, control?.Build);
                string total = BreakEven(s.Initial.ThroughRun - baseline?.Initial.ThroughRun, warm.ThroughRun, control?.ThroughRun);
                Console.WriteLine($"| {s.Name} | {s.Projects} | {scenario} | {warm.N} | {warm.Build} | " +
                    $"{warm.ThroughRun?.ToString() ?? "—"} | {baseline?.Name ?? "—"} | {build} | {total} |");
            }
        }
        Console.WriteLine("""

            Break-even estimates warm requests of just that case, or none if there is no saving:
            `ceil(max(0, session initial − CLI initial) / (CLI median − session median))`.
            Uses the first CLI file matching project and file counts, edit class, SDK and layout.
            No automatic pairing for legacy CSVs lacking metadata. Neither warmup nor CLI priming is charged.
            Verify final parity and environment separately. Do not generalize across workloads or edit classes.
            """);
    }

    private static string BreakEven(decimal? extra, Stats? session, Stats? control)
    {
        if (extra == null || session == null || control == null)
        {
            return "—";
        }
        decimal saving = control.Median - session.Median;
        return saving > 0 ? Math.Ceiling(Math.Max(0, extra.Value) / saving).ToString() : "none";
    }
}
