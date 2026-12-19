// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.CommandLine;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Build.Evaluation;
using Microsoft.DotNet.Cli.Utils;
using Microsoft.DotNet.FileBasedPrograms;

namespace Microsoft.DotNet.Cli.Commands.Run.Api;

/// <summary>
/// Takes JSON from stdin lines, produces JSON on stdout lines, doesn't perform any changes.
/// Can be used by IDEs to see the project file behind a file-based program.
/// </summary>
[RequiresDynamicCode("Uses MSBuild Object Model types, which are not AOT-safe")]
internal sealed class RunApiCommand(ParseResult parseResult) : CommandBase(parseResult)
{
    public override int Execute(CancellationToken cancellationToken) =>
        ExecuteAsync(cancellationToken).GetAwaiter().GetResult();

    internal async Task<int> ExecuteAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var inputHandle = Console.OpenStandardInputHandle();
            using Stream inputStream = inputHandle.IsInvalid ? Stream.Null : new FileStream(inputHandle, FileAccess.Read);
            using var inputReader = new StreamReader(inputStream, Console.InputEncoding, detectEncodingFromByteOrderMarks: false);
            // Unix FileStream cancellation cannot interrupt a read already blocked in the OS.
            for (string? line; (line = await inputReader.ReadLineAsync(cancellationToken).AsTask()
                .WaitAsync(cancellationToken).ConfigureAwait(false)) != null;)
            {
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                try
                {
                    RunApiInput input = JsonSerializer.Deserialize(line, RunFileApiJsonSerializerContext.Default.RunApiInput)!;
                    RunApiOutput output = input.Execute();
                    Respond(output);
                }
                catch (Exception ex)
                {
                    Respond(new RunApiOutput.Error { Message = ex.Message, Details = ex.ToString() });
                }
            }
        }
        catch (OperationCanceledException) when (
            cancellationToken.IsCancellationRequested &&
            !ProcessLifecycle.IsSignalTerminationRequested)
        {
            // A standalone caller cancelled the stdin read; exit the loop gracefully.
        }

        return 0;

        static void Respond(RunApiOutput message)
        {
            string json = JsonSerializer.Serialize(message, RunFileApiJsonSerializerContext.Default.RunApiOutput);
            Console.WriteLine(json);
        }
    }
}

[JsonDerivedType(typeof(GetProject), nameof(GetProject))]
[JsonDerivedType(typeof(GetRunCommand), nameof(GetRunCommand))]
internal abstract class RunApiInput
{
    private RunApiInput() { }

    [RequiresDynamicCode("Uses MSBuild Object Model types, which are not AOT-safe")]
    public abstract RunApiOutput Execute();

    public sealed class GetProject : RunApiInput
    {
        public string? ArtifactsPath { get; init; }
        public required string EntryPointFileFullPath { get; init; }

        [RequiresDynamicCode("Uses MSBuild Object Model types, which are not AOT-safe")]
        public override RunApiOutput Execute()
        {
            var builder = new VirtualProjectBuilder(
                BuildService.Instance,
                entryPointFileFullPath: EntryPointFileFullPath,
                targetFramework: VirtualProjectBuildingCommand.TargetFramework,
                artifactsPath: ArtifactsPath);

            var errorReporter = ErrorReporters.CreateCollectingReporter(out var diagnostics);

            var result = builder.CreateProjectInstanceAsync(
                new ProjectCollection().Wrap(),
                errorReporter,
                validateAllDirectives: true).AsTask().GetAwaiter().GetResult();

            var csprojWriter = new StringWriter();
            VirtualProjectBuilder.WriteProjectFile(
                csprojWriter,
                result.EvaluatedDirectives,
                VirtualProjectBuilder.GetDefaultProperties(VirtualProjectBuildingCommand.TargetFramework),
                isVirtualProject: true,
                entryPointFilePath: EntryPointFileFullPath,
                artifactsPath: builder.ArtifactsPath);

            return new RunApiOutput.Project
            {
                Content = csprojWriter.ToString(),
                ProjectPath = result.ProjectRootElement.FullPath!,
                Diagnostics = diagnostics.ToImmutableArray(),
            };
        }
    }

    public sealed class GetRunCommand : RunApiInput
    {
        public string? ArtifactsPath { get; init; }
        public required string EntryPointFileFullPath { get; init; }

        [RequiresDynamicCode("Uses MSBuild Object Model types, which are not AOT-safe")]
        public override RunApiOutput Execute()
        {
            var msbuildArgs = MSBuildArgs.FromVerbosity(VerbosityOptions.quiet);
            var buildCommand = new VirtualProjectBuildingCommand(
                EntryPointFileFullPath,
                msbuildArgs,
                CommandServices.CreateDefault(),
                artifactsPath: ArtifactsPath);

            buildCommand.MarkArtifactsFolderUsed();

            var runCommand = new RunCommand(
                noBuild: false,
                projectFileFullPath: null,
                entryPointFileFullPath: EntryPointFileFullPath,
                launchProfile: null,
                noLaunchProfile: false,
                noLaunchProfileArguments: false,
                device: null,
                listDevices: false,
                noRestore: false,
                noCache: false,
                interactive: false,
                msbuildArgs: msbuildArgs,
                applicationArgs: [],
                readCodeFromStdin: false,
                environmentVariables: ReadOnlyDictionary<string, string>.Empty,
                environmentProvider: new EnvironmentProvider());

            var result = runCommand.ReadLaunchProfileSettings(
                buildCommand.CreateProjectInstance,
                expandExecutableProfile: true,
                out _);
            var targetCommand = runCommand.GetTargetCommand(result.Profile, buildCommand.CreateProjectInstance, cachedRunProperties: null, runPropertiesFromEvaluation: false, logger: null);

            return new RunApiOutput.RunCommand
            {
                ExecutablePath = targetCommand.CommandName,
                CommandLineArguments = targetCommand.CommandArgs,
                WorkingDirectory = targetCommand.StartInfo.WorkingDirectory,
                EnvironmentVariables = targetCommand.CustomEnvironmentVariables ?? ReadOnlyDictionary<string, string?>.Empty,
            };
        }
    }
}

[JsonDerivedType(typeof(Error), nameof(Error))]
[JsonDerivedType(typeof(Project), nameof(Project))]
[JsonDerivedType(typeof(RunCommand), nameof(RunCommand))]
internal abstract class RunApiOutput
{
    private RunApiOutput() { }

    /// <summary>
    /// When the API shape or behavior changes, this should be incremented so the callers (IDEs) can act accordingly
    /// (e.g., show an error message when an incompatible SDK version is being used).
    /// </summary>
    [JsonPropertyOrder(-1)]
    public int Version { get; } = 1;

    public sealed class Error : RunApiOutput
    {
        public required string Message { get; init; }
        public required string Details { get; init; }
    }

    public sealed class Project : RunApiOutput
    {
        public required string Content { get; init; }
        public required string ProjectPath { get; init; }
        public required ImmutableArray<SimpleDiagnostic> Diagnostics { get; init; }
    }

    public sealed class RunCommand : RunApiOutput
    {
        public required string ExecutablePath { get; init; }
        public required string CommandLineArguments { get; init; }
        public required string? WorkingDirectory { get; init; }
        public required IReadOnlyDictionary<string, string?> EnvironmentVariables { get; init; }
    }
}

[JsonSerializable(typeof(RunApiInput))]
[JsonSerializable(typeof(RunApiOutput))]
internal partial class RunFileApiJsonSerializerContext : JsonSerializerContext;
