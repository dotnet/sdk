// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.DotNet.Cli.CommandLine;

namespace Microsoft.DotNet.Cli.Commands.Test;

internal static class TestCommandParser
{
    public static void ConfigureCommand(TestCommandDefinition command)
    {
        command.FrameworkOption.AddCompletions(CliCompletion.TargetFrameworksFromProjectFile);
        command.ConfigurationOption.AddCompletions(CliCompletion.ConfigurationsFromProjectFileOrDefaults);
        command.TargetPlatformOptions.RuntimeOption.AddCompletions(CliCompletion.RuntimesFromProjectFile);

        switch (command)
        {
            case TestCommandDefinition.VSTest vs:
                vs.OutputOption.ForwardAsLiteralOutputPath("OutputPath", surroundWithDoubleQuotes: true);
                vs.ArtifactsPathOption.ForwardAsLiteralPathProperty("ArtifactsPath");
                vs.SettingsOption.ForwardAsLiteralPathProperty("VSTestSetting", surroundWithDoubleQuotes: true);
                vs.DiagOption.ForwardAsLiteralPathProperty("VSTestDiag", surroundWithDoubleQuotes: true);
                vs.ResultsOption.ForwardAsLiteralPathProperty("VSTestResultsDirectory", surroundWithDoubleQuotes: true);
                vs.SetAction(TestCommand.Run);
                break;

            case TestCommandDefinition.MicrosoftTestingPlatform mtp:
                mtp.ArtifactsPathOption.ForwardAsLiteralPathProperty("ArtifactsPath");
                mtp.ListTestsOption.RouteVerboseToStdErrWhen(TestCommandDefinition.MicrosoftTestingPlatform.ListTestsFormatJson);
                var impl = new MicrosoftTestingPlatformTestCommand();
                mtp.SetAction((parseResult, cancellationToken) => impl.Run(parseResult, isHelp: false, cancellationToken));
                mtp.CustomHelpLayoutProvider = impl;
                break;

            default:
                throw new NotSupportedException();
        }
    }
}
