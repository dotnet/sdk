// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

// Clones a real repository and compares every replayed build with dotnet build, byte for byte.
internal sealed class ReplayCheck(string[] tool, string root, string project, string cache)
{
    private readonly string _entry = Path.Combine(root, project);

    public static int Run(string[] tool, string repository, string project)
    {
        string scratch = Path.Combine(tool[2], "replay"), root = Path.Combine(scratch, "work");
        Directory.CreateDirectory(scratch);
        Start("git", ["clone", "-q", repository, root]);
        var check = new ReplayCheck(tool, root, project, Path.Combine(scratch, "cache"));
        return check.All();
    }

    private int All()
    {
        // The packages must be there first, or the first build would be timed with its downloads.
        Build(stock: true);
        string file = Directory.EnumerateFiles(Path.GetDirectoryName(_entry)!, "*.cs", SearchOption.AllDirectories)
            .First(f => !f.Contains("/obj/") && !f.Contains("/bin/") && File.ReadAllText(f).Contains("public "));
        string original = File.ReadAllText(file);
        int failed = 0;
        Case("record", replayed: false, () => { });
        Case("nothing changed", replayed: true, () => { });
        Case("new public class", replayed: true, () => File.WriteAllText(file, original + "\n#pragma warning disable\npublic static class AddedByReplayCheck { public static int F() => 42; }\n"));
        Case("compile error", replayed: true, () => File.WriteAllText(file, original + "\nbroken\n"), fails: true);
        Case("edit undone", replayed: true, () => File.WriteAllText(file, original));
        Case("project edit", replayed: false, () => File.WriteAllText(_entry, File.ReadAllText(_entry).Replace("</Project>", "<PropertyGroup><Product>Changed</Product></PropertyGroup></Project>")));
        Case("after a project edit", replayed: true, () => { });

        // A normal build afterwards must have nothing to do.
        var before = Outputs().ToDictionary(f => f, File.GetLastWriteTimeUtc);
        Build(stock: true);
        string[] again = [.. Outputs().Where(f => Path.GetExtension(f) is ".dll" or ".pdb" && (!before.TryGetValue(f, out var time) || time != File.GetLastWriteTimeUtc(f)))];
        Report("dotnet build afterwards", again.Length == 0, $"{again.Length} assemblies rewritten {string.Join(' ', again.Take(3))}");
        Console.WriteLine($"failed {failed}");
        return failed;

        void Case(string name, bool replayed, Action change, bool fails = false)
        {
            change();
            Clean();
            var (expectedExit, expectedOutput, stock) = Build(stock: true);
            var expected = Snapshot();
            Clean();
            var (exit, output, time) = Build(stock: false);
            var actual = Snapshot();
            string[] different = expectedExit != 0 ? [] : [.. expected.Keys.Union(actual.Keys).Where(f => !f.EndsWith(".assets.cache") && !f.EndsWith(".AssemblyReference.cache"))
                .Where(f => !expected.TryGetValue(f, out var a) || !actual.TryGetValue(f, out var b) || !a.AsSpan().SequenceEqual(b)).Select(f => Path.GetRelativePath(root, f))];
            bool messages = Diagnostics(expectedOutput).SequenceEqual(Diagnostics(output));
            bool ok = exit == expectedExit && fails == (exit != 0) && different.Length == 0 && messages && output.Contains("using dotnet build") != replayed && !output.Contains("not recorded");
            string notes = string.Join("; ", output.Split('\n').Where(l => l.StartsWith("replay: ")));
            Report(name, ok, $"{expected.Count} files, {different.Length} different {string.Join(' ', different.Take(4))}, exit {exit} and {expectedExit}, messages {(messages ? "same" : "DIFFERENT")}, dotnet build {stock:F0} ms, replay {time:F0} ms, {notes}");
        }

        void Report(string name, bool ok, string detail)
        {
            failed += ok ? 0 : 1;
            Console.WriteLine($"{(ok ? "ok" : "FAILED")}: {name}: {detail}");
        }
    }

    private static string[] Diagnostics(string output) => [.. Regex.Matches(output, @"(?m)^\s*(.*?\(\d+,\d+\): (?:error|warning) \w+: .*?)(?: \[.*\])?\s*$").Select(m => m.Groups[1].Value).Distinct().Order(StringComparer.Ordinal)];

    private IEnumerable<string> Outputs() => Directory.EnumerateFiles(root, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }).Where(f => !f.StartsWith(root + "/.git/"));

    private Dictionary<string, byte[]> Snapshot() => Outputs().ToDictionary(f => f, File.ReadAllBytes);

    private void Clean() => Start("git", ["-C", root, "clean", "-qxdf"]);

    private (int Exit, string Output, double Time) Build(bool stock)
    {
        if (stock)
        {
            // A compiler server of its own, so that no build starts with a warm one.
            string id = "replay-" + Guid.NewGuid().ToString("N");
            var result = Start(Path.GetFullPath(Path.Combine(tool[0], "..", "..", "dotnet")), ["build", _entry, "--tl:off", "-v:q", "-nr:false", "-p:SharedCompilationId=" + id]);
            foreach (string process in Directory.EnumerateDirectories("/proc").Where(d => int.TryParse(Path.GetFileName(d), out _)))
            {
                try
                {
                    if (File.ReadAllText(Path.Combine(process, "cmdline")).Contains(id))
                    {
                        Process.GetProcessById(int.Parse(Path.GetFileName(process))).Kill();
                    }
                }
                catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException or InvalidOperationException)
                {
                }
            }
            return result;
        }
        string assembly = typeof(ReplayCheck).Assembly.Location, host = Path.Combine(tool[0], "Roslyn", "bincore", "VBCSCompiler");
        return Start(Path.GetFullPath(Path.Combine(tool[0], "..", "..", "dotnet")),
            ["exec", "--runtimeconfig", host + ".runtimeconfig.json", "--depsfile", host + ".deps.json", assembly, tool[0], tool[1], Path.Combine(tool[2], "replay", "tool"), "replay", _entry], cache);
    }

    private static (int Exit, string Output, double Time) Start(string file, string[] arguments, string? cache = null)
    {
        var info = new ProcessStartInfo(file, arguments) { RedirectStandardOutput = true };
        ShapeBuild.Environment(info);
        info.Environment["SHAPES_CACHE"] = cache;
        long start = Stopwatch.GetTimestamp();
        using var process = Process.Start(info)!;
        string output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, output, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
    }
}
