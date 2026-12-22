// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if !CLI_AOT
using System.Diagnostics.CodeAnalysis;
using Microsoft.Build.Execution;
#endif
using System.Text.Json.Serialization;
using Microsoft.DotNet.Cli.Utils;

namespace Microsoft.DotNet.Cli.Commands.Run;

/// <summary>
/// Contains the command and runtime context produced for launching an SDK project.
/// </summary>
/// <param name="Command">The executable command.</param>
/// <param name="Arguments">The command arguments.</param>
/// <param name="WorkingDirectory">The command working directory.</param>
/// <param name="RuntimeIdentifier">The selected runtime identifier.</param>
/// <param name="DefaultAppHostRuntimeIdentifier">The default apphost runtime identifier.</param>
/// <param name="TargetFrameworkVersion">The target framework version used for runtime-root selection.</param>
[method: JsonConstructor]
internal sealed record RunProperties(
    string Command,
    string? Arguments,
    string? WorkingDirectory,
    string RuntimeIdentifier,
    string DefaultAppHostRuntimeIdentifier,
    string TargetFrameworkVersion)
{
    /// <summary>
    /// Initializes launch properties without runtime-root selection metadata.
    /// </summary>
    /// <param name="command">The executable command.</param>
    /// <param name="arguments">The command arguments.</param>
    /// <param name="workingDirectory">The command working directory.</param>
    internal RunProperties(string command, string? arguments, string? workingDirectory)
        : this(command, arguments, workingDirectory, string.Empty, string.Empty, string.Empty)
    {
    }

#if !CLI_AOT
    /// <summary>
    /// Creates launch properties from an evaluated project when it supplies a run command.
    /// </summary>
    /// <param name="project">The evaluated project.</param>
    /// <param name="result">Receives the launch properties when available.</param>
    /// <returns><see langword="true"/> when the project supplies a run command; otherwise, <see langword="false"/>.</returns>
    internal static bool TryFromProject(ProjectInstance project, [NotNullWhen(returnValue: true)] out RunProperties? result)
    {
        result = new RunProperties(
            Command: project.GetPropertyValue("RunCommand"),
            Arguments: project.GetPropertyValue("RunArguments"),
            WorkingDirectory: project.GetPropertyValue("RunWorkingDirectory"),
            RuntimeIdentifier: project.GetPropertyValue("RuntimeIdentifier"),
            DefaultAppHostRuntimeIdentifier: project.GetPropertyValue("DefaultAppHostRuntimeIdentifier"),
            TargetFrameworkVersion: project.GetPropertyValue("TargetFrameworkVersion"));

        if (string.IsNullOrEmpty(result.Command))
        {
            result = null;
            return false;
        }

        return true;
    }

    /// <summary>
    /// Creates launch properties from an evaluated project.
    /// </summary>
    /// <param name="project">The evaluated project.</param>
    /// <returns>The project launch properties.</returns>
    [RequiresDynamicCode("Uses MSBuild Object Model types, which are not AOT-safe")]
    internal static RunProperties FromProject(ProjectInstance project)
    {
        if (!TryFromProject(project, out var result))
        {
            RunCommand.ThrowUnableToRunError(project);
        }

        return result;
    }
#endif

    /// <summary>
    /// Replaces the SDK's default bare <c>dotnet</c> run command with the muxer running the current command.
    /// </summary>
    /// <remarks>
    /// When <c>UseAppHost</c> is not <see langword="true"/>, the SDK targets set <c>RunCommand</c> to the bare
    /// command name <c>dotnet</c> because MSBuild evaluation cannot know which host is running it
    /// (https://github.com/dotnet/sdk/issues/20). Launching that name relies on process search-path probing,
    /// which can select a different installation or architecture than the current muxer.
    /// Rooted or relative paths are left untouched.
    /// </remarks>
    /// <param name="getMuxerPath">Returns the current muxer path, or <see langword="null"/> when it is unknown.</param>
    /// <returns>A copy using the current muxer, or this instance when the command is not the bare default.</returns>
    internal RunProperties WithCurrentMuxer(Func<string?> getMuxerPath)
    {
        if (!IsBareMuxerCommand(Command))
        {
            return this;
        }

        string? muxerPath = getMuxerPath();
        return string.IsNullOrEmpty(muxerPath) ? this : this with { Command = muxerPath };
    }

    /// <summary>
    /// Replaces the SDK's default bare <c>dotnet</c> run command with <see cref="Muxer.MuxerPath"/>.
    /// </summary>
    /// <returns>A copy using the current muxer, or this instance when the command is not the bare default.</returns>
    internal RunProperties WithCurrentMuxer() => WithCurrentMuxer(TryGetCurrentMuxerPath);

    /// <summary>
    /// Determines whether a run command is the bare <c>dotnet</c> host name rather than a path.
    /// </summary>
    /// <param name="command">The run command.</param>
    /// <returns><see langword="true"/> for <c>dotnet</c> (and <c>dotnet.exe</c> on Windows).</returns>
    internal static bool IsBareMuxerCommand(string? command)
    {
        if (string.IsNullOrEmpty(command))
        {
            return false;
        }

        if (OperatingSystem.IsWindows())
        {
            return command.Equals(Muxer.MuxerName, StringComparison.OrdinalIgnoreCase)
                || command.Equals(Muxer.MuxerName + ".exe", StringComparison.OrdinalIgnoreCase);
        }

        return command.Equals(Muxer.MuxerName, StringComparison.Ordinal);
    }

    private static string? TryGetCurrentMuxerPath()
    {
        try
        {
            return new Muxer().MuxerPath;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>
    /// Appends escaped application arguments to the cached command arguments.
    /// </summary>
    /// <param name="applicationArgs">The application arguments.</param>
    /// <returns>A copy containing the appended arguments.</returns>
    internal RunProperties WithApplicationArguments(string[] applicationArgs)
    {
        if (applicationArgs.Length != 0)
        {
            return this with
            {
                Arguments = CommonRunHelpers.CombineRunArguments(
                    Arguments,
                    applicationArgs,
                    launchProfileArguments: null,
                    appendApplicationArgumentsToBase: true),
            };
        }

        return this;
    }
}
