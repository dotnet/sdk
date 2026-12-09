// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.CommandLine;
using Microsoft.DotNet.Cli.CommandLine;

namespace Microsoft.DotNet.Cli.Commands.NuGet;

internal static class NuGetCommandParser
{
#if !CLI_AOT
    /// <summary>
    /// Replaces the static <c>why</c> stub with NuGet's command at the same position and copies the
    /// stub's telemetry metadata to it, so both CLIs report the same identity and values.
    /// </summary>
    internal static void ReplaceWhyCommand(NuGetCommandDefinition command)
    {
        NuGetWhyCommandDefinition stub = command.WhyCommand;
        int index = command.Subcommands.IndexOf(stub);
        command.Subcommands.RemoveAt(index);

        global::NuGet.CommandLine.XPlat.Commands.Why.WhyCommand.GetWhyCommand(command, NuGetVirtualProjectBuilder.Instance);
        Command why = command.Subcommands[^1];
        command.Subcommands.RemoveAt(command.Subcommands.Count - 1);
        command.Subcommands.Insert(index, why);

        CopyTelemetryMetadata(stub, why);
        foreach (Option option in stub.Options)
        {
            CopyTelemetryMetadata(option, why.Options.Single(o => o.Name == option.Name));
        }
        foreach (Argument argument in stub.Arguments)
        {
            CopyTelemetryMetadata(argument, why.Arguments.Single(a => a.Name == argument.Name));
        }
    }

    private static void CopyTelemetryMetadata(Symbol source, Symbol target)
    {
        if (source.TelemetryPolicy is { } policy)
        {
            target.TelemetryPolicy = policy;
        }
        if (source is Command sourceCommand && target is Command targetCommand && sourceCommand.HashTelemetryName)
        {
            targetCommand.HashTelemetryName = true;
        }
    }
#endif

    public static void ConfigureCommand(Command command)
    {
        command.SetAction(NuGetCommand.Run);

        foreach (var subcommand in command.Subcommands)
        {
            ConfigureCommand(subcommand);
        }
    }
}
