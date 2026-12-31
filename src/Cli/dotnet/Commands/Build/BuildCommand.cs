// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.CommandLine;
using Microsoft.DotNet.Cli.CommandLine;
using Microsoft.DotNet.Cli.Commands.Restore;
using Microsoft.DotNet.Cli.Commands.Run;
using Microsoft.DotNet.Cli.Extensions;

namespace Microsoft.DotNet.Cli.Commands.Build;

public static class BuildCommand
{
    public static CommandBase FromArgs(string[] args, string? msbuildPath, CommandServices services)
    {
        var parseResult = Parser.Parse(["dotnet", "build", .. args]);
        return FromParseResult(parseResult, msbuildPath, services);
    }

    public static CommandBase FromParseResult(ParseResult parseResult, string? msbuildPath, CommandServices services)
    {
        var definition = (BuildCommandDefinition)parseResult.CommandResult.Command;

        parseResult.ShowHelpOrErrorIfAppropriate();

        CommonOptions.ValidateSelfContainedOptions(
            parseResult.HasOption(definition.SelfContainedOption),
            parseResult.HasOption(definition.NoSelfContainedOption));

        bool noRestore = parseResult.HasOption(definition.NoRestoreOption);

        return DotNetCommandFactory.CreateVirtualOrPhysicalCommand(
            definition,
            definition.SlnOrProjectOrFileArgument,
            createVirtualCommand: (msbuildArgs, appFilePath) => new VirtualProjectBuildingCommand(
                entryPointFileFullPath: Path.GetFullPath(appFilePath),
                msbuildArgs: msbuildArgs,
                services: services)
            {
                NoRestore = noRestore,
                NoCache = true,
            },
            createPhysicalCommand: (msbuildArgs, msbuildPath) => new RestoringCommand(
                // Put the default first so a user-specified -clp (e.g. NoSummary) overrides it.
                msbuildArgs: msbuildArgs.CloneWithExplicitArgs(["-consoleloggerparameters:Summary", .. msbuildArgs.OtherMSBuildArgs]),
                noRestore: noRestore,
                msbuildPath: msbuildPath,
                userProfileDir: null,
                advertiseWorkloadUpdates: null,
                services: services
            ),
            optionsToUseWhenParsingMSBuildFlags:
            [
                CommonOptions.CreatePropertyOption(),
                CommonOptions.CreateRestorePropertyOption(),
                CommonOptions.CreateMSBuildTargetOption(),
                CommonOptions.CreateVerbosityOption(),
                CommonOptions.CreateNoLogoOption()
            ],
            parseResult,
            msbuildPath
        );
    }

    public static int Run(ParseResult parseResult, CancellationToken cancellationToken)
    {
        parseResult.HandleDebugSwitch();

        return FromParseResult(parseResult, msbuildPath: null, services: CommandServices.CreateDefault()).Execute(cancellationToken);
    }
}
