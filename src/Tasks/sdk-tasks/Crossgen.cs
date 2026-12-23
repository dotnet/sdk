// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#nullable disable

using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;

namespace Microsoft.DotNet.Build.Tasks
{
    /// <summary>
    /// Compiles assemblies to ReadyToRun in place with crossgen2.
    /// </summary>
    /// <remarks>
    /// Assemblies are compiled concurrently into private temporary directories. The results are copied over the
    /// input assemblies only after every compilation has succeeded, so no crossgen2 process reads a reference
    /// assembly while it is being overwritten.
    /// </remarks>
    public sealed class Crossgen : Task, ICancelableTask
    {
        private readonly CancellationTokenSource _cancellation = new();

        /// <summary>
        /// The assemblies to compile. Each assembly is replaced by its ReadyToRun image.
        /// </summary>
        [Required]
        public ITaskItem[] Assemblies { get; set; }

        [Required]
        public string TargetArchitecture { get; set; }

        [Required]
        public string TargetOS { get; set; }

        public string CrossgenPath { get; set; }

        public bool CreateSymbols { get; set; }

        public ITaskItem[] PlatformAssemblyPaths { get; set; }

        /// <summary>
        /// The maximum number of concurrent crossgen2 processes. Defaults to the processor count.
        /// </summary>
        public int MaxParallelism { get; set; }

        public void Cancel() => _cancellation.Cancel();

        public override bool Execute()
        {
            StringComparer pathComparer = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
            string[] assemblies = Assemblies.Select(a => Path.GetFullPath(a.ItemSpec)).Distinct(pathComparer).ToArray();

            foreach (string assembly in assemblies.Where(a => !File.Exists(a)))
            {
                Log.LogError($"SourceAssembly '{assembly}' does not exist.");
            }

            if (Log.HasLoggedErrors)
            {
                return false;
            }

            // Start the largest assemblies first; they take the longest to compile.
            assemblies = assemblies.OrderByDescending(a => new FileInfo(a).Length).ToArray();

            string tempDirPath = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
            var results = new CompilationResult[assemblies.Length];

            try
            {
                var parallelOptions = new ParallelOptions
                {
                    MaxDegreeOfParallelism = MaxParallelism > 0 ? MaxParallelism : Environment.ProcessorCount,
                    CancellationToken = _cancellation.Token,
                };

                try
                {
                    // ForEachAsync takes the assemblies one at a time and in order, so the largest ones start first.
                    Parallel.ForEachAsync(Enumerable.Range(0, assemblies.Length), parallelOptions, async (i, cancellationToken) =>
                        results[i] = await CompileAsync(assemblies[i], Path.Combine(tempDirPath, i.ToString(CultureInfo.InvariantCulture)), cancellationToken).ConfigureAwait(false))
                        .GetAwaiter().GetResult();
                }
                catch (OperationCanceledException)
                {
                    return false;
                }

                foreach (CompilationResult result in results)
                {
                    LogResult(result);
                }

                // Don't touch the inputs if the build was canceled after all compilations finished.
                if (Log.HasLoggedErrors || _cancellation.IsCancellationRequested)
                {
                    return false;
                }

                // Copy both the ReadyToRun image and its symbols next to the input assembly.
                foreach (CompilationResult result in results)
                {
                    string destination = Path.GetDirectoryName(result.Assembly);
                    foreach (string file in Directory.GetFiles(result.OutputDirectory))
                    {
                        File.Copy(file, Path.Combine(destination, Path.GetFileName(file)), overwrite: true);
                    }
                }

                return true;
            }
            finally
            {
                try
                {
                    if (Directory.Exists(tempDirPath))
                    {
                        Directory.Delete(tempDirPath, recursive: true);
                    }
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    Log.LogMessage(MessageImportance.Low, $"Failed to delete temporary directory '{tempDirPath}': {e.Message}");
                }
            }
        }

        private async ValueTask<CompilationResult> CompileAsync(string assembly, string outputDirectory, CancellationToken cancellationToken)
        {
            Directory.CreateDirectory(outputDirectory);

            var startInfo = new ProcessStartInfo(string.IsNullOrEmpty(CrossgenPath) ? "crossgen2" : CrossgenPath)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };

            foreach (string argument in GetArguments(assembly, Path.Combine(outputDirectory, Path.GetFileName(assembly))))
            {
                startInfo.ArgumentList.Add(argument);
            }

            string commandLine = $"{startInfo.FileName} {string.Join(" ", startInfo.ArgumentList.Select(a => a.Contains(' ') ? $"\"{a}\"" : a))}";

            try
            {
                // Kills crossgen2 when canceled. crossgen2 doesn't start child processes.
                ProcessTextOutput output = await Process.RunAndCaptureTextAsync(startInfo, cancellationToken).ConfigureAwait(false);
                return new CompilationResult(assembly, outputDirectory, commandLine, output.ExitStatus.ExitCode, output.StandardOutput, output.StandardError, StartError: null);
            }
            catch (Exception e) when (e is Win32Exception or InvalidOperationException)
            {
                return new CompilationResult(assembly, outputDirectory, commandLine, -1, string.Empty, string.Empty, e.Message);
            }
        }

        private IEnumerable<string> GetArguments(string sourceAssembly, string outputPath)
        {
            yield return sourceAssembly;
            yield return "-o";
            yield return outputPath;
            yield return "--targetos";
            yield return TargetOS;
            yield return "--targetarch";
            yield return TargetArchitecture;

            if (PlatformAssemblyPaths != null)
            {
                foreach (ITaskItem platformAssemblyPath in PlatformAssemblyPaths)
                {
                    yield return "-r";
                    yield return $"{platformAssemblyPath.ItemSpec}{Path.DirectorySeparatorChar}*.dll";
                }
            }

            yield return RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "--pdb" : "--perfmap";
        }

        private void LogResult(CompilationResult result)
        {
            Log.LogCommandLine(MessageImportance.Normal, result.CommandLine);

            if (result.StartError != null)
            {
                Log.LogError($"Failed to start crossgen2 for '{result.Assembly}': {result.StartError}");
                return;
            }

            // Crossgen's error and warning formatting is inconsistent, so stderr lines are logged as errors and
            // stdout lines as messages, without canonical error parsing. Crossgen warnings are not actionable.
            foreach (string line in SplitLines(result.StandardOutput))
            {
                Log.LogMessage(MessageImportance.Normal, line);
            }

            bool loggedError = false;
            foreach (string line in SplitLines(result.StandardError))
            {
                Log.LogError(line);
                loggedError = true;
            }

            if (result.ExitCode != 0 && !loggedError)
            {
                Log.LogError($"crossgen2 exited with code {result.ExitCode} while compiling '{result.Assembly}'.");
            }
        }

        private static string[] SplitLines(string text) => text.Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries);

        private sealed record CompilationResult(
            string Assembly,
            string OutputDirectory,
            string CommandLine,
            int ExitCode,
            string StandardOutput,
            string StandardError,
            string StartError);
    }
}
