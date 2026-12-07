// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.CommandLine;
using Microsoft.DotNet.Cli.Commands.New;
using Microsoft.DotNet.Cli.Utils;
using Microsoft.TemplateEngine.Abstractions;
using Microsoft.TemplateEngine.Edge.Settings;

namespace Microsoft.TemplateEngine.Cli.Commands
{
    internal sealed class ListCommand(Func<ParseResult, ITemplateEngineHost> hostBuilder, NewListCommandDefinition definition)
        : BaseListCommand(hostBuilder, definition)
    {
        protected override async Task<NewCommandStatus> ExecuteAsync(
            ListCommandArgs args,
            IEngineEnvironmentSettings environmentSettings,
            TemplatePackageManager templatePackageManager,
            ParseResult parseResult,
            CancellationToken cancellationToken)
        {
            NewCommandStatus status = await base.ExecuteAsync(args, environmentSettings, templatePackageManager, parseResult, cancellationToken).ConfigureAwait(false);

            // In JSON mode stdout must contain only the JSON document, so the conflict hint goes to stderr instead.
            await CheckTemplatesWithSubCommandName(
                args,
                templatePackageManager,
                cancellationToken,
                reporter: args.Format == NewListOutputFormat.json ? Reporter.Error : Reporter.Output).ConfigureAwait(false);

            return status;
        }
    }
}
