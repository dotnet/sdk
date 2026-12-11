// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace System.CommandLine.StaticCompletions.Tests;

using System.CommandLine.Completions;
using System.CommandLine.StaticCompletions.Shells;

[TestClass]
public class ShellProviderEscapingTests : VerifyMSTest.VerifyBase
{
    public static IEnumerable<object[]> Providers =>
        CompletionsCommandParser.ShellProviders.Values.Select(provider => new object[] { provider });

    [TestMethod]
    [DynamicData(nameof(Providers))]
    public async Task EscapesStaticCompletionData(IShellProvider provider)
    {
        CompletionItem[] completions =
        [
            new("value with spaces"),
            new("single'quote"),
            new("typographic\u2018single\u2019quotes\u201Aand\u201Bmore"),
            new("double\"quote"),
            new(@"back\slash"),
            new("$variable"),
            new("$(command)"),
            new("`command`"),
            new("semi;pipe|amp&parens()brackets[]colon:glob*?"),
            new("line\r\nbreak"),
            new("tab\tvalue"),
            new(
                label: "display ' \" $ ` \\",
                insertText: "insert ' \" $ ` \\",
                documentation: "documentation ' \" $ ` \\\nsecond line")
        ];

        var option = new Option<string>("--option");
        option.CompletionSources.Add(_ => completions);

        var argument = new Argument<string>("argument");
        argument.CompletionSources.Add(_ => completions);

        await provider.Verify(new Command("mycommand") { option, argument }, TestContext);
    }

    [TestMethod]
    [DynamicData(nameof(Providers))]
    public void GeneratedScriptsUseLineFeedLineEndings(IShellProvider provider)
    {
        var option = new Option<string>("--option") { Description = "option\r\ndescription" };
        option.CompletionSources.Add(_ => [new("line\r\nbreak"), new("carriage\rreturn")]);
        var argument = new Argument<string>("argument");
        argument.CompletionSources.Add(_ => [new("value")]);
        var dynamicArgument = new Argument<string>("dynamic");
        dynamicArgument.CompletionSources.Add(context => [new(context.WordToComplete)]);
        var subcommand = new Command("sub", "sub\r\ndescription") { new Option<bool>("--flag") };

        var script = provider.GenerateCompletions(new Command("mycommand") { option, argument, dynamicArgument, subcommand });

        script.Should().NotContain("\r");
    }

    [TestMethod]
    [DynamicData(nameof(Providers))]
    public void DynamicCompletionsUseTheSdkCompleteCommand(IShellProvider provider)
    {
        var argument = new Argument<string>("dynamic") { IsDynamic = true };

        var script = provider.GenerateCompletions(new Command("mycommand") { argument });

        script.Should().Contain("complete --position");
        script.Should().NotContain("[suggest:");
    }
}
