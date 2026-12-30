// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Build.Framework;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CommandLine;
using Microsoft.CodeAnalysis.CompilerServer;

// Notes what an ordinary build did: every compiler call, task, import and warning.
public sealed class BuildRecorder : ILogger
{
    private static readonly Regex s_copy = new("""^(?:Copying file from|Copying reference assembly from|Creating hard link to copy) ["'](.+?)["'] to ["'](.+?)["']\.?$""");
    private readonly List<string> _lines = [];
    public string? Parameters { get; set; }
    public LoggerVerbosity Verbosity { get; set; }

    public void Initialize(IEventSource source) => source.AnyEventRaised += (_, e) =>
    {
        string[]? line = e switch
        {
            EnvironmentVariableReadEventArgs read => ["environment", read.EnvironmentVariableName],
            TaskStartedEventArgs task => ["task", task.TaskName, task.TaskAssemblyLocation ?? "", task.ProjectFile ?? ""],
            TaskCommandLineEventArgs command => ["command", command.TaskName, command.ProjectFile ?? "", command.CommandLine ?? ""],
            ProjectImportedEventArgs { ImportedProjectFile: { } file } => ["import", file],
            BuildErrorEventArgs => ["error"],
            BuildMessageEventArgs message when s_copy.Match(message.Message ?? "") is { Success: true } copy => ["copy", copy.Groups[1].Value, copy.Groups[2].Value, message.ProjectFile ?? ""],
            BuildWarningEventArgs warning => ["warning", warning.Code ?? "", warning.SenderName ?? "",
                $"{warning.File}({warning.LineNumber},{warning.ColumnNumber}): warning {warning.Code}: {warning.Message} [{warning.ProjectFile}]"],
            _ => null
        };
        if (line != null)
        {
            lock (_lines)
            {
                _lines.Add(JsonSerializer.Serialize(line));
            }
        }
    };

    public void Shutdown() => File.WriteAllLines(Parameters!, _lines.Distinct());
}

// Runs the real build once and remembers what it did. While nothing but the contents of
// C# files changes, later builds write the same files and only run the compiler.
internal static class Replay
{
    private const string LockName = ".replay.lock";

    // What each of these reads is either in the key or written by the compiler and only copied.
    private static readonly HashSet<string> s_tasks =
    [
        // MSBuild
        "AssignCulture", "AssignLinkMetadata", "AssignProjectConfiguration", "AssignTargetPath", "CallTarget", "ConvertToAbsolutePath", "Copy", "CreateCSharpManifestResourceName",
        "Csc", "Delete", "Error", "FindAppConfigFile", "FindUnderPath", "GenerateResource", "GetFrameworkPath", "GetReferenceAssemblyPaths", "Hash", "MSBuild", "MSBuildInternalMessage",
        "MakeDir", "Message", "ReadLinesFromFile", "RemoveDir", "RemoveDuplicates", "ResolveAssemblyReference", "Telemetry", "Touch", "Warning", "WriteCodeFragment", "WriteLinesToFile",
        // SDK
        "AddFacadesToReferences", "AllowEmptyTelemetry", "ApplyImplicitVersions", "CheckForDuplicateFrameworkReferences", "CheckForDuplicateItemMetadata", "CheckForDuplicateItems",
        "CheckForImplicitPackageReferenceOverrides", "CheckForTargetInAssetsFile", "CheckForUnsupportedWinMDReferences", "CheckIfPackageReferenceShouldBeFrameworkReference", "CreateAppHost",
        "CollatePackageDownloads", "CollectSDKReferencesDesignTime", "FilterResolvedFiles", "GenerateDepsFile", "GenerateGlobalUsings", "GenerateRuntimeConfigurationFiles", "GetAssemblyVersion",
        "GetNuGetShortFolderName", "GetPackageDirectory", "GetPackagesToPrune", "JoinItems", "ParseTargetManifests", "ProcessFrameworkReferences", "ResolveAppHosts", "ResolveFrameworkReferences",
        "ResolvePackageAssets", "ResolvePackageDependencies", "ResolvePackageFileConflicts", "ResolveReadyToRunCompilers", "ResolveRuntimePackAssets", "ResolveTargetingPackAssets",
        "SetGeneratedAppManifestMetadata", "ShowMissingWorkloads", "ShowPreviewMessage", "ValidateExecutableReferences", "NETSdkError", "NETSdkWarning", "NETSdkInformation",
        "GetDefaultPlatformTargetForNetFramework", "PickBestRid", "RunCsWinRTGenerator", "SelectRuntimeIdentifierSpecificItems", "ProduceContentAssets",
        // NuGet
        "CheckForDuplicateNuGetItemsTask", "GetCentralPackageVersionsForRestoreTask", "GetGlobalPropertyValueTask", "GetProjectTargetFrameworksTask", "GetReferenceNearestTargetFrameworkTask",
        "GetRestoreDotnetCliToolsTask", "GetRestoreFrameworkReferencesTask", "GetRestoreNuGetAuditSuppressionsTask", "GetRestorePackageDownloadsTask", "GetRestorePackageReferencesTask",
        "GetRestorePrunedPackageReferencesTask", "GetRestoreProjectReferencesTask", "GetRestoreProjectStyleTask", "GetRestoreSettingsTask", "GetRestoreSolutionProjectsTask", "RestoreTask",
        "WarnForInvalidProjectsTask", "GetProjectNearestTargetFramework", "GetNuGetAuditSuppressions", "NuGetMessageTask", "GetRestorePrunePackageReferencesTask",
        // Compiler outputs that these read are refused or only copied
        "CopyRefAssembly", "GetAssemblyIdentity", "ResolveKeySource", "SetRidAgnosticValueForProjects",
        // Source Link and Roslyn
        "LocateRepository", "GetUntrackedFiles", "GenerateSourceLinkFile", "GetSourceLinkUrl", "SourceLinkHasSingleProvider", "TranslateRepositoryUrls", "MapSourceRoots", "GenerateMSBuildEditorConfig",
    ];

    // These change without a file in the key changing, or read what a source file says.
    private static readonly Regex s_changing = new(@"System\.(DateTime|DateTimeOffset|Guid|Random)\]?::|\$\(Registry:|GetRegistryValue|System\.IO\.File(Info)?\]?::(Read|Open|Get)|<ReadLinesFromFile\b", RegexOptions.IgnoreCase);

    public sealed record Output(string Path, long Time, int Mode, string? Blob, string? CopyOf, bool Compiled);
    public sealed record Call(string Directory, string[] Arguments);
    public sealed record Recording(string Tree, long Start, long End, Output[] Outputs, Call[] Calls, string[] Messages, string[] Reads, Dictionary<string, string> Checked);

    public static int Run(string sdk, string targets, string scratch, string entry)
    {
        string dotnet = Path.GetFullPath(Path.Combine(sdk, "..", "..", "dotnet"));
        string cache = Path.Combine(Path.GetFullPath(System.Environment.GetEnvironmentVariable("SHAPES_CACHE") ?? throw new ArgumentException("Set SHAPES_CACHE.")), "replay");
        var clock = Stopwatch.StartNew();
        string? saved = null, reason;
        string tree = Path.GetDirectoryName(entry)!;
        for (string? up = tree; up != null; up = Path.GetDirectoryName(up))
        {
            if (Directory.Exists(Path.Combine(up, ".git")))
            {
                tree = up;
                break;
            }
        }
        try
        {
            Recover(tree);
            string key = Key(tree, sdk, targets, entry);
            saved = Path.Combine(cache, key);
            if (Find(saved, tree) is { } recording)
            {
                long found = clock.ElapsedMilliseconds;
                int exit = Play(recording, saved, tree, sdk);
                Console.WriteLine($"replay: {recording.Calls.Length} compiler calls, {recording.Outputs.Length} files, check {found}, play {clock.ElapsedMilliseconds - found}");
                return exit;
            }
            reason = "it has no recording of this tree";
        }
        catch (Exception e)
        {
            saved = null;
            reason = NotRegularException.From(e)?.Message ?? $"of an internal error: {e}";
        }

        Console.WriteLine($"replay: using dotnet build because {reason}");
        string log = Path.Combine(scratch, "record.txt");
        Directory.CreateDirectory(scratch);
        var before = saved == null ? [] : Files(tree).ToHashSet();
        long start = DateTime.UtcNow.Ticks;
        List<string> arguments = ["build", entry, "--tl:off", "-v:q", "-nr:false"];
        if (saved != null)
        {
            arguments.Add($"-logger:{nameof(BuildRecorder)},{typeof(Replay).Assembly.Location};{log}");
        }
        var info = new ProcessStartInfo(dotnet, arguments) { WorkingDirectory = Path.GetDirectoryName(entry) };
        ShapeBuild.Environment(info);
        using (var process = Process.Start(info)!)
        {
            process.WaitForExit();
            if (process.ExitCode != 0 || saved == null)
            {
                return process.ExitCode;
            }
        }
        try
        {
            clock.Restart();
            // The build itself must not have changed anything the key covers.
            var recording = Record(tree, log, dotnet, before, start, saved);
            if (Path.Combine(cache, Key(tree, sdk, targets, entry, recording.Outputs.Select(o => Path.Combine(tree, o.Path)).ToHashSet())) != saved)
            {
                throw new NotRegularException("the build changed its own inputs");
            }
            Verify(recording, saved + ".partial", saved, tree, sdk, scratch);
            Console.WriteLine($"replay: recorded {recording.Calls.Length} compiler calls and {recording.Outputs.Length} files in {clock.ElapsedMilliseconds}");
        }
        catch (Exception e)
        {
            Console.WriteLine($"replay: not recorded because {NotRegularException.From(e)?.Message ?? $"of an internal error: {e}"}");
        }
        finally
        {
            if (Directory.Exists(saved + ".partial"))
            {
                Directory.Delete(saved + ".partial", recursive: true);
            }
        }
        return 0;
    }

    private static IEnumerable<string> Files(string tree) => Directory.EnumerateFiles(tree, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 })
        .Where(f => !f.AsSpan(tree.Length).StartsWith("/.git/") && f != Path.Combine(tree, LockName));

    // Every file in the tree counts, except what C# files contain.
    private static string Key(string tree, string sdk, string targets, string entry, HashSet<string>? except = null)
    {
        string[] files = [.. Files(tree).Where(f => except?.Contains(f) != true).Order(StringComparer.Ordinal)];
        if (files.FirstOrDefault(f => File.ResolveLinkTarget(f, false) != null) is { } link)
        {
            throw new NotRegularException($"{link} is a link");
        }
        string[] hashes = new string[files.Length];
        Parallel.For(0, files.Length, i => hashes[i] = files[i].EndsWith(".cs") ? "" : Hash(files[i]));
        return ShapeCache.Surroundings(tree, sdk, targets, add =>
        {
            add("entry", $"{tree}\n{entry}");
            string exclude = Path.Combine(tree, ".git", "info", "exclude");
            add("exclude", File.Exists(exclude) ? File.ReadAllText(exclude) : "");
            for (int i = 0; i < files.Length; i++)
            {
                add(files[i], hashes[i]);
            }
            // Files above the tree can also change a build.
            for (string? up = Path.GetDirectoryName(tree); up != null; up = Path.GetDirectoryName(up))
            {
                foreach (string file in Directory.EnumerateFiles(up).Where(ShapeGraph.IsShared).Order(StringComparer.Ordinal))
                {
                    add(file, Hash(file));
                }
            }
        }) is var (key, commit) ? key + (commit == "" ? "" : "-" + commit[..12]) : "";
    }

    private static string Hash(string file)
    {
        using var stream = File.OpenRead(file);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    private static Recording? Find(string saved, string tree)
    {
        string manifest = Path.Combine(saved, "recording.json");
        if (!File.Exists(manifest))
        {
            return null;
        }
        var recording = JsonSerializer.Deserialize<Recording>(File.ReadAllText(manifest))!;
        bool current = recording.Checked.AsParallel().All(c => File.Exists(c.Key) && Hash(c.Key) == c.Value) && recording.Reads.SequenceEqual(Reads(recording.Reads.Select(r => r.Split('=')[0])));
        return current && !recording.Outputs.Any(o => Path.Exists(Path.Combine(tree, o.Path))) ? recording : null;
    }

    // Values that CI changes on every run only count when the build read them.
    private static string[] Reads(IEnumerable<string> names)
    {
        var values = ShapeCache.Variables().Where(v => ShapeCache.IsRun(v.Name)).ToDictionary(v => v.Name, v => v.Value, StringComparer.OrdinalIgnoreCase);
        return [.. names.Where(ShapeCache.IsRun).Distinct().Order(StringComparer.Ordinal).Select(n => $"{n}={(values.TryGetValue(n, out string? value) ? Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value))) : "")}")];
    }

    private static Recording Record(string tree, string log, string dotnet, HashSet<string> before, long start, string saved)
    {
        long end = DateTime.UtcNow.Ticks;
        string installed = Path.GetDirectoryName(dotnet) + "/";
        List<Call> calls = [];
        List<string> messages = [], reads = [];
        SortedSet<string> unknown = new(StringComparer.Ordinal);
        Dictionary<string, string> stamps = [], copies = [];
        foreach (string[] line in File.ReadLines(log).Select(l => JsonSerializer.Deserialize<string[]>(l)!))
        {
            switch (line)
            {
                case ["environment", var name]:
                    reads.Add(name);
                    break;
                case ["task", var name, var assembly, _] when !s_tasks.Contains(name[(name.LastIndexOf('.') + 1)..]) || !assembly.StartsWith(installed):
                    unknown.Add($"{name} from {assembly}");
                    break;
                case ["command", "Csc", var project, var command]:
                    calls.Add(new(Path.GetDirectoryName(project)!, Arguments(command)));
                    break;
                case ["command", var name, var project, _]:
                    throw new NotRegularException($"{name} runs a program in {project}");
                case ["import", var file] when !file.StartsWith(installed):
                    if (s_changing.IsMatch(File.ReadAllText(file)))
                    {
                        throw new NotRegularException($"{file} reads a changing value or a file");
                    }
                    Stamp(file);
                    break;
                case ["copy", var from, var to, var project]:
                    string origin = Path.GetDirectoryName(project) ?? tree;
                    copies[Path.GetFullPath(to, origin)] = Path.GetFullPath(from, origin);
                    break;
                case ["error"]:
                    throw new NotRegularException("the build reported an error");
                case ["warning", _, not "Csc", var text]:
                    messages.Add(text);
                    break;
            }
        }

        if (unknown.Count > 0)
        {
            throw new NotRegularException($"it doesn't know these tasks: {string.Join(", ", unknown)}");
        }

        HashSet<string> sources = [], compiled = [];
        List<string> references = [];
        foreach (var call in calls)
        {
            var parsed = Parse(call);
            foreach (var source in parsed.SourceFiles)
            {
                sources.Add(source.Path);
                if (!source.Path.StartsWith(tree + "/"))
                {
                    if (!InPackage(source.Path))
                    {
                        throw new NotRegularException($"{source.Path} is outside the repository");
                    }
                    Stamp(source.Path);
                }
            }
            compiled.UnionWith(Written(parsed, call));
            if (parsed.GeneratedFilesOutputDirectory != null || parsed.ErrorLogOptions != null)
            {
                throw new NotRegularException("the compiler writes generated files or a log");
            }
            string?[] inputs = [.. parsed.MetadataReferences.Select(r => r.Reference), .. parsed.AnalyzerReferences.Select(r => r.FilePath), .. parsed.AdditionalFiles.Select(f => f.Path),
                .. parsed.AnalyzerConfigPaths, .. parsed.EmbeddedFiles.Select(f => f.Path), parsed.CompilationOptions.CryptoKeyFile, parsed.Win32ResourceFile, parsed.Win32Icon, parsed.Win32Manifest, parsed.RuleSetPath, parsed.SourceLink, parsed.AppConfigPath];
            foreach (string file in inputs.Where(f => f != null).Select(f => Path.GetFullPath(f!, call.Directory)).Where(f => !f.StartsWith(installed) && File.Exists(f)))
            {
                Stamp(file);
            }
            // Resources aren't listed by path, so find them in the options.
            foreach (string option in call.Arguments.Where(a => a.StartsWith("/resource:") || a.StartsWith("/linkresource:")))
            {
                string file = Path.GetFullPath(option[(option.IndexOf(':') + 1)..].Split(',')[0].Trim('"'), call.Directory);
                if (!file.StartsWith(tree + "/"))
                {
                    Stamp(file);
                }
            }
            references.AddRange(parsed.MetadataReferences.Select(r => Path.GetFullPath(r.Reference, call.Directory)));
        }
        foreach (string file in before.Where(f => f.EndsWith(".cs") && !sources.Contains(f)))
        {
            stamps[file] = Hash(file);
        }

        // What a checked-in assembly brings along can depend on how the code uses it.
        if (references.FirstOrDefault(f => f.StartsWith(tree + "/") && before.Contains(f)) is { } binary)
        {
            throw new NotRegularException($"{binary} is a checked-in assembly");
        }
        var same = compiled.Where(File.Exists).Select(Hash).ToHashSet();
        var contents = before.Where(sources.Contains).Select(Hash).ToHashSet();
        List<Output> outputs = [];
        string partial = saved + ".partial";
        Directory.CreateDirectory(partial);
        foreach (string file in Files(tree).Where(f => !before.Contains(f)))
        {
            string hash = Hash(file);
            long time = File.GetLastWriteTimeUtc(file).Ticks;
            string path = Path.GetRelativePath(tree, file);
            int mode = OperatingSystem.IsWindows() ? 0 : (int)File.GetUnixFileMode(file);
            if (compiled.Contains(file))
            {
                outputs.Add(new(path, time, mode, null, null, true));
            }
            else if (Original(file) is { } original && compiled.Contains(original))
            {
                outputs.Add(new(path, time, mode, null, Path.GetRelativePath(tree, original), false));
            }
            else if (contents.Contains(hash) || Original(file) is var copied && before.Contains(copied) && sources.Contains(copied))
            {
                throw new NotRegularException($"{path} is a copy of a source file");
            }
            else if (same.Contains(hash) || path.EndsWith(".resources.dll"))
            {
                throw new NotRegularException($"{path} depends on a compiled assembly");
            }
            else
            {
                string blob = Path.Combine(partial, hash);
                if (!File.Exists(blob))
                {
                    File.Copy(file, blob);
                }
                outputs.Add(new(path, time, mode, hash, null, false));
            }
        }
        if (compiled.FirstOrDefault(f => !File.Exists(f) || before.Contains(f)) is { } missing)
        {
            throw new NotRegularException($"the compiler didn't leave a new {missing}");
        }
        if (before.FirstOrDefault(f => !File.Exists(f) || File.GetLastWriteTimeUtc(f).Ticks >= start) is { } touched)
        {
            throw new NotRegularException($"the build changed {touched}");
        }
        string[] found = Reads(reads);
        return new(tree, start, end, [.. outputs], [.. calls], [.. messages], found, stamps);

        string Original(string file)
        {
            for (int i = 0; i < 10 && copies.TryGetValue(file, out string? from); i++)
            {
                file = from;
            }
            return file;
        }

        // A package's metadata holds the hash of its contents.
        void Stamp(string file)
        {
            if (file.StartsWith(tree + "/"))
            {
                return;
            }
            string stamp = Package(file) ?? file;
            if (!stamps.ContainsKey(stamp))
            {
                stamps[stamp] = Hash(stamp);
            }
        }
    }

    private static bool InPackage(string file) => Package(file) != null;

    private static string? Package(string file)
    {
        for (string? up = Path.GetDirectoryName(file); up != null; up = Path.GetDirectoryName(up))
        {
            string metadata = Path.Combine(up, ".nupkg.metadata");
            if (File.Exists(metadata))
            {
                return metadata;
            }
        }
        return null;
    }

    // The command starts with the path of the compiler.
    private static string[] Arguments(string command)
    {
        string[] all = [.. CommandLineParser.SplitCommandLineIntoArguments(command, removeHashComments: false)];
        int compiler = Array.FindIndex(all, a => Path.GetFileName(a.Trim('"')) is "csc.dll" or "csc" or "csc.exe");
        return compiler < 0 ? throw new NotRegularException($"unknown compiler command {command[..Math.Min(command.Length, 80)]}") : all[(compiler + 1)..];
    }

    private static CommandLineArguments Parse(Call call) => Microsoft.CodeAnalysis.CSharp.CSharpCommandLineParser.Default.Parse(call.Arguments, call.Directory, null, null);

    private static IEnumerable<string> Written(CommandLineArguments parsed, Call call)
    {
        string assembly = Path.Combine(parsed.OutputDirectory, parsed.OutputFileName!);
        yield return assembly;
        if (parsed.EmitPdb && parsed.EmitOptions.DebugInformationFormat != Microsoft.CodeAnalysis.Emit.DebugInformationFormat.Embedded)
        {
            yield return parsed.PdbPath ?? Path.ChangeExtension(assembly, ".pdb");
        }
        foreach (string? file in new[] { parsed.OutputRefFilePath, parsed.DocumentationPath })
        {
            if (file != null)
            {
                yield return file;
            }
        }
    }

    private static int Play(Recording recording, string saved, string tree, string sdk)
    {
        long start = DateTime.UtcNow.Ticks;
        using var held = new FileStream(Path.Combine(tree, LockName), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        held.Write(Encoding.UTF8.GetBytes(string.Join('\n', recording.Outputs.Select(o => o.Path))));
        held.Flush();
        foreach (string directory in recording.Outputs.Select(o => Path.GetDirectoryName(Path.Combine(tree, o.Path))!).Distinct())
        {
            Directory.CreateDirectory(directory);
        }
        Parallel.ForEach(recording.Outputs.Where(o => o.Blob != null), output => File.Copy(Path.Combine(saved, output.Blob!), Path.Combine(tree, output.Path)));

        string roslyn = Path.Combine(sdk, "Roslyn", "bincore");
        var state = new WorkspaceState(roslyn, new CompilerServerHost(roslyn, null, EmptyCompilerServerLogger.Instance).AnalyzerAssemblyLoader);
        var copies = recording.Outputs.Where(o => o.CopyOf != null).ToLookup(o => Path.Combine(tree, o.CopyOf!), o => Path.Combine(tree, o.Path));
        Dictionary<string, int> producers = [];
        var parsed = recording.Calls.Select(Parse).ToArray();
        string[][] written = [.. recording.Calls.Select((c, i) => Written(parsed[i], c).ToArray())];
        for (int i = 0; i < written.Length; i++)
        {
            foreach (string file in written[i].SelectMany(f => copies[f].Prepend(f)))
            {
                producers.Add(file, i);
            }
        }
        // Every call waits for the calls whose output it references.
        var tasks = new Lazy<Task<int>>[written.Length];
        using var free = new SemaphoreSlim(System.Environment.ProcessorCount);
        for (int i = 0; i < tasks.Length; i++)
        {
            int call = i;
            tasks[call] = new(() => Task.Run(async () =>
            {
                int[] waits = [.. parsed[call].MetadataReferences.Select(r => Path.GetFullPath(r.Reference, recording.Calls[call].Directory)).Where(producers.ContainsKey).Select(f => producers[f]).Distinct()];
                if ((await Task.WhenAll(waits.Select(w => tasks[w].Value))).Any(e => e != 0))
                {
                    return 1;
                }
                await free.WaitAsync();
                try
                {
                    var output = new StringWriter(CultureInfo.InvariantCulture);
                    var (directory, arguments) = recording.Calls[call];
                    int exit = new WorkspaceCompiler(state, new Unit("", directory, arguments), alone: tasks.Length < System.Environment.ProcessorCount).Run(output);
                    lock (tasks)
                    {
                        Console.Write(output);
                    }
                    foreach (string file in exit == 0 ? written[call] : [])
                    {
                        foreach (string copy in copies[file])
                        {
                            File.Copy(file, copy);
                        }
                    }
                    return exit;
                }
                finally
                {
                    free.Release();
                }
            }));
        }
        int failed = Task.WhenAll(tasks.Select(t => t.Value)).GetAwaiter().GetResult().Count(e => e != 0);
        foreach (string message in recording.Messages)
        {
            Console.WriteLine(message);
        }

        // Later builds compare times, so keep the recorded order. Files copied from packages keep their own.
        double scale = (double)(DateTime.UtcNow.Ticks - start) / Math.Max(1, recording.End - recording.Start);
        foreach (var output in recording.Outputs)
        {
            string file = Path.Combine(tree, output.Path);
            if (File.Exists(file))
            {
                long time = output.Time < recording.Start ? output.Time : start + (long)((output.Time - recording.Start) * Math.Min(1, scale));
                File.SetLastWriteTimeUtc(file, new DateTime(time, DateTimeKind.Utc));
                if (!OperatingSystem.IsWindows())
                {
                    File.SetUnixFileMode(file, (UnixFileMode)output.Mode);
                }
            }
        }
        File.Delete(held.Name);
        return failed == 0 ? 0 : 1;
    }

    // Plays the recording in place of the real outputs, and saves it only if every file is identical.
    private static void Verify(Recording recording, string partial, string saved, string tree, string sdk, string scratch)
    {
        string real = Path.Combine(scratch, "real");
        foreach (var output in recording.Outputs)
        {
            string aside = Path.Combine(real, output.Path);
            Directory.CreateDirectory(Path.GetDirectoryName(aside)!);
            File.Move(Path.Combine(tree, output.Path), aside);
        }
        string? different = null;
        try
        {
            var console = Console.Out;
            Console.SetOut(TextWriter.Null);
            try
            {
                Play(recording, partial, tree, sdk);
            }
            finally
            {
                Console.SetOut(console);
            }
            different = recording.Outputs.FirstOrDefault(o => !File.Exists(Path.Combine(tree, o.Path)) || Hash(Path.Combine(tree, o.Path)) != Hash(Path.Combine(real, o.Path)))?.Path;
        }
        finally
        {
            File.Delete(Path.Combine(tree, LockName));
            foreach (var output in recording.Outputs)
            {
                File.Move(Path.Combine(real, output.Path), Path.Combine(tree, output.Path), overwrite: true);
            }
        }
        if (different != null)
        {
            throw new NotRegularException($"replaying it gave a different {different}");
        }
        File.WriteAllText(Path.Combine(partial, "recording.json"), JsonSerializer.Serialize(recording));
        if (Directory.Exists(saved))
        {
            Directory.Delete(saved, recursive: true);
        }
        Directory.Move(partial, saved);
    }

    // A replay that was killed leaves the list of files it was writing.
    private static void Recover(string tree)
    {
        string path = Path.Combine(tree, LockName);
        while (File.Exists(path))
        {
            try
            {
                using var file = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                foreach (string line in new StreamReader(file).ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    string output = Path.GetFullPath(line, tree);
                    if (output.StartsWith(tree + "/"))
                    {
                        File.Delete(output);
                    }
                }
                File.Delete(path);
            }
            catch (FileNotFoundException)
            {
            }
            catch (IOException)
            {
                Thread.Sleep(50);
            }
        }
    }
}
