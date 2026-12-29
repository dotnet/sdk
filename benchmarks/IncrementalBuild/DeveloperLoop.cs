// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Xml;

namespace IncrementalBuild;

internal static class DeveloperLoop
{
    public static int Run(string entry, bool watch, bool run, Func<BuildResult> build)
    {
        using var stop = new CancellationTokenSource();
        using var terminate = OperatingSystem.IsWindows() ? null :
            PosixSignalRegistration.Create(PosixSignal.SIGTERM, context =>
            {
                context.Cancel = true;
                stop.Cancel();
            });
        using var changes = watch ? new ProjectChanges(entry) : null;
        using var app = run ? new Application() : null;
        Console.CancelKeyPress += Cancel;
        try
        {
            Console.WriteLine(watch ? "Watching for changes. Ctrl+C to quit." : "Enter to rebuild, q to quit.");
            while (true)
            {
                changes?.Refresh();
                stop.Token.ThrowIfCancellationRequested();
                // Windows can hold loaded assemblies open across a rebuild.
                bool restart = OperatingSystem.IsWindows() && app?.Stop() == true;
                BuildResult result = build();
                Report(result);
                stop.Token.ThrowIfCancellationRequested();
                app?.Update(result, restart);

                if (changes != null)
                {
                    changes.Wait(stop.Token);
                }
                else if (!RebuildRequested(stop.Token))
                {
                    return result.ExitCode;
                }
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            return 0;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Win32Exception)
        {
            Console.Error.WriteLine(e.Message);
            return 1;
        }
        finally
        {
            Console.CancelKeyPress -= Cancel;
        }

        void Cancel(object? sender, ConsoleCancelEventArgs args)
        {
            args.Cancel = true;
            stop.Cancel();
        }
    }

    private static bool RebuildRequested(CancellationToken token)
    {
        // Console.ReadLine itself cannot be cancelled. Only the main thread builds.
        while (Task.Run(Console.ReadLine).WaitAsync(token).GetAwaiter().GetResult() is string line &&
            !line.Trim().Equals("q", StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                return true;
            }
            Console.WriteLine("Enter to rebuild, q to quit.");
        }
        return false;
    }

    private static void Report(BuildResult result)
    {
        string mode = result.Mode switch
        {
            "planned" => "Cold SDK rebuild (plan retained)",
            "compile" => "Fast compile",
            "noop" => "Fast no-op",
            "fallback" => "SDK fallback (ordinary build)",
            "sdk" => "SDK rebuild (no plan)",
            _ => result.Mode
        };
        string status = result.ExitCode == 0 ? "succeeded" : $"failed (exit {result.ExitCode})";
        string counts = result.Compilers == null ? "" : $", compilations: {result.Compilers}, copies: {result.Copies}";
        string options = result.Mode is not ("planned" or "compile" or "noop") || result.ExitCode != 0 ? "" :
            $", {(result.Journal ? "journal" : "full scan")}, {(result.Hosted ? "hosted" : "external")} compiler";
        Console.WriteLine($"{mode} {status} in {result.Milliseconds:F1} ms{counts}{options}.");
    }

    private sealed class ProjectChanges(string entry) : IDisposable
    {
        private readonly Dictionary<string, FileSystemWatcher> _watchers = [];
        private readonly SemaphoreSlim _changed = new(0);
        private int _refresh = 1;

        public void Refresh()
        {
            if (Interlocked.Exchange(ref _refresh, 0) == 0)
            {
                return;
            }

            Watch(Path.GetDirectoryName(entry)!);
            List<ProjectGraph>? graph;
            try
            {
                graph = ProjectGraph.Read(entry, allowPackages: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or XmlException or ArgumentException)
            {
                Console.Error.WriteLine($"Cannot refresh project watches: {e.Message}");
                return;
            }
            if (graph == null)
            {
                // A project may be temporarily invalid while being saved. Keep old watches.
                Console.Error.WriteLine("Cannot determine dependencies. Watching known project directories only.");
                return;
            }

            var directories = graph.Select(project => project.DirectoryPath).ToHashSet();
            foreach (ProjectGraph project in graph)
            {
                Watch(project.DirectoryPath);
                for (DirectoryInfo? parent = Directory.GetParent(project.DirectoryPath); parent != null; parent = parent.Parent)
                {
                    if (!directories.Add(parent.FullName))
                    {
                        break;
                    }
                    Watch(parent.FullName, recursive: false);
                }
            }
            foreach (string directory in _watchers.Keys.Except(directories).ToArray())
            {
                _watchers[directory].Dispose();
                _watchers.Remove(directory);
            }
        }

        private void Watch(string directory, bool recursive = true)
        {
            if (_watchers.TryGetValue(directory, out FileSystemWatcher? existing))
            {
                if (existing.IncludeSubdirectories == recursive)
                {
                    return;
                }
                existing.Dispose();
                _watchers.Remove(directory);
            }

            var watcher = new FileSystemWatcher(directory) { IncludeSubdirectories = recursive };
            _watchers.Add(directory, watcher);
            if (!recursive)
            {
                foreach (string input in BuildPlan.AncestorInputs)
                {
                    watcher.Filters.Add(input);
                }
            }
            watcher.Changed += OnChange;
            watcher.Created += OnChange;
            watcher.Deleted += OnChange;
            watcher.Renamed += OnChange;
            watcher.Error += (_, e) =>
            {
                Console.Error.WriteLine($"Watch error in {directory}: {e.GetException().Message}");
                Interlocked.Exchange(ref _refresh, 1);
                _changed.Release();
            };
            watcher.EnableRaisingEvents = true;
        }

        private void OnChange(object sender, FileSystemEventArgs e)
        {
            if (IsInput(e.Name!) || (e is RenamedEventArgs rename && IsInput(rename.OldName!)))
            {
                _changed.Release();
            }

            bool IsInput(string name)
            {
                if (name.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj" or ".git"))
                {
                    return false;
                }
                string extension = Path.GetExtension(name).ToLowerInvariant();
                if (extension == ".csproj" || BuildPlan.AncestorInputs.Contains(name))
                {
                    Interlocked.Exchange(ref _refresh, 1);
                    return true;
                }
                return extension is ".cs" or ".props" or ".targets" or ".resx" or ".editorconfig" or ".globalconfig"
                    or ".cshtml" or ".razor" or ".css" or ".js" or ".json" or ".html" ||
                    name.StartsWith("wwwroot" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
                    name.EndsWith(".csproj.user", StringComparison.OrdinalIgnoreCase) ||
                    Path.GetFileName(name) is "NuGet.Config" or "NuGet.config" or "nuget.config" ||
                    (e.ChangeType != WatcherChangeTypes.Changed && Directory.Exists(e.FullPath));
            }
        }

        public void Wait(CancellationToken token)
        {
            // Coalesce editor bursts, including saves that replace the original file.
            _changed.Wait(token);
            while (_changed.Wait(10, token)) { }
        }

        public void Dispose()
        {
            foreach (FileSystemWatcher watcher in _watchers.Values)
            {
                watcher.Dispose();
            }
        }
    }

    private sealed class Application : IDisposable
    {
        private Process? _child;

        public void Update(BuildResult result, bool restart)
        {
            if (!restart && result is { ExitCode: 0, Mode: "noop", Target: not null })
            {
                return;
            }
            Stop();
            if (result.ExitCode != 0)
            {
                return;
            }
            if (result.Mode is not ("planned" or "compile" or "noop") || result.Target is not string target ||
                !Path.IsPathFullyQualified(target) || !File.Exists(target) ||
                !File.Exists(Path.ChangeExtension(target, ".runtimeconfig.json")))
            {
                Console.Error.WriteLine("Not running: --run requires a retained plan for an executable application.");
                return;
            }

            var start = new ProcessStartInfo("dotnet") { ArgumentList = { target }, RedirectStandardInput = true };
            Console.WriteLine($"Running {target}");
            Process child = Process.Start(start)!;
            _child = child;
            child.StandardInput.Close();
            child.Exited += (_, _) =>
            {
                lock (child)
                {
                    if (_child == child)
                    {
                        Console.WriteLine($"Application exited with code {child.ExitCode}.");
                    }
                }
            };
            child.EnableRaisingEvents = true;
        }

        public bool Stop()
        {
            if (_child is not Process child)
            {
                return false;
            }
            lock (child)
            {
                _child = null;
            }
            using (child)
            {
                if (child.HasExited)
                {
                    return false;
                }
                child.Kill();
                child.WaitForExit();
                return true;
            }
        }

        public void Dispose() => Stop();
    }
}
