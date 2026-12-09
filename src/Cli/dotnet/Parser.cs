// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.CommandLine;
using System.CommandLine.Help;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.DotNet.Cli.Commands;
using Microsoft.DotNet.Cli.Commands.Build;
using Microsoft.DotNet.Cli.Commands.BuildServer;
using Microsoft.DotNet.Cli.Commands.Clean;
using Microsoft.DotNet.Cli.Commands.Dnx;
using Microsoft.DotNet.Cli.Commands.Format;
using Microsoft.DotNet.Cli.Commands.Fsi;
using Microsoft.DotNet.Cli.Commands.Help;
using Microsoft.DotNet.Cli.Commands.Hidden.Add;
using Microsoft.DotNet.Cli.Commands.Hidden.Add.Package;
using Microsoft.DotNet.Cli.Commands.Hidden.Complete;
using Microsoft.DotNet.Cli.Commands.Hidden.InternalReportInstallSuccess;
using Microsoft.DotNet.Cli.Commands.Hidden.List;
using Microsoft.DotNet.Cli.Commands.Hidden.List.Reference;
using Microsoft.DotNet.Cli.Commands.Hidden.Parse;
using Microsoft.DotNet.Cli.Commands.Hidden.Remove;
using Microsoft.DotNet.Cli.Commands.MSBuild;
using Microsoft.DotNet.Cli.Commands.New;
using Microsoft.DotNet.Cli.Commands.NuGet;
using Microsoft.DotNet.Cli.Commands.Pack;
using Microsoft.DotNet.Cli.Commands.Project;
using Microsoft.DotNet.Cli.Commands.Publish;
using Microsoft.DotNet.Cli.Commands.Reference;
using Microsoft.DotNet.Cli.Commands.Restore;
using Microsoft.DotNet.Cli.Commands.Run;
using Microsoft.DotNet.Cli.Commands.Run.Api;
using Microsoft.DotNet.Cli.Commands.Sdk;
using Microsoft.DotNet.Cli.Commands.Solution;
using Microsoft.DotNet.Cli.Commands.Test;
using Microsoft.DotNet.Cli.Commands.Tool;
using Microsoft.DotNet.Cli.Commands.Tool.Store;
using Microsoft.DotNet.Cli.Commands.VSTest;
using Microsoft.DotNet.Cli.Commands.Workload;
using Microsoft.DotNet.Cli.Commands.Workload.Search;
using Microsoft.DotNet.Cli.Extensions;
using Microsoft.DotNet.Cli.Help;
using Microsoft.DotNet.Cli.Utils;
using Microsoft.DotNet.Cli.Utils.Extensions;
using Command = System.CommandLine.Command;

#if !CLI_AOT
using System.CommandLine.StaticCompletions;
using Microsoft.DotNet.Cli.Commands.Package;
#endif

namespace Microsoft.DotNet.Cli;

public static class Parser
{
    private static readonly Lazy<DotNetCommandDefinition> s_rootCommand = new(CreateCommand);

    /// <summary>
    /// The root command for the .NET CLI.
    /// </summary>
    /// <remarks>
    /// If you use this Command directly, you _must_ use <see cref="ParserConfiguration"/>
    /// and <see cref="InvocationConfiguration"/> to ensure that the command line parser
    /// and invoker are configured correctly.
    /// </remarks>
    internal static DotNetCommandDefinition RootCommand => s_rootCommand.Value;

    private static DotNetCommandDefinition CreateCommand()
    {
        // The full command surface is described by DotNetCommandDefinition, which lives in the
        // AOT-compatible Microsoft.DotNet.Cli.Definitions project. Both the managed CLI and the
        // AOT bridge build this same tree so that parsing and help match exactly; only the action
        // wiring differs between the two (see ConfigureManagedActions / ConfigureAotActions below).
        var rootCommand = new DotNetCommandDefinition();

        NormalizeRootOptions(rootCommand);
#if CLI_AOT
        ConfigureAotActions(rootCommand);
#else
        if (RuntimeFeature.IsDynamicCodeSupported)
        {
            ConfigureManagedActions(rootCommand);
        }
#endif

        DotnetHelpBuilder.ConfigureHelp(rootCommand, DotnetHelpBuilder.Instance.Value);

        rootCommand.SetAction(parseResult =>
        {
            if (parseResult.GetValue(rootCommand.DiagOption) && parseResult.Tokens.Count == 1)
            {
                // When user does not specify any args except of diagnostics ("dotnet -d"),
                // we do nothing as HandleDiagnosticAction already enabled the diagnostic output.
                return 0;
            }
            else
            {
                // When user does not specify any args (just "dotnet"), a usage needs to be printed.
                parseResult.InvocationConfiguration.Output.WriteLine(CliUsage.HelpText);
                return 0;
            }
        });

        return rootCommand;
    }

    internal static bool TryParseGenericCommandHelp(string[] args, [NotNullWhen(true)] out ParseResult? parseResult)
    {
        Command? command;
#if !CLI_AOT
        if (NewCommandDefinition.IsGenericHelpInvocation(args))
        {
            command = NewCommandParser.ConfigureCommand(new NewCommandDefinition());
        }
        else
#endif
        if (args is [var commandName, var helpArgument] && IsHelpOption(helpArgument))
        {
            command = CreateCommandForGenericHelp(commandName);
            if (command is null)
            {
                parseResult = null;
                return false;
            }
        }
        else
        {
            parseResult = null;
            return false;
        }

        DotNetCommandDefinition.EnsureExecutableName();
        RootCommand rootCommand = new();
        // ConfigureHelp registers customizations keyed by this tree's symbols. A per-call builder keeps
        // them out of the shared singleton, which in-process callers (tests) may render from concurrently.
        DotnetHelpBuilder helpBuilder = new(DotnetHelpBuilder.Instance.Value.MaxWidth);
        foreach (Option option in rootCommand.Options)
        {
            if (option is HelpOption helpOption)
            {
                helpOption.Action = new PrintHelpAction(helpOption, helpBuilder);
                helpOption.Description = CliStrings.ShowHelpDescription;
                break;
            }
        }

        rootCommand.Subcommands.Add(command);
#if !CLI_AOT
        if (command is AddCommandDefinition addCommand)
        {
            AddCommandParser.ConfigureCommand(addCommand);
        }
        else if (command is CompletionsCommandDefinition completionsCommand)
        {
            CompletionsCommandParser.ConfigureCommand(completionsCommand);
        }
        else if (command is PackageCommandDefinition packageCommand)
        {
            PackageCommandParser.ConfigureCommand(packageCommand);
            NuGet.CommandLine.XPlat.NuGetCommands.Add(rootCommand, CommonOptions.CreateInteractiveOption(acceptArgument: true), NuGetVirtualProjectBuilder.Instance);
        }
        else if (command is ReferenceCommandDefinition referenceCommand)
        {
            ReferenceCommandParser.ConfigureCommand(referenceCommand);
        }
#endif

        DotnetHelpBuilder.ConfigureHelp(rootCommand, helpBuilder);
        parseResult = rootCommand.Parse(args, ParserConfiguration);
        return true;
    }

    private static bool IsHelpOption(string option)
        => option is "-h" or "/h" or "--help" or "-?" or "/?";

    private static Command? CreateCommandForGenericHelp(string commandName)
        => commandName switch
        {
            "add" => new AddCommandDefinition(),
            "build" => new BuildCommandDefinition(),
            "build-server" => new BuildServerCommandDefinition(),
            "clean" => new CleanCommandDefinition(),
            "complete" => new CompleteCommandDefinition(),
#if !CLI_AOT
            "completions" => new CompletionsCommandDefinition(),
#endif
            "dnx" => new DnxCommandDefinition(),
            "format" => new FormatCommandDefinition(),
            "fsi" => new FsiCommandDefinition(),
            "help" => new HelpCommandDefinition(),
            "internal-reportinstallsuccess" => new InternalReportInstallSuccessCommandDefinition(),
            "list" => new ListCommandDefinition(),
            "msbuild" => new MSBuildCommandDefinition(),
            "nuget" => new NuGetCommandDefinition(),
            "pack" => new PackCommandDefinition(),
#if !CLI_AOT
            "package" => new PackageCommandDefinition(),
#endif
            "parse" => new ParseCommandDefinition(),
            "project" => new ProjectCommandDefinition(),
            "publish" => new PublishCommandDefinition(),
            "reference" => new ReferenceCommandDefinition(),
            "remove" => new RemoveCommandDefinition(),
            "restore" => new RestoreCommandDefinition(),
            "run" => new RunCommandDefinition(),
            "run-api" => new RunApiCommandDefinition(),
            "sdk" => new SdkCommandDefinition(),
            "sln" or "solution" => new SolutionCommandDefinition(),
            "store" => new StoreCommandDefinition(),
            "tool" => new ToolCommandDefinition(),
            "vstest" => new VSTestCommandDefinition(),
            "workload" => new WorkloadCommandDefinition(),
            _ => null
        };

    /// <summary>
    /// Applies tweaks to the options that <see cref="DotNetCommandDefinition"/> inherits from
    /// <see cref="RootCommand"/>: the SDK defines its own <c>--version</c> option, so the built-in
    /// one is removed, and the help option is re-pointed at <see cref="DotnetHelpBuilder"/>.
    /// </summary>
    private static void NormalizeRootOptions(DotNetCommandDefinition rootCommand)
    {
        for (int i = rootCommand.Options.Count - 1; i >= 0; i--)
        {
            Option option = rootCommand.Options[i];

            if (option is VersionOption)
            {
                rootCommand.Options.RemoveAt(i);
            }
            else if (option is HelpOption helpOption)
            {
#if CLI_AOT
                // On the AOT path some commands keep their static definition, but the managed CLI produces
                // their help dynamically with content that has no static equivalent:
                //   * `new` is replaced with a template-engine-backed command that adds the template
                //     short-name/args usage line, the Arguments section, and per-template options.
                //   * `test` (Microsoft.Testing.Platform mode) builds and forwards `--help` to the test
                //     application, which contributes the "Extension Options:" section and per-extension options.
                //   * `package` gains NuGet-contributed subcommands (e.g. `package update`) only in the managed
                //     CLI. Help suppresses the parse error for the unknown subcommand, so without this the
                //     static parent's help would be printed and omit those subcommands. (`nuget why` needs no
                //     entry: help for the `nuget` tree is forwarded to the NuGet CLI in both modes.)
                // Rendering the static definition's help here would omit all of that, so defer help for those
                // subtrees to the managed CLI to keep the output in parity.
                helpOption.Action = new AotPrintHelpAction(
                    helpOption,
                    DotnetHelpBuilder.Instance.Value,
                    rootCommand.NewCommand,
                    rootCommand.TestCommand,
                    rootCommand.PackageCommand);
#else
                helpOption.Action = new PrintHelpAction(helpOption, DotnetHelpBuilder.Instance.Value);
#endif
                helpOption.Description = CliStrings.ShowHelpDescription;
            }
        }
    }

#if !CLI_AOT
    [RequiresDynamicCode("Uses MSBuild Object Model types, which are not AOT-safe")]
    private static void ConfigureManagedActions(DotNetCommandDefinition rootCommand)
    {
        // Augment the definition of each subcommand with command-specific actions and completions.
        AddCommandParser.ConfigureCommand(rootCommand.AddCommand);
        BuildCommandParser.ConfigureCommand(rootCommand.BuildCommand);
        BuildServerCommandParser.ConfigureCommand(rootCommand.BuildServerCommand);
        CleanCommandParser.ConfigureCommand(rootCommand.CleanCommand);
        DnxCommandParser.ConfigureCommand(rootCommand.DnxCommand);
        FormatCommandParser.ConfigureCommand(rootCommand.FormatCommand);
        CompleteCommandParser.ConfigureCommand(rootCommand.CompleteCommand);
        FsiCommandParser.ConfigureCommand(rootCommand.FsiCommand);
        ListCommandParser.ConfigureCommand(rootCommand.ListCommand);
        MSBuildCommandParser.ConfigureCommand(rootCommand.MSBuildCommand);

        // Currently `new` command implementation replaces the definition entirely:
        rootCommand.Subcommands[rootCommand.Subcommands.IndexOf(rootCommand.NewCommand)] = NewCommandParser.ConfigureCommand(rootCommand.NewCommand);

        // TODO: https://github.com/dotnet/sdk/issues/52661
        // https://github.com/NuGet/NuGet.Client/blob/bf048eb714eb6b1912ba868edca4c7cfec454841/src/NuGet.Core/NuGet.CommandLine.XPlat/Commands/Why/WhyCommand.cs
        // Add `why` subcommand to the definition instead.
        var nugetCommand = rootCommand.NuGetCommand;
        NuGet.CommandLine.XPlat.Commands.Why.WhyCommand.GetWhyCommand(nugetCommand, NuGetVirtualProjectBuilder.Instance);

        NuGetCommandParser.ConfigureCommand(nugetCommand);

        PackCommandParser.ConfigureCommand(rootCommand.PackCommand);
        PackageCommandParser.ConfigureCommand(rootCommand.PackageCommand);
        ParseCommandParser.ConfigureCommand(rootCommand.ParseCommand);
        ProjectCommandParser.ConfigureCommand(rootCommand.ProjectCommand);
        PublishCommandParser.ConfigureCommand(rootCommand.PublishCommand);
        ReferenceCommandParser.ConfigureCommand(rootCommand.ReferenceCommand);
        RemoveCommandParser.ConfigureCommand(rootCommand.RemoveCommand);
        RestoreCommandParser.ConfigureCommand(rootCommand.RestoreCommand);
        RunCommandParser.ConfigureCommand(rootCommand.RunCommand);
        RunApiCommandParser.ConfigureCommand(rootCommand.RunApiCommand);
        SolutionCommandParser.ConfigureCommand(rootCommand.SolutionCommand);
        StoreCommandParser.ConfigureCommand(rootCommand.StoreCommand);
        TestCommandParser.ConfigureCommand(rootCommand.TestCommand);
        ToolCommandParser.ConfigureCommand(rootCommand.ToolCommand);
        VSTestCommandParser.ConfigureCommand(rootCommand.VSTestCommand);
        HelpCommandParser.ConfigureCommand(rootCommand.HelpCommand);
        SdkCommandParser.ConfigureCommand(rootCommand.SdkCommand);
        InternalReportInstallSuccessCommandParser.ConfigureCommand(rootCommand.InternalReportInstallSuccessCommand);
        WorkloadCommandParser.ConfigureCommand(rootCommand.WorkloadCommand);
        CompletionsCommandParser.ConfigureCommand(rootCommand.CompletionsCommand);

        rootCommand.DiagOption.Action = new HandleDiagnosticAction(rootCommand.DiagOption);
        rootCommand.VersionOption.Action = new PrintVersionAction(rootCommand.VersionOption);
        rootCommand.InfoOption.Action = new PrintInfoAction(rootCommand.InfoOption);
        rootCommand.CliSchemaOption.Action = new PrintCliSchemaAction(rootCommand.CliSchemaOption);

        // TODO: https://github.com/dotnet/sdk/issues/52661
        // https://github.com/NuGet/NuGet.Client/blob/bf048eb714eb6b1912ba868edca4c7cfec454841/src/NuGet.Core/NuGet.CommandLine.XPlat/NuGetCommands.cs
        // Add `package` subcommands to the definition instead.
        NuGet.CommandLine.XPlat.NuGetCommands.Add(rootCommand, CommonOptions.CreateInteractiveOption(acceptArgument: true), NuGetVirtualProjectBuilder.Instance);
    }
#else
    private static void ConfigureAotActions(DotNetCommandDefinition rootCommand)
    {
        // By default, every command in the AOT build reports that it must run in the managed CLI.
        // NativeEntryPoint catches CommandNotAvailableInAotException and falls back to hosting dotnet.dll.
        foreach (Command subcommand in rootCommand.Subcommands)
        {
            SetAotFallbackRecursively(subcommand);
        }

        // Commands that can run entirely in AOT mode wire their real implementations on top of the
        // fallback defaults above. SolutionCommandParser is AOT-aware: it keeps real implementations
        // for `sln`/`sln list`/`migrate`/`remove` (bare `sln` renders help from AOT) and falls back
        // only for `sln add`, which requires MSBuild.
        SolutionCommandParser.ConfigureCommand(rootCommand.SolutionCommand);

        // SdkCommandParser is AOT-aware: `sdk check` runs natively and bare `dotnet sdk` renders
        // help from AOT (no managed fallback needed).
        SdkCommandParser.ConfigureCommand(rootCommand.SdkCommand);

        // ToolCommandParser is AOT-aware: it keeps real implementations for the local `tool list`/
        // `tool uninstall`, `tool run`, and `tool search`, and falls back to the managed CLI for the
        // global/tool-path variants and for install/update/restore/execute.
        ToolCommandParser.ConfigureCommand(rootCommand.ToolCommand);

        // Narrow file-based run fast path: explicit, positional, and shorthand invocations can
        // reuse a synthetic CSC cache or a validated cached run contract. Other shapes fall back.
        AotRunCommand.ConfigureCommand(rootCommand.RunCommand);

        // Build-free Microsoft.Testing.Platform invocations over explicit --test-modules run in AOT.
        // Project, solution, file-based, VSTest, and unsupported option shapes retain managed fallback.
        AotTestCommand.ConfigureCommand(rootCommand.TestCommand);

        // Root command and option labels come from the shared command tree. Once the completion
        // input selects a command, defer so managed parser configuration supplies its providers.
        CompleteCommandParser.ConfigureCommand(rootCommand.CompleteCommand);

        rootCommand.VersionOption.Action = new PrintVersionAction(rootCommand.VersionOption);
        rootCommand.InfoOption.Action = new PrintInfoAction(rootCommand.InfoOption);
        rootCommand.CliSchemaOption.Action = new PrintCliSchemaAction(rootCommand.CliSchemaOption);

        // --list-sdks / --list-runtimes are resolved by the host before the SDK is invoked. If they
        // still reach the AOT bridge, defer to the managed CLI rather than printing root usage.
        rootCommand.ListSdksOption.Action = new AotFallbackOptionAction(rootCommand.ListSdksOption);
        rootCommand.ListRuntimesOption.Action = new AotFallbackOptionAction(rootCommand.ListRuntimesOption);
    }

    private static void SetAotFallbackRecursively(Command command)
    {
        command.SetAction(InvokeAotFallback);
        foreach (Command subcommand in command.Subcommands)
        {
            SetAotFallbackRecursively(subcommand);
        }
    }

    private static int InvokeAotFallback(ParseResult parseResult) => throw new CommandNotAvailableInAotException();

    private sealed class AotFallbackOptionAction(Option<bool> option) : InvocableOptionAction(option)
    {
        public override bool Terminating => true;

        public override int Invoke(ParseResult parseResult)
        {
            if (parseResult.GetValue((Option<bool>)Option))
            {
                throw new CommandNotAvailableInAotException();
            }

            return 0;
        }
    }

    /// <summary>
    ///  Help action for the AOT CLI. It renders help entirely from the shared command tree (like the
    ///  managed CLI) except for commands whose managed help is produced dynamically and therefore has
    ///  no static equivalent in the AOT definition. For those it throws
    ///  <see cref="CommandNotAvailableInAotException"/> so <c>NativeEntryPoint</c> defers to the managed
    ///  CLI, whose help output the snapshot tests expect. Such commands include <c>new</c> (the managed
    ///  CLI replaces it with a template-engine-backed command that adds the template short-name/args usage
    ///  line, the Arguments section, and per-template options), <c>test</c> (Microsoft.Testing.Platform
    ///  mode builds and forwards <c>--help</c> to the test application), and <c>package</c> (whose
    ///  managed tree includes NuGet-contributed subcommands).
    /// </summary>
    private sealed class AotPrintHelpAction(Option option, HelpBuilder builder, params Command[] managedHelpCommands)
        : PrintHelpAction(option, builder)
    {
        private readonly Command[] _managedHelpCommands = managedHelpCommands;

        public override int Invoke(ParseResult parseResult)
        {
            // Walk from the innermost parsed command up to the root; if any command whose help the
            // managed CLI generates dynamically is anywhere in that chain, defer to the managed CLI.
            for (System.CommandLine.Parsing.SymbolResult? result = parseResult.CommandResult; result is not null; result = result.Parent)
            {
                if (result is System.CommandLine.Parsing.CommandResult commandResult
                    && Array.Exists(_managedHelpCommands, c => ReferenceEquals(c, commandResult.Command)))
                {
                    throw new CommandNotAvailableInAotException();
                }
            }

            return base.Invoke(parseResult);
        }
    }
#endif

    public static Command? GetBuiltInCommand(string commandName) =>
        RootCommand.Subcommands.FirstOrDefault(c => c.Name.Equals(commandName, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Implements token-per-line response file handling for the CLI. We use this instead of the built-in S.CL handling
    /// to ensure backwards-compatibility with MSBuild.
    /// </summary>
    public static bool TokenPerLine(string tokenToReplace, out IReadOnlyList<string>? replacementTokens, out string? errorMessage)
    {
        var filePath = Path.GetFullPath(tokenToReplace);
        if (File.Exists(filePath))
        {
            var lines = File.ReadAllLines(filePath);
            var trimmedLines =
                lines
                    // Remove content in the lines that start with # after trimmer leading whitespace
                    .Select(line => line.TrimStart().StartsWith('#') ? string.Empty : line)
                    // trim leading/trailing whitespace to not pass along dead spaces
                    .Select(x => x.Trim())
                    // Remove empty lines
                    .Where(line => line.Length > 0);
            replacementTokens = [.. trimmedLines];
            errorMessage = null;
            return true;
        }
        else
        {
            replacementTokens = null;
            errorMessage = string.Format(CliStrings.ResponseFileNotFound, tokenToReplace);
            return false;
        }
    }

    public static ParserConfiguration ParserConfiguration { get; } = new()
    {
        EnablePosixBundling = false,
        ResponseFileTokenReplacer = TokenPerLine
    };

    public static InvocationConfiguration InvocationConfiguration { get; } = new()
    {
        EnableDefaultExceptionHandler = false,
        // ProcessLifecycle owns Ctrl+C, SIGTERM, and process-exit cancellation, while
        // ProcessReaper owns forwarding Ctrl+C to child processes. Avoid a second
        // System.CommandLine signal handler that would cancel an action while its child is
        // handling Ctrl+C.
        ProcessTerminationTimeout = null,
    };

    /// <summary>
    /// You probably want to use <see cref="Parse(string[])"/> instead of this method.
    /// This has to internally split the string into an array of arguments
    /// before parsing, which is not as efficient as using the array overload.
    /// And also won't always split tokens the way the user will expect on their shell.
    /// </summary>
    public static ParseResult Parse(string commandLineUnsplit) => RootCommand.Parse(commandLineUnsplit, ParserConfiguration);
    public static ParseResult Parse(string[] args) => RootCommand.Parse(args, ParserConfiguration);
    public static int Invoke(ParseResult parseResult) => parseResult.Invoke(InvocationConfiguration);
    public static Task<int> InvokeAsync(ParseResult parseResult, CancellationToken cancellationToken = default) => parseResult.InvokeAsync(InvocationConfiguration, cancellationToken);
    public static int Invoke(string[] args) => Invoke(Parse(args));
    public static Task<int> InvokeAsync(string[] args, CancellationToken cancellationToken = default) => InvokeAsync(Parse(args), cancellationToken);

    /// <summary>
    /// Renders an exception thrown while invoking a command. Shared by the managed CLI
    /// (<c>Program.ExecuteInternalCommand</c>) and the AOT bridge (<c>NativeEntryPoint</c>) so both
    /// report non-fallback exceptions identically.
    /// </summary>
    internal static int ExceptionHandler(Exception? exception, ParseResult parseResult)
    {
        if (exception is TargetInvocationException)
        {
            exception = exception.InnerException;
        }

        if (exception is GracefulException)
        {
            Reporter.Error.WriteLine(CommandLoggingContext.IsVerbose ?
                exception.ToString().Red().Bold() :
                exception.Message.Red().Bold());
        }
        else if (exception is CommandParsingException)
        {
            Reporter.Error.WriteLine(CommandLoggingContext.IsVerbose ?
                exception.ToString().Red().Bold() :
                exception.Message.Red().Bold());
            parseResult.ShowHelp();
        }
        else if (exception is not null && exception.GetType().Name.Equals("WorkloadManifestCompositionException"))
        {
            Reporter.Error.WriteLine(CommandLoggingContext.IsVerbose ?
                exception.ToString().Red().Bold() :
                exception.Message.Red().Bold());
        }
        else if (exception is not null)
        {
            Reporter.Error.Write("Unhandled exception: ".Red().Bold());
            Reporter.Error.WriteLine(CommandLoggingContext.IsVerbose ?
                exception.ToString().Red().Bold() :
                exception.Message.Red().Bold());
        }

        return 1;
    }

    internal class DotnetHelpBuilder : HelpBuilder
    {
        internal DotnetHelpBuilder(int maxWidth = int.MaxValue) : base(maxWidth) { }

        public static Lazy<HelpBuilder> Instance = new(() =>
        {
            int windowWidth;
            try
            {
                windowWidth = Console.WindowWidth;
            }
            catch
            {
                windowWidth = int.MaxValue;
            }

            DotnetHelpBuilder dotnetHelpBuilder = new(windowWidth);

            return dotnetHelpBuilder;
        });

        internal static void ConfigureHelp(Command rootCommand, HelpBuilder helpBuilder)
        {
            Stack<Command> commands = new([rootCommand]);
            while (commands.TryPop(out Command? command))
            {
                if (command is ListCommandDefinition listCommand)
                {
                    foreach (Argument argument in listCommand.Arguments)
                    {
                        if (argument.Name == CliStrings.SolutionOrProjectArgumentName)
                        {
                            helpBuilder.CustomizeSymbol(
                                argument,
                                firstColumnText: context => context.Command is ListReferenceCommandDefinition ? $"<{CliStrings.ProjectArgumentName}>" : null,
                                secondColumnText: context => context.Command is ListReferenceCommandDefinition ? CliStrings.ProjectArgumentDescription : null);
                        }
                    }
                }

                if (command.Name is AddCommandDefinition.Name or AddPackageCommandDefinition.Name)
                {
                    foreach (Argument argument in command.Arguments)
                    {
                        helpBuilder.CustomizeSymbol(
                            argument,
                            firstColumnText: _ => $"<{(string.IsNullOrWhiteSpace(argument.HelpName) ? argument.Name : argument.HelpName)}>");
                    }
                }

                if (command is WorkloadSearchCommandDefinition workloadSearchCommand)
                {
                    helpBuilder.CustomizeSymbol(
                        workloadSearchCommand.VersionCommand,
                        secondColumnText: CliStrings.ShortWorkloadSearchVersionDescription);
                }

                foreach (Command subcommand in command.Subcommands)
                {
                    commands.Push(subcommand);
                }
            }
        }

        public static void AdditionalOption(HelpContext context)
        {
            List<TwoColumnHelpRow> options = [];
            HashSet<Option> uniqueOptions = [];
            foreach (Option option in context.Command.Options)
            {
                if (!option.Hidden && uniqueOptions.Add(option))
                {
                    options.Add(context.HelpBuilder.GetTwoColumnRow(option, context));
                }
            }

            if (options.Count <= 0)
            {
                return;
            }

            context.Output.WriteLine(CliStrings.MSBuildAdditionalOptionTitle);
            context.HelpBuilder.WriteColumns(options, context);
            context.Output.WriteLine();
        }

        public override void Write(HelpContext context)
        {
            var command = context.Command;

            // custom help overrides
            if (ReferenceEquals(command, context.ParseResult.RootCommandResult.Command))
            {
                Console.Out.WriteLine(CliUsage.HelpText);
                return;
            }

            if (IsInNuGetCommandTree(command))
            {
                NuGetCommand.Run(context.ParseResult, ProcessLifecycle.CancellationToken);
            }
            else if (command is MSBuildCommandDefinition)
            {
                new MSBuildForwardingApp(
                    MSBuildArgs.ForHelp,
                    msbuildPath: null,
                    CommandServices.CreateDefault()).Execute(ProcessLifecycle.CancellationToken);
                context.Output.WriteLine();
                AdditionalOption(context);
            }
            else if (command is VSTestCommandDefinition)
            {
                new VSTestForwardingApp(["--help"], useArtifactsDirectory: false).Execute(ProcessLifecycle.CancellationToken);
            }
            else if (command is FormatCommandDefinition format)
            {
                var arguments = context.ParseResult.GetValue(format.Arguments) ?? [];
                new FormatForwardingApp([.. arguments, "--help"]).Execute(ProcessLifecycle.CancellationToken);
            }
            else if (command is FsiCommandDefinition)
            {
                new FsiForwardingApp(["--help"]).Execute(ProcessLifecycle.CancellationToken);
            }
            else if (command is ICustomHelp helpCommand)
            {
                var blocks = helpCommand.CustomHelpLayout();
                foreach (var block in blocks)
                {
                    block(context);
                }
            }
            else
            {
                base.Write(context);
            }
        }

        private static bool IsInNuGetCommandTree(Command command)
        {
            Command? current = command;
            while (current is not null)
            {
                if (current is NuGetCommandDefinition)
                {
                    return true;
                }
                current = current.Parents.FirstOrDefault(p => p is Command) as Command;
            }
            return false;
        }
    }
}
