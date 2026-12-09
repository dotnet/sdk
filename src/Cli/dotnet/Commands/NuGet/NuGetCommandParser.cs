// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.CommandLine;
using Microsoft.DotNet.Cli.CommandLine;

namespace Microsoft.DotNet.Cli.Commands.NuGet;

internal static class NuGetCommandParser
{
#if !CLI_AOT
    internal static void ConfigureWhyTelemetry(Command command)
    {
        Command why = command.Subcommands.Single(c => c.Name == "why");
        why.Options.Single(o => o.Name == "--framework").TelemetryPolicy = TelemetryValuePolicy.Hash;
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
