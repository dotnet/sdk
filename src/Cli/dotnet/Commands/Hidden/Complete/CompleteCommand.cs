// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#nullable disable

using System.CommandLine;
using System.CommandLine.Completions;
using Microsoft.DotNet.Cli.Extensions;
using Microsoft.DotNet.Cli.Utils;

namespace Microsoft.DotNet.Cli.Commands.Hidden.Complete;

public class CompleteCommand
{
    public static int Run(ParseResult parseResult)
    {
        return RunWithReporter(parseResult, Reporter.Output);
    }

    public static int RunWithReporter(string[] args, IReporter reporter)
    {
        var result = Parser.Parse(["dotnet", "complete", .. args]);
        return RunWithReporter(result, reporter);
    }

    public static int RunWithReporter(ParseResult result, IReporter reporter)
    {
        if (reporter == null)
        {
            throw new ArgumentNullException(nameof(reporter));
        }

        try
        {
            result.HandleDebugSwitch();

            var completions = Completions(result);

            WriteCompletions(completions, reporter);
        }
        catch (Exception)
        {
            return 1;
        }

        return 0;
    }

    internal static void WriteCompletions(IEnumerable<CompletionItem> completions, IReporter reporter)
    {
        foreach (var completion in completions)
        {
            var label = completion.Label;
            if (label.AsSpan().IndexOfAny('\r', '\n', '\t') < 0)
            {
                reporter.WriteLine(label);
                continue;
            }

            var normalized = new StringBuilder(label.Length);
            for (var index = 0; index < label.Length; index++)
            {
                var character = label[index];
                if (character is '\r' or '\n' or '\t')
                {
                    normalized.Append(' ');
                    if (character == '\r' && index + 1 < label.Length && label[index + 1] == '\n')
                    {
                        index++;
                    }
                }
                else
                {
                    normalized.Append(character);
                }
            }

            reporter.WriteLine(normalized.ToString());
        }
    }

    private static CompletionItem[] Completions(ParseResult complete)
    {
        var definition = (CompleteCommandDefinition)complete.CommandResult.Command;
        var input = complete.GetValue(definition.PathArgument) ?? string.Empty;

        var position = complete.GetValue(definition.PositionOption);

        if (position > input.Length)
        {
            input += " ";
        }

        var result = Parser.Parse(input);

        return [.. result.GetCompletions(position).Distinct()];
    }
}
